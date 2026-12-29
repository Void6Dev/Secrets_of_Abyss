using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Buffs;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Common.Players
{
    // Игрок в сети Утонувшего жителя (VillagerNet). Сеть — дебафф NettedDebuff, его синхронизирует
    // ваниль, поэтому накинутую сеть видят все. Пока она на нём:
    //   бег — треть обычного, ускорители бега не работают;
    //   прыжка нет: ни крыльев, ни ракетных сапог, в воде не всплыть — у озера это и есть опасность;
    //   крюк, рывки и маунт отключены, бить можно.
    // Вырваться: дёргаться влево-вправо. Засчитывается только смена стороны — зажатая клавиша
    // сеть не рвёт. TearsNeeded рывков — сеть лопнула раньше срока. С каждым рывком сеть заметно
    // рвётся (три стадии текстуры), сыплются волокна — подсказки текстом нет.
    // Сеть тягуна и старосты — на швартове (MooringLine): пока он цел, сеть сама не спадает, а
    // верёвка тащит к держащему. Порвёшь сеть рывками — отпустит и верёвка.
    // После сети GraceTicks новая не цепляется: несколько жителей не держат игрока без конца.
    // Решает всё клиент самого игрока: попадание снаряда по игроку видит только он
    public class NettedPlayer : ModPlayer
    {
        public static int Ticks => Main.masterMode ? 180 : 150;
        public static int TearsNeeded => Main.masterMode ? 6 : 5;
        private const int GraceTicks = 90;
        private const float RunSpeedScale = 0.3f;
        private const int DripChance = 9;
        private const int MooredHoldTicks = 20;   // меньше этого срок сети на швартове не падает

        private int _tears;
        private int _lastDir;
        private int _grace;
        private bool _wasNetted;
        private Vector2 _jerk;

        public bool Netted => Player.HasBuff<NettedDebuff>();
        public bool CanBeNetted => !Netted && _grace <= 0 && !Player.dead && Player.active;

        // 0 — целая, 1 — порвана, 2 — в клочья. Чужие клиенты рывков не знают — у них целая
        public int TearStage => Math.Min(2, _tears * 3 / TearsNeeded);
        public Vector2 Jerk => _jerk;

        // Только на клиенте самого игрока
        public void Entangle()
        {
            if (!CanBeNetted)
                return;
            _tears = 0;
            _lastDir = 0;
            if (Player.mount.Active)
                Player.mount.Dismount(Player);
            Player.RemoveAllGrapplingHooks();
            Player.AddBuff(ModContent.BuffType<NettedDebuff>(), Ticks);
            SyncBuffs();

            SoundEngine.PlaySound(SoundID.SplashWeak with { Volume = 0.8f, Pitch = -0.3f }, Player.Center);
            SoundEngine.PlaySound(SoundID.Grass with { Volume = 0.7f, Pitch = -0.6f }, Player.Center);
            for (int i = 0; i < 10; i++)
                Fiber(Main.rand.NextVector2Circular(2f, 1.5f) + new Vector2(0f, 1f));
            for (int i = 0; i < 8; i++)
                Dust.NewDust(Player.position, Player.width, Player.height / 2, DustID.Water, 0f, 1f);
        }

        private void SyncBuffs()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient && Player.whoAmI == Main.myPlayer)
                NetMessage.SendData(MessageID.PlayerBuffs, -1, -1, null, Player.whoAmI);
        }

        public override void PreUpdate()
        {
            bool netted = Netted;
            if (_wasNetted && !netted)
            {
                // Лопнула (вырвался или срок вышел) — клочья разлетаются у всех
                _grace = GraceTicks;
                if (Main.netMode != NetmodeID.Server)
                    BreakEffects();
            }
            else if (!netted && _grace > 0)
            {
                _grace--;
            }
            _wasNetted = netted;
            if (!netted)
                _tears = 0;
            _jerk *= 0.7f;

            // Сеть мокрая — с неё капает
            if (netted && Main.netMode != NetmodeID.Server && Main.rand.NextBool(DripChance))
            {
                Dust drip = Dust.NewDustDirect(Player.position + new Vector2(-4f, Player.height * 0.5f),
                    Player.width + 8, Player.height / 2, DustID.Water);
                drip.velocity = new Vector2(0f, Main.rand.NextFloat(0.5f, 1.2f));
            }
        }

        public override void SetControls()
        {
            if (!Netted || Player.whoAmI != Main.myPlayer)
                return;

            TriggersSet pressed = PlayerInput.Triggers.JustPressed;
            int dir = pressed.Left && !pressed.Right ? -1 : pressed.Right && !pressed.Left ? 1 : 0;
            if (dir != 0 && dir != _lastDir)
                Tear(dir);

            Player.controlJump = false;
            Player.controlHook = false;
            Player.controlMount = false;
            if (Player.dashDelay >= 0)
                Player.dashDelay = Math.Max(Player.dashDelay, 2);
        }

        private void Tear(int dir)
        {
            _lastDir = dir;
            _tears++;
            _jerk += new Vector2(dir * 4f, -2f);
            SoundEngine.PlaySound(SoundID.Grass with { Volume = 0.6f, Pitch = -0.2f + 0.12f * _tears, MaxInstances = 3 }, Player.Center);
            for (int i = 0; i < 4; i++)
                Fiber(new Vector2(dir * Main.rand.NextFloat(1f, 3f), Main.rand.NextFloat(-2f, 0f)));

            if (_tears >= TearsNeeded)
            {
                Player.ClearBuff(ModContent.BuffType<NettedDebuff>());
                SyncBuffs();
            }
        }

        public override void PreUpdateMovement()
        {
            if (!Netted || Player.whoAmI != Main.myPlayer)
                return;
            MooringLine line = MooringLine.HoldingPlayer(Player.whoAmI);
            if (line == null)
                return;
            int slot = Player.FindBuffIndex(ModContent.BuffType<NettedDebuff>());
            if (slot >= 0)
                Player.buffTime[slot] = Math.Max(Player.buffTime[slot], MooredHoldTicks);
            line.Pull(Player);
        }

        public override void PostUpdateRunSpeeds()
        {
            if (!Netted)
                return;
            Player.maxRunSpeed *= RunSpeedScale;
            Player.accRunSpeed = Player.maxRunSpeed;
            Player.runAcceleration *= 0.5f;
            Player.jumpSpeedBoost = 0f;
        }

        public override void PostUpdateEquips()
        {
            // Крылья и прочие полёты держатся на прыжке, но запас полёта, набранный до сети, тоже гасим
            if (Netted)
            {
                Player.wingTime = 0f;
                Player.rocketTime = 0;
            }
        }

        private void BreakEffects()
        {
            SoundEngine.PlaySound(SoundID.Grass with { Volume = 0.8f, Pitch = 0.3f }, Player.Center);
            for (int i = 0; i < 16; i++)
                Fiber(Main.rand.NextVector2Circular(3.5f, 3f));
        }

        private void Fiber(Vector2 velocity)
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            Dust d = Dust.NewDustDirect(Player.position, Player.width, Player.height * 2 / 3, DustID.Rope,
                0f, 0f, 0, default, Main.rand.NextFloat(0.8f, 1.1f));
            d.velocity = velocity;
        }

        public override void UpdateDead()
        {
            _tears = 0;
            _grace = 0;
            _wasNetted = false;
        }
    }

    // Сеть поверх игрока: накинута на голову и плечи, свисает до колен.
    // Стадии текстуры — целая / порвана / в клочья. Исходник — Docs/art_sources/VillagerNetDrape.aseprite
    public class NettedDrapeLayer : PlayerDrawLayer
    {
        private const int FrameW = 32;
        private const int FrameH = 48;
        private const int Frames = 3;
        private static Asset<Texture2D> _texture;

        public override void Load() => _texture = ModContent.Request<Texture2D>("SoADev/Content/Projectiles/VillagerNetDrape");
        public override void Unload() => _texture = null;

        public override Position GetDefaultPosition() => PlayerDrawLayers.AfterLastVanillaLayer;

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
            => !drawInfo.headOnlyRender && drawInfo.shadow == 0f && drawInfo.drawPlayer.HasBuff<NettedDebuff>();

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            NettedPlayer net = player.GetModPlayer<NettedPlayer>();
            Texture2D tex = _texture.Value;
            Rectangle frame = new(0, FrameH * Math.Min(net.TearStage, Frames - 1), FrameW, FrameH);

            // Верх сети — чуть выше макушки. drawInfo.Position уже учитывает gfxOffY и сдвиги отрисовки
            bool flipY = player.gravDir < 0f;
            Vector2 top = drawInfo.Position + new Vector2(player.width / 2f, flipY ? player.height + 4f : -4f) + net.Jerk;
            Vector2 at = (top - Main.screenPosition).Floor();
            at.X -= at.X % 2;
            at.Y -= at.Y % 2;
            Color light = Lighting.GetColor(player.Center.ToTileCoordinates());
            SpriteEffects fx = (player.direction > 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None)
                | (flipY ? SpriteEffects.FlipVertically : SpriteEffects.None);
            Vector2 origin = new(FrameW / 2f, flipY ? FrameH : 0f);
            drawInfo.DrawDataCache.Add(new DrawData(tex, at, frame, light, 0f, origin, 1f, fx, 0));
        }
    }
}
