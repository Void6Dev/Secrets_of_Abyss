using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Common.Graphics.Screen;
using SoA.Content.Buffs;

namespace SoA.Common.Players
{
    // ТЁПЛЫЙ ОСКОЛОК. Смертельный удар не убивает: герой на DrownTicks становится утопленником.
    // Здоровья 1, ударить его нельзя, лечиться тоже. Убил врага — всплыл с SurfaceLife здоровья.
    // Убивать некого, кроме босса, — хватит снять ему BossShare здоровья.
    // Не успел — SinkTicks осколок тянет на дно, и это уже смерть.
    // Всплыл — осколок остывает на CooldownTicks (ColdShardDebuff); смерть перезарядку снимает.
    //
    // Решает всё владелец, остальным уходит только фаза (пакет DrownedPhase): по ней они ведут тот же
    // отсчёт и рисуют то же самое. Вид: герой — WarmShardLayer, экран владельца — DrownedScreenFx
    public class WarmShardPlayer : AccessoryPlayer
    {
        public enum Phase : byte { None, Drowned, Sinking, Surfaced }

        public const int DrownTicks = 360;
        private const int SinkTicks = 54;
        private const int CooldownTicks = 3 * 60 * 60;
        private const float SurfaceLife = 0.35f;
        private const float BossShare = 0.04f;
        private const int SurfaceImmune = 90;
        private const int RemoteSlack = 90;              // чужой герой: пакет о конце потерялся — гаснем сами

        private const int BeatSlow = 58;
        private const int BeatFast = 20;
        private const int HeartFastBelow = 34;           // чаще этого — короткий звук сердца
        private const int BreathTicks = 26;

        public static readonly Color ShardLight = new(255, 168, 72);
        public static readonly Color Water = new(96, 190, 205);
        private static readonly Color Foam = new(214, 246, 240);

        private static readonly SoundStyle Heart = new("SoA/Assets/Sounds/Tide/Heartbeat") { MaxInstances = 2 };
        private static readonly SoundStyle HeartFast = new("SoA/Assets/Sounds/Tide/HeartbeatFast") { MaxInstances = 2 };
        private static readonly SoundStyle Bell = new("SoA/Assets/Sounds/Tide/DrownedBell") { MaxInstances = 2 };

        private Phase _phase;
        private int _timer;
        private float _bossHurt;         // доля здоровья босса, снятая за это время
        private float _beat;
        private bool _dying;             // смерть от самого осколка: PreKill её пропускает
        private bool _wasCold;

        public bool Drowned => _phase is Phase.Drowned or Phase.Sinking;

        // 0..1: сколько отпущенного времени ушло
        public float Depth => _phase == Phase.Sinking ? 1f : _phase == Phase.Drowned ? Math.Min(1f, _timer / (float)DrownTicks) : 0f;

        // 0..1: насколько утянуло на дно. После смерти остаётся 1 до возрождения: тела на поверхности нет
        public float Sink => _phase == Phase.Sinking ? Math.Min(1f, _timer / (float)SinkTicks) : 0f;

        // Тёплый свет в груди: вспыхивает ударом сердца
        public float Glow { get; private set; }

        // Плавно 0..1: синева кожи и лужа под ногами
        public float Wet { get; private set; }

        private bool Local => Player.whoAmI == Main.myPlayer;
        private Vector2 Chest => Player.MountedCenter + new Vector2(Player.direction * 2f, -3f * Player.gravDir + Player.gfxOffY);
        private Vector2 Mouth => Player.MountedCenter + new Vector2(Player.direction * 6f, -10f * Player.gravDir + Player.gfxOffY);

        // ---------- механика ----------

        public override bool PreKill(double damage, int hitDirection, bool pvp, ref bool playSound, ref bool genDust,
            ref PlayerDeathReason damageSource)
        {
            // Утянуло на дно: ни кусков, ни крика — над водой никого
            if (_dying || _phase == Phase.Sinking)
            {
                if (Local && !_dying)
                    return false;
                playSound = genDust = false;
                return true;
            }
            if (!Local)
                return true;
            if (_phase == Phase.Drowned)
            {
                Player.statLife = 1;
                return false;
            }
            if (!Equipped || Player.HasBuff<ColdShardDebuff>())
                return true;

            Player.statLife = 1;
            SetPhase(Phase.Drowned);
            return false;
        }

