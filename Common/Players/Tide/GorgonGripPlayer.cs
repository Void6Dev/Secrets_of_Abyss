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
using SoADev.Common.Graphics.Particles;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Common.Players
{
    // Герой в руках Горгоны (GorgonStar): рвётся клавишами движения, бить может. Сколько осталось, показывают сами руки —
    // с каждым рывком они расходятся
    public class GorgonGripPlayer : ModPlayer
    {
        private const int GraceTicks = 90;
        private static int PullsNeeded => Main.masterMode ? 10 : Main.expertMode ? 8 : 7;
        private static readonly Color ArmColor = new(224, 132, 90);

        private int _holder = -1;
        private uint _heldAt;
        private int _pulls;
        private int _grace;

        public bool Held => _holder >= 0;
        public bool CanBeCaught => !Held && _grace <= 0;
        public float PullShare => Math.Min(_pulls / (float)PullsNeeded, 1f);
        public int GripFrame => 2 - (int)(PullShare * 2.99f);     // 2 — держит крепко, 0 — вот-вот отпустит
        public Vector2 Jerk { get; private set; }

        internal void Pause(int ticks) => _grace = Math.Max(_grace, ticks);

        // Зовёт сама Горгона, каждый тик, пока держит
        internal void MarkHeld(NPC gorgon)
        {
            if (!Held)
            {
                _pulls = 0;
                if (Player.mount.Active)
                    Player.mount.Dismount(Player);
                Player.RemoveAllGrapplingHooks();
                SoundEngine.PlaySound(SoundID.Item17 with { Pitch = -0.6f, Volume = 0.8f }, Player.Center);
            }
            _holder = gorgon.whoAmI;
            _heldAt = Main.GameUpdateCount;
        }

        public override void PreUpdate()
        {
            Jerk *= 0.75f;
            if (_grace > 0)
                _grace--;
            if (Held && Main.GameUpdateCount - _heldAt > 1)
                Release();
        }

        private void Release()
        {
            _holder = -1;
            _pulls = 0;
            _grace = GraceTicks;
        }

        public override void UpdateDead() => Release();

        public override void SetControls()
        {
            if (!Held || Player.whoAmI != Main.myPlayer)
                return;
            TriggersSet pressed = PlayerInput.Triggers.JustPressed;
            var way = new Vector2((pressed.Right ? 1f : 0f) - (pressed.Left ? 1f : 0f), (pressed.Down ? 1f : 0f) - (pressed.Up || pressed.Jump ? 1f : 0f));
            if (way != Vector2.Zero)
                Pull(way);
            Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = false;
            Player.controlJump = Player.controlHook = Player.controlMount = false;
            if (Player.dashDelay >= 0)
                Player.dashDelay = Math.Max(Player.dashDelay, 2);
        }

        private void Pull(Vector2 way)
        {
            _pulls++;
            Jerk = way * 6f;
            SoundEngine.PlaySound(SoundID.NPCHit13 with { Pitch = -0.2f + 0.6f * PullShare, Volume = 0.5f, MaxInstances = 3 }, Player.Center);
            for (int i = 0; i < 4; i++)
                SoAParticles.SpawnDebris(Player.Center + Main.rand.NextVector2Circular(20f, 24f), way * Main.rand.NextFloat(1f, 3f) + Main.rand.NextVector2Circular(1f, 1f), ArmColor, 3f, 30);
            if (_pulls < PullsNeeded)
                return;
            if (Main.npc[_holder].ModNPC is GorgonStar gorgon)
                gorgon.Report(false);
            Release();
            Player.velocity = way.SafeNormalize(Vector2.Zero) * 6f;
        }
    }

    // Руки Горгоны поверх схваченного: концы отползают с каждым рывком
    public class GorgonGripLayer : PlayerDrawLayer
    {
        private const string Path = "SoADev/Content/NPCs/Enemies/GorgonStar_Grip";
        private static Asset<Texture2D> _arms, _glow;

        public override void Load()
        {
            _arms = ModContent.Request<Texture2D>(Path);
            _glow = ModContent.Request<Texture2D>(Path + "_Glow");
        }

        public override void Unload() => _arms = _glow = null;

        public override Position GetDefaultPosition() => PlayerDrawLayers.AfterLastVanillaLayer;

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
            => !drawInfo.headOnlyRender && drawInfo.shadow == 0f && drawInfo.drawPlayer.GetModPlayer<GorgonGripPlayer>().Held;

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            var grip = player.GetModPlayer<GorgonGripPlayer>();
            Vector2 center = drawInfo.Position + player.Size / 2f;
            var frame = new Rectangle(0, grip.GripFrame * GorgonStar.FrameSize, GorgonStar.FrameSize, GorgonStar.FrameSize);
            Color light = ForestDweller.Dim(Lighting.GetColor(center.ToTileCoordinates()), GorgonStar.SelfLight, center);
            Vector2 at = (center + grip.Jerk - Main.screenPosition).Floor();
            foreach ((Asset<Texture2D> sheet, Color color) in new[] { (_arms, light), (_glow, Color.White) })
                drawInfo.DrawDataCache.Add(new DrawData(sheet.Value, at, frame, color, 0f, frame.Size() / 2f, 1f, SpriteEffects.None) { ignorePlayerRotation = true });
        }
    }
}
