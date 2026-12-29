using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.Projectiles
{
    // «Боевой рог» (ПКМ раковины): по приказу паладин ныряет в песок, под целью гудит земля
    // (кочка, трещины на блоках, прыгающие песчинки), потом вырывается столбом песка и взлетает,
    // крутясь с мечом, — удар снизу. Враг подлетает, на попадании стоп-кадр и звон клинка, после —
    // тяжёлое приземление. Крабы бьют по очереди, каждый следующий сильнее, последний — сильнее всех.
    // Эффекты — ударный набор короля (SoAImpactFx, SoAParticles), цвет вспышек — золото свиты.
    // Порядок в очереди (_chargeOrder, _chargeLast) и фазы удара синхронны (SendExtraAI)
    public partial class CrabPaladinMinion
    {
        private const int ChargeStagger = 7;           // крабы выходят друг за другом
        private const int RumbleTicks = 14;            // гул под целью перед ударом
        private const int UppercutEmergeTicks = 4;     // вырывается из песка почти мгновенно
        private const float UppercutDamageMult = 2f;
        private const float UppercutLaunch = 11.5f;    // ~165 px вверх
        private const float UppercutDriftX = 1.6f;
        private const int UppercutHitstop = 6;
        private const float UppercutReachUp = 52f;     // меч над панцирем на взлёте
        private const float UppercutReachSide = 22f;
        private const float SpinSpeed = 0.62f;         // оборот за ~10 тиков
        private const float BodyCenterUp = 15f;        // центр вращения над ногами

        private static Color GoldCore => King_crab.RoyalCore;
        private static Color GoldRim => King_crab.RoyalRim;

        private bool _uppercutAir;      // взлетает после удара снизу
        private bool _chargeLast;       // последний в очереди
        private int _chargeOrder;
        private int _chargeDelay;
        private float _spin;            // косметика: вращение на взлёте

        // Каждый следующий краб бьёт сильнее, последний — сильнее всех
        private float Crescendo => 1f + 0.12f * _chargeOrder + (_chargeLast ? 0.25f : 0f);

        private bool UppercutRising => _uppercutAir && !_grounded && Projectile.velocity.Y < 0.5f;

        private bool UppercutActive => (State == PaladinState.Emerge && _uppercut) || UppercutRising;

        private Vector2 GroundPoint => new(Projectile.Center.X, _groundY == 0f ? Projectile.Bottom.Y : _groundY);

        // Выход — столб над точкой выхода; взлёт — панцирь и меч над ним
        private Rectangle UppercutBox()
        {
            if (State == PaladinState.Emerge)
            {
                Vector2 ground = GroundPoint;
                return new Rectangle((int)(ground.X - 28f), (int)(ground.Y - 72f), 56, 80);
            }
            return new Rectangle((int)(Projectile.Center.X - UppercutReachSide), (int)(Projectile.Top.Y - UppercutReachUp),
                (int)(UppercutReachSide * 2f), (int)(Projectile.height + UppercutReachUp));
        }

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            if (UppercutActive)
                return UppercutBox().Intersects(targetHitbox);
            return SlashActive && SwordArc().Intersects(targetHitbox);
        }

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            if (UppercutActive)
            {
                modifiers.SourceDamage *= UppercutDamageMult * (0.9f + 0.1f * Crescendo);
                modifiers.Knockback *= 1.6f;
                return;
            }
            modifiers.SourceDamage *= SlashDamageMult;
            modifiers.HitDirectionOverride = _facing;
        }

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write((byte)((_charging ? 1 : 0) | (_uppercut ? 2 : 0) | (_uppercutAir ? 4 : 0) | (_chargeLast ? 8 : 0)));
            writer.Write((byte)_chargeOrder);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            byte flags = reader.ReadByte();
            _charging = (flags & 1) != 0;
            _uppercut = (flags & 2) != 0;
            _uppercutAir = (flags & 4) != 0;
            _chargeLast = (flags & 8) != 0;
            _chargeOrder = reader.ReadByte();
        }

        // Приказ рога (у владельца): нырнуть в песок и выйти под целью ударом снизу
        internal void Charge(NPC target, int order, bool last)
        {
            Target = target;
            _charging = true;
            _uppercut = false;
            _uppercutAir = false;
            _chargeOrder = Math.Min(order, 255);
            _chargeLast = last;
            _chaseTicks = 0;
            _ignoreNpc = -1;
            _ignoreTicks = 0;
            if (State == PaladinState.Hidden)
            {
                EnterState(PaladinState.Hidden, order * ChargeStagger);
                return;
            }
            if (State != PaladinState.Burrow)
                EnterState(PaladinState.Burrow, BurrowTicks);
            Projectile.netUpdate = true;
            _chargeDelay = order * ChargeStagger;
        }

        // Под целью: гул идёт за ней, пока не пора бить
        private void AIRumble()
        {
            _sink = FrameHeight;
            RumbleFx();
            if (!IsOwner)
                return;
            NPC target = Target;
            if (target != null && target.CanBeChasedBy(Projectile) && Timer > 3f
                && Math.Abs(target.Center.X - Projectile.Center.X) > 6f)
            {
                float x = MathHelper.Lerp(Projectile.Center.X, target.Center.X, 0.35f);
                float ground = CrabMage.GroundBelow(x, target.Bottom.Y - 16f);
                if (!float.IsNaN(ground) && ground - target.Bottom.Y <= MaxTargetGroundGap)
                {
                    Projectile.Bottom = new Vector2(x, ground);
                    _groundY = ground;
                    if ((int)Timer % 4 == 0)
                        Projectile.netUpdate = true;
                }
            }
            if (Timer <= 0f)
                EnterState(PaladinState.Emerge, UppercutEmergeTicks);
        }

        // Конец выхода с ударом: подбрасывает себя вверх, к цели
        private void Launch()
        {
            NPC target = Target;
            float dx = target != null
                ? MathHelper.Clamp((target.Center.X - Projectile.Center.X) * 0.08f, -UppercutDriftX, UppercutDriftX)
                : 0f;
            Projectile.velocity = new Vector2(dx, -UppercutLaunch);
            _uppercutAir = true;
            _uppercut = false;
            EnterState(PaladinState.Walk, 0);
        }

        // ---------- Эффекты (у всех клиентов) ----------

        private static void Cracks(Vector2 ground, int stage, int radiusTiles)
        {
            int tx = (int)(ground.X / 16f);
            int ty = (int)((ground.Y + 2f) / 16f);
            for (int x = tx - radiusTiles; x <= tx + radiusTiles; x++)
                SoAParticles.SpawnTileCrack(x, ty, stage, 220);
        }

        private bool NearLocalPlayer(Vector2 at, float range = 1400f) => !Main.dedServ && Main.LocalPlayer.Distance(at) < range;

        // Нырок по приказу рога: песок фонтанчиком, а не тихо
        private void DiveFx()
        {
            if (Main.dedServ)
                return;
            Vector2 ground = GroundPoint;
            SoAImpactFx.Burst(ground, 70f, Color.Lerp(King_crab.DustTone(ground), Color.White, 0.3f), King_crab.DustTone(ground), 8, half: true);
            SandSpray(8);
        }

        // Гул начался: кочка растёт весь гул, первые трещины, скрежет под землёй
        private void BeginRumbleFx()
        {
            if (Main.dedServ)
                return;
            float k = Crescendo;
            Vector2 ground = GroundPoint;
            SoAParticles.SpawnHeave(ground.X, ground.Y, 40f * k, 8f * k, King_crab.DustTone(ground), RumbleTicks + 10, 0.92f);
            Cracks(ground, 0, 1);
            SoundEngine.PlaySound(CrabSounds.UndergroundGrind with { Volume = 0.3f + 0.08f * k, Pitch = -0.3f }, ground);
            if (NearLocalPlayer(ground))
                ScreenShake.Punch(ground, Vector2.UnitY, 0.8f * k, 14f, RumbleTicks, 1600f, "SoA_PaladinRumble" + Projectile.whoAmI);
        }

        // Пока гудит: песчинки подпрыгивают всё выше, трещины углубляются к удару
        private void RumbleFx()
        {
            if (Main.dedServ)
                return;
            float k = Crescendo;
            Vector2 ground = GroundPoint;
            float t = 1f - Math.Max(0f, Timer) / RumbleTicks;
            if ((int)Timer % 2 == 0)
            {
                Color dust = King_crab.DustTone(ground);
                int grains = 2 + (int)(t * 3f);
                for (int i = 0; i < grains; i++)
                {
                    SoAParticles.SpawnGrain(ground + new Vector2(Main.rand.NextFloatDirection() * 20f * k, -2f),
                        new Vector2(Main.rand.NextFloatDirection() * 0.6f, -Main.rand.NextFloat(1.5f, 3.5f + 3f * t)), dust, 24);
                }
                Dust d = Dust.NewDustDirect(ground - new Vector2(16f, 4f), 32, 4, King_crab.GroundDustType(ground));
                d.velocity = new Vector2(Main.rand.NextFloatDirection(), -Main.rand.NextFloat(1f, 2.5f));
            }
            if ((int)Timer == RumbleTicks / 2)
                Cracks(ground, 1, 1);
        }

        // Вырвался: золотая звезда, столб песка, кольцо, вал пыли, куски настоящих блоков, свист меча
        private void UppercutBurstFx()
        {
            if (Main.dedServ)
                return;
            float k = Crescendo;
            Vector2 ground = GroundPoint;
            Color dust = King_crab.DustTone(ground);
            Color shade = King_crab.DustShade(ground);
            Color soil = King_crab.GroundColor(ground);

            SoAImpactFx.Burst(ground, 150f * k, GoldCore, GoldRim, 10, half: true);
            SoAImpactFx.Pillar(ground, 48f * k, 120f * k, dust, shade, 34);
            SoAImpactFx.Arc(ground, 300f * k, GoldCore, GoldRim, 16, half: true, delay: 1);
            SoAImpactFx.Dust(ground, 240f * k, 34f, dust, shade, 56, delay: 2);
            if (_chargeLast)
            {
                SoAImpactFx.Arc(ground, 620f * k, King_crab.ChitinCore, GoldRim, 22, half: true, delay: 3);
                SoAImpactFx.Pillar(ground + new Vector2(-30f, 0f), 34f, 80f, dust, shade, 30, delay: 2);
                SoAImpactFx.Pillar(ground + new Vector2(30f, 0f), 34f, 80f, dust, shade, 30, delay: 3);
            }
            SoAParticles.SpawnGlow(ground - new Vector2(0f, 14f), Vector2.Zero, GoldRim * 0.5f, 60f * k, 140f * k, 14);
            SoAParticles.AddLight(ground - new Vector2(0f, 24f), GoldRim, 2.2f * k, 16);

            // Комья грунта; куски настоящих блоков — только у последнего, самого сильного удара
            int clods = (int)(7 * k);
            for (int i = 0; i < clods; i++)
            {
                Vector2 at = ground + new Vector2(Main.rand.NextFloatDirection() * 14f, -4f);
                Vector2 v = new(Main.rand.NextFloatDirection() * 3f, -Main.rand.NextFloat(4f, 9f));
                SoAParticles.SpawnClod(at, v, new Color(soil.ToVector3() * Main.rand.NextFloat(0.7f, 1f)), Main.rand.NextFloat(3f, 6f), Main.rand.Next(40, 60));
            }
            if (_chargeLast)
            {
                int tx = (int)(ground.X / 16f);
                int ty = (int)((ground.Y + 2f) / 16f);
                for (int i = 0; i < 2; i++)
                {
                    Vector2 v = new((i == 0 ? -1f : 1f) * Main.rand.NextFloat(1.5f, 3f), -Main.rand.NextFloat(5f, 7f));
                    SoAParticles.SpawnTileChunk(ground + new Vector2(0f, -6f), v, tx + (i == 0 ? -1 : 1), ty, soil, 45);
                }
            }
            for (int i = 0; i < 20; i++)
            {
                Vector2 v = new(Main.rand.NextFloatDirection() * 5f, -Main.rand.NextFloat(3f, 10f));
                SoAParticles.SpawnGrain(ground + new Vector2(Main.rand.NextFloatDirection() * 10f, -2f), v, dust, Main.rand.Next(30, 50));
            }
            int dustType = King_crab.GroundDustType(ground);
            for (int i = 0; i < 12; i++)
            {
                Dust d = Dust.NewDustDirect(ground - new Vector2(12f, 6f), 24, 6, dustType);
                d.velocity = new Vector2(Main.rand.NextFloatDirection() * 2f, -Main.rand.NextFloat(4f, 9f));
                d.scale = Main.rand.NextFloat(1f, 1.5f);
            }
            Cracks(ground, _chargeLast ? 3 : 2, 1);

            SoundEngine.PlaySound(CrabSounds.GroundRupture with { Volume = 0.35f + 0.12f * k, Pitch = 0.35f - 0.1f * _chargeOrder }, ground);
            SoundEngine.PlaySound(CrabSounds.ShellEmerge with { Volume = 0.5f, Pitch = 0.2f }, ground);
            SoundEngine.PlaySound(SoundID.Item1 with { Volume = 0.85f, Pitch = -0.3f }, ground);
            if (NearLocalPlayer(ground))
                ScreenShake.Punch(ground, -Vector2.UnitY, 2.2f * k, 10f, 14, 1600f, "SoA_PaladinBurst" + Projectile.whoAmI);
        }

        // Взлёт: крутится, за ним золотой след и осыпающийся песок; после взлёта докручивает оборот
        private void UpdateSpin()
        {
            if (UppercutRising)
            {
                _spin += _facing * SpinSpeed;
                SoAParticles.SpawnStreak(Projectile.Center + Main.rand.NextVector2Circular(8f, 6f),
                    new Vector2(Projectile.velocity.X * -0.1f, 2.2f), GoldCore * 0.85f, 2f, 0f, 10, 2.2f);
                if (Main.rand.NextBool(2))
                {
                    Vector2 ground = GroundPoint;
                    SoAParticles.SpawnGrain(Projectile.Center + Main.rand.NextVector2Circular(10f, 8f),
                        new Vector2(Main.rand.NextFloatDirection() * 0.8f, 0.5f), King_crab.DustTone(ground), 30);
                }
                return;
            }
            if (_spin == 0f)
                return;
            float full = MathHelper.TwoPi;
            float end = MathF.Ceiling(Math.Abs(_spin) / full) * full;
            _spin += Math.Sign(_spin) * SpinSpeed;
            if (Math.Abs(_spin) >= end)
                _spin = 0f;
        }

        // Попадание удара снизу (у владельца): стоп-кадр, звон клинка, враг подлетает
        private void OnUppercutHit(NPC target)
        {
            float k = Crescendo;
            _hitstop = UppercutHitstop;
            if (!target.boss && target.knockBackResist > 0f)
                target.velocity.Y = Math.Min(target.velocity.Y, -7.5f * target.knockBackResist * k);
            if (Main.dedServ)
                return;

            Vector2 at = Vector2.Clamp(Projectile.Center - new Vector2(0f, 22f), target.TopLeft, target.BottomRight);
            SoAImpactFx.Burst(at, 90f * Math.Min(k, 1.3f), GoldCore, GoldRim, 7);
            SoAImpactFx.Arc(at, 220f * k, King_crab.ChitinCore, GoldRim, 12, delay: 1);
            SoAParticles.SpawnGlint(at, Color.White, 22f, 10);
            SoAParticles.AddLight(at, GoldCore, 1.8f, 12);
            for (int i = 0; i < 10; i++)
            {
                Dust spark = Dust.NewDustPerfect(at, DustID.SilverFlame,
                    new Vector2(Main.rand.NextFloatDirection() * 3f, -Main.rand.NextFloat(2f, 6f)), 0, default, Main.rand.NextFloat(0.9f, 1.3f));
                spark.noGravity = true;
            }
            SoundEngine.PlaySound(CrabSounds.KnightBlock with { Volume = 0.55f, Pitch = 0.3f, PitchVariance = 0.1f }, at);
            if (Projectile.owner == Main.myPlayer)
                ScreenShake.Punch(at, -Vector2.UnitY, 2.6f * k, 12f, 12, 1600f, "SoA_PaladinUppercut");
        }

        // Приземлился после взлёта: тяжёлый шлепок и пыль
        private void UppercutLandFx()
        {
            if (Main.dedServ)
                return;
            Vector2 ground = Projectile.Bottom;
            Color dust = King_crab.DustTone(ground);
            SoAImpactFx.Dust(ground, 130f, 20f, dust, King_crab.DustShade(ground), 40);
            for (int i = 0; i < 8; i++)
            {
                SoAParticles.SpawnGrain(ground + new Vector2(Main.rand.NextFloatDirection() * 10f, -2f),
                    new Vector2(Main.rand.NextFloatDirection() * 3f, -Main.rand.NextFloat(1f, 3f)), dust, 30);
            }
            SoundEngine.PlaySound(CrabSounds.KnightStep with { Volume = 0.6f, Pitch = 0f }, ground);
        }
    }
}