        public override bool ImmuneTo(PlayerDeathReason damageSource, int cooldownCounter, bool dodgeable) => Drowned;

        public override bool CanUseItem(Item item) => !Drowned || (item.healLife <= 0 && _phase != Phase.Sinking);

        public override void UpdateBadLifeRegen()
        {
            if (!Drowned)
                return;
            Player.lifeRegen = 0;
            Player.lifeRegenTime = 0;
            Player.lifeRegenCount = 0;
        }

        public override void SetControls()
        {
            if (_phase != Phase.Sinking)
                return;
            Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = false;
            Player.controlJump = Player.controlUseItem = Player.controlUseTile = false;
            Player.controlHook = Player.controlMount = Player.controlThrow = false;
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (!Local || _phase != Phase.Drowned || target.friendly || target.immortal || target.SpawnedFromStatue
                || target.CountsAsACritter)
                return;
            if (target.life <= 0)
            {
                Surface(target.Center);
                return;
            }
            NPC body = target.realLife >= 0 ? Main.npc[target.realLife] : target;
            if (!body.boss && !target.boss)
                return;
            _bossHurt += damageDone / (float)Math.Max(1, body.lifeMax);
            if (_bossHurt >= BossShare)
                Surface(target.Center);
        }

        // Жизнь убитого возвращается к осколку
        private void Surface(Vector2 from)
        {
            LifeStream(from);
            SetPhase(Phase.Surfaced);
            Player.ClearBuff(ModContent.BuffType<DrownedHeartDebuff>());
            Player.AddBuff(ModContent.BuffType<ColdShardDebuff>(), CooldownTicks);
            Player.Heal(Math.Max(1, (int)(Player.statLifeMax2 * SurfaceLife)));
            Player.SetImmuneTimeForAllTypes(SurfaceImmune);
            Player.immuneNoBlink = false;
        }

        private void SetPhase(Phase phase)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                SendPhase(phase, -1);
            Enter(phase);
        }

        private void Enter(Phase phase)
        {
            _phase = phase;
            _timer = 0;
            if (phase == Phase.Drowned)
            {
                _bossHurt = 0f;
                _beat = 1f;
                Player.GetModPlayer<BoneToPickPlayer>().WashAway();
                if (Local)
                    Player.AddBuff(ModContent.BuffType<DrownedHeartDebuff>(), DrownTicks);
            }
            if (Main.dedServ)
                return;
            switch (phase)
            {
                case Phase.Drowned: DrownFx(); break;
                case Phase.Sinking: SinkFx(); break;
                case Phase.Surfaced: SurfaceFx(); break;
            }
        }

        public override void PostUpdate()
        {
            if (Local)
                NoticeWarm();
            if (!Drowned)
            {
                if (_phase == Phase.Surfaced)
                    _phase = Phase.None;
                Glow *= 0.9f;
                Wet = Math.Max(0f, Wet - 1f / 40f);
                if (Wet > 0f && !Main.dedServ)
                    DripFx(Wet * 0.6f);
                return;
            }

            _timer++;
            Wet = Math.Min(1f, Wet + 1f / 16f);
            if (Local)
                Player.statLife = 1;
            if (_phase == Phase.Sinking)
            {
                Player.velocity.X *= 0.7f;
                if (Player.mount.Active)
                    Player.mount.Dismount(Player);
            }
            if (!Main.dedServ)
                AliveFx();

            if (!Local)
            {
                if (_timer > DrownTicks + RemoteSlack)
                    _phase = Phase.None;
                return;
            }
            if (_phase == Phase.Drowned && _timer >= DrownTicks)
                SetPhase(Phase.Sinking);
            else if (_phase == Phase.Sinking && _timer >= SinkTicks)
                Drown();
        }

        private void Drown()
        {
            _dying = true;
            Player.KillMe(PlayerDeathReason.ByCustomReason(NetworkText.FromKey("Mods.SoA.DeathMessages.Drowned", Player.name)), 1.0, 0);
            _dying = false;
        }

        public override void UpdateDead()
        {
            Glow = 0f;
            Wet = 0f;
            if (_phase != Phase.Sinking)
                _phase = Phase.None;
            else
                _timer = SinkTicks;      // тела нет до самого возрождения
        }

        public override void OnRespawn() => _phase = Phase.None;

        public override void OnEnterWorld()
        {
            _phase = Phase.None;
            _wasCold = false;
        }

        // ---------- сеть ----------

        private void SendPhase(Phase phase, int ignore)
        {
            ModPacket packet = Mod.GetPacket();
            packet.Write((byte)SoAPacketType.DrownedPhase);
            packet.Write((byte)Player.whoAmI);
            packet.Write((byte)phase);
            packet.Send(-1, ignore);
        }

        public static void ReceivePhase(BinaryReader reader, int sender)
        {
            int index = reader.ReadByte();
            var phase = (Phase)reader.ReadByte();
            if (Main.netMode == NetmodeID.Server)
                index = sender;
            if (index >= Main.maxPlayers || phase > Phase.Surfaced)
                return;
            var shard = Main.player[index].GetModPlayer<WarmShardPlayer>();
            if (Main.netMode == NetmodeID.Server)
                shard.SendPhase(phase, sender);
            shard.Enter(phase);
        }

        // ---------- эффекты ----------

        // Вода со всех сторон схлопывается в героя
        private void DrownFx()
        {
            Vector2 at = Player.Center;
            SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.5f, Volume = 1.2f }, at);
            SoundEngine.PlaySound(Bell with { Pitch = -0.55f, Volume = 0.75f }, at);
            SoundEngine.PlaySound(SoundID.Drown with { Pitch = -0.3f, Volume = 0.8f }, at);
            for (int i = 0; i < 46; i++)
            {
                Vector2 dir = Main.rand.NextVector2CircularEdge(1f, 1f);
                float far = Main.rand.NextFloat(60f, 110f);
                SoAParticles.SpawnDroplet(at + dir * far, -dir * far * 0.075f, Main.rand.NextBool(4) ? Foam : Water,
                    Main.rand.NextBool(3) ? 4f : 2f, 20, 0f, 0.98f);
            }
            for (int i = 0; i < 16; i++)
                SoAParticles.SpawnBubble(at + Main.rand.NextVector2Circular(16f, 24f), Main.rand.NextVector2Circular(2.4f, 2f),
                    Main.rand.NextFloat(4f, 9f), Foam, Main.rand.Next(40, 80));
            SoAParticles.AddLight(at, ShardLight, 1.4f, 24);
            if (!Local)
                return;
            FinaleScreenFx.Impact(3, 0.25f);
            ScreenShake.Punch(at, Vector2.UnitY, 9f, 6f, 24, 1000f, "SoA:WarmShard");
        }

        private void AliveFx()
        {
            // Сердце всё чаще; на дне замирает
            if (_phase == Phase.Drowned)
            {
                float interval = MathHelper.Lerp(BeatSlow, BeatFast, MathF.Pow(Depth, 1.3f));
                _beat += 1f / interval;
                if (_beat >= 1f)
                {
                    _beat = 0f;
                    Glow = 1f;
                    if (Local)
                    {
                        DrownedScreenFx.Beat();
                        SoundEngine.PlaySound((interval < HeartFastBelow ? HeartFast : Heart) with { Volume = 0.6f + 0.4f * Depth });
                    }
                }
            }
            Glow = Math.Max(_phase == Phase.Sinking ? 0.75f * (1f - Sink) : 0.35f, Glow * 0.92f);
            Lighting.AddLight(Chest, ShardLight.ToVector3() * (0.35f + 0.65f * Glow));

            if (_timer % BreathTicks < 8 && _timer % 4 == 0)
                SoAParticles.SpawnBubble(Mouth + Main.rand.NextVector2Circular(2f, 2f),
                    new Vector2(Player.direction * Main.rand.NextFloat(0.3f, 1.1f), -0.6f) + Player.velocity * 0.4f,
                    Main.rand.NextFloat(3f, 7f), Foam, Main.rand.Next(50, 90));
            DripFx(1f);

            if (_phase == Phase.Sinking)
            {
                Vector2 pool = Player.Bottom;
                if (_timer % 2 == 0)
                    SoAParticles.SpawnBubble(pool + new Vector2(Main.rand.NextFloat(-16f, 16f), -2f),
                        new Vector2(0f, -Main.rand.NextFloat(0.5f, 1.6f)), Main.rand.NextFloat(3f, 8f), Foam, Main.rand.Next(24, 50));
                SoAParticles.SpawnDroplet(pool + new Vector2(Main.rand.NextFloat(-18f, 18f), -2f),
                    new Vector2(Main.rand.NextFloat(-1f, 1f), -Main.rand.NextFloat(1f, 3f)), Water, 2f, 24);
            }
        }

        // С волос и рукавов течёт вода
        private void DripFx(float amount)
        {
            if (Main.rand.NextFloat() > 0.2f * amount)
                return;
            Vector2 at = Player.position + new Vector2(Main.rand.NextFloat(-2f, Player.width + 2f), Main.rand.NextFloat(4f, Player.height - 8f));
            // Та же непрозрачная капля, что у крови: светящаяся белит самого героя
            SoAParticles.SpawnBloodDrop(at, Player.velocity * 0.3f, Water, 2f, 34, 0.24f);
        }

        private void SinkFx()
        {
            Vector2 at = Player.Center;
            SoundEngine.PlaySound(Bell with { Pitch = -0.85f, Volume = 0.9f }, at);
            SoundEngine.PlaySound(SoundID.Drown with { Pitch = -0.6f }, at);
        }

        // Вода срывается с героя вверх и в стороны
        private void SurfaceFx()
        {
            Vector2 at = Player.Center;
            SoundEngine.PlaySound(SoundID.Splash with { Pitch = 0.15f, Volume = 1.3f }, at);
            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.35f, Volume = 0.7f }, at);
            SoAImpactFx.Crown(Player.Bottom, 250f, 150f, 0f, 38, clear: true);
            for (int i = 0; i < 60; i++)
            {
                Vector2 v = new(Main.rand.NextFloat(-6.5f, 6.5f), -Main.rand.NextFloat(2f, 11f));
                SoAParticles.SpawnDroplet(at + Main.rand.NextVector2Circular(12f, 20f), v, Main.rand.NextBool(3) ? Foam : Water,
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(30, 60));
            }
            for (int i = 0; i < 14; i++)
                SoAParticles.SpawnEmber(at, Main.rand.NextVector2Circular(3.5f, 3.5f), ShardLight, 2f, Main.rand.Next(30, 55));
            SoAParticles.AddLight(at, ShardLight, 2f, 30);
            if (!Local)
                return;
            FinaleScreenFx.Flash(0.4f);
            RoarShockwaveFx.Trigger(at, 34f, 0.7f);
            ScreenShake.Punch(at, -Vector2.UnitY, 10f, 7f, 20, 1000f, "SoA:WarmShard");
        }

        // Тёплые искры от убитого к груди
        private void LifeStream(Vector2 from)
        {
            Vector2 way = Chest - from;
            int count = (int)MathHelper.Clamp(way.Length() / 12f, 10f, 60f);
            for (int i = 0; i < count; i++)
            {
                Vector2 at = from + way * (i / (float)count) + Main.rand.NextVector2Circular(5f, 5f);
                SoAParticles.SpawnEmber(at, way.SafeNormalize(Vector2.Zero) * Main.rand.NextFloat(1f, 3.5f), ShardLight, 2f, 18 + i * 20 / count);
            }
            SoAParticles.SpawnGlint(from, new Color(255, 236, 190), 26f, 16);
        }

        // Осколок снова тёплый: искра на груди вместо слов
        private void NoticeWarm()
        {
            bool cold = Player.HasBuff<ColdShardDebuff>();
            if (_wasCold && !cold && Equipped && !Player.dead)
            {
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.2f, Volume = 0.4f }, Player.Center);
                SoAParticles.SpawnGlint(Chest, ShardLight, 22f, 18);
                SoAParticles.AddLight(Chest, ShardLight, 1f, 24);
            }
            _wasCold = cold;
        }
    }
}
