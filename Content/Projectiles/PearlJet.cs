using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using SoADev.Common.Systems.Tide;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Content.Projectiles
{
    // Давление, выпущенное из жемчужины глубины (PearlPressurePlayer): удар воды на десять блоков, ai[0] — заряд.
    // Первая стена его останавливает. Вздутая порода лопается (SwollenWalls), затвор открывается, если заряда хватает
    // (PressureGateEntity). Врагов прошивает: их раздувает, добитых разрывает (PressureSwell)
    public class PearlJet : ModProjectile
    {
        public const float Speed = 20f;
        private const int FlyTicks = 8;         // Speed * FlyTicks — десять блоков
        private const int FadeTicks = 10;       // столько ещё виден след
        private const float TrailWidth = 64f, WidthPerCharge = 14f;

        private static readonly Color BubbleColor = new(190, 230, 255);
        private static readonly Color Foam = new(205, 235, 245);

        private Vector2 _from;

        public override string Texture => "Terraria/Images/Projectile_0";

        private static readonly SoundStyle WallHit = new("SoADev/Assets/Sounds/Tide/PearlJetHit") { PitchVariance = 0.08f, MaxInstances = 2 };

        private float Charge => Projectile.ai[0];
        private bool Stopped => Projectile.timeLeft <= FadeTicks;

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 34;
            Projectile.friendly = true;
            Projectile.penetrate = -1;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;    // один заряд — один удар
            Projectile.ignoreWater = true;
            Projectile.timeLeft = FlyTicks + FadeTicks;
        }

        public override bool? CanDamage() => Stopped ? false : null;

        public override bool TileCollideStyle(ref int width, ref int height, ref bool fallThrough, ref Vector2 hitboxCenterFrac)
        {
            width = height = 8;
            fallThrough = true;
            return true;
        }

        public override void AI()
        {
            if (_from == Vector2.Zero)
            {
                _from = Projectile.Center;
                SpawnMuzzle();
            }
            if (Stopped)
            {
                Projectile.velocity = Vector2.Zero;
                return;
            }

            SwellTargets();
            if (Hits(Projectile.Center))
                return;
            SpawnTrail();
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            if (!Hits(Projectile.Center + oldVelocity.SafeNormalize(Vector2.Zero) * 16f))
            {
                // Вздутая стена и затвор звучат сами, простая стена — здесь
                SoundEngine.PlaySound(WallHit with { Volume = 0.45f + 0.1f * Charge }, Projectile.Center);
                Stop(oldVelocity);
            }
            return false;
        }

        private bool Hits(Vector2 at)
        {
            if (Stopped || !SwollenWalls.Burst(at) && !PressureGateEntity.Strike(at, Charge))
                return false;
            Stop(Projectile.velocity);
            return true;
        }

        private void Stop(Vector2 velocity)
        {
            Projectile.velocity = Vector2.Zero;
            Projectile.timeLeft = FadeTicks;
            SpawnSplash(velocity.SafeNormalize(Vector2.UnitY));
        }

        // Удар засчитает ванильный код в конце этого тика, а раздувать надо у всех и заранее: убитого потом не найти
        private void SwellTargets()
        {
            Rectangle reach = Projectile.Hitbox;
            reach.Offset(Projectile.velocity.ToPoint());
            reach = Rectangle.Union(reach, Projectile.Hitbox);
            foreach (NPC npc in Main.ActiveNPCs)
                if (!npc.friendly && !npc.dontTakeDamage && npc.Hitbox.Intersects(reach) && npc.TryGetGlobalNPC(out PressureSwell swell))
                    swell.Start();
        }

        #region Эффекты

        private void SpawnMuzzle()
        {
            if (Main.dedServ)
                return;
            Color heat = PearlPressurePlayer.Heat(Charge);
            Vector2 direction = Projectile.velocity.SafeNormalize(Vector2.UnitX);
            SoundEngine.PlaySound(SoundID.Item14 with { Volume = 0.5f, Pitch = 0.35f }, _from);
            SoundEngine.PlaySound(SoundID.Item85 with { Volume = 0.9f, Pitch = -0.2f }, _from);
            SoAParticles.SpawnGlow(_from, direction * 2f, heat, 40f, 110f, 14);
            SoAParticles.AddLight(_from, heat, 0.7f + 0.2f * Charge, 16);
            ScreenShake.Punch(_from, -direction, 2f + Charge, 9f, 14, 900f, "SoAPearlJet");
        }

        private void SpawnTrail()
        {
            if (Main.dedServ)
                return;
            Vector2 direction = Projectile.velocity / Speed, side = direction.RotatedBy(MathHelper.PiOver2);
            float half = (TrailWidth + WidthPerCharge * Charge) * 0.24f;
            Color heat = PearlPressurePlayer.Heat(Charge);
            for (int i = 0; i < 7; i++)
            {
                Vector2 at = Projectile.Center + side * Main.rand.NextFloatDirection() * half - direction * Main.rand.NextFloat(Speed);
                SoAParticles.SpawnBubble(at, direction * Main.rand.NextFloat(2f, 9f) + Main.rand.NextVector2Circular(1.5f, 1.5f),
                    Main.rand.NextFloat(3f, 8f), BubbleColor, Main.rand.Next(30, 70));
            }
            for (int i = 0; i < 2; i++)
                SoAParticles.SpawnCloud(Projectile.Center + side * Main.rand.NextFloatDirection() * half * 0.7f - direction * Main.rand.NextFloat(Speed),
                    direction * Main.rand.NextFloat(2f, 5f), Foam, 2, 0.6f, Main.rand.Next(14, 26));
            for (int i = 0; i < 3; i++)
                SoAParticles.SpawnStreak(Projectile.Center + side * Main.rand.NextFloatDirection() * half, direction * Main.rand.NextFloat(9f, 15f),
                    heat, 2f, 0f, 12);
            SoAParticles.AddLight(Projectile.Center, heat, 0.4f, 10);
        }

        // Удар в стену: пена расходится вдоль неё и назад
        private void SpawnSplash(Vector2 direction)
        {
            if (Main.dedServ)
                return;
            for (int i = 0; i < 18; i++)
            {
                Vector2 spread = -direction.RotatedBy(Main.rand.NextFloatDirection() * 1.5f) * Main.rand.NextFloat(1.5f, 6f);
                SoAParticles.SpawnBubble(Projectile.Center + direction * 8f, spread, Main.rand.NextFloat(3f, 8f), BubbleColor, Main.rand.Next(30, 60));
                if (i % 3 == 0)
                    SoAParticles.SpawnCloud(Projectile.Center + direction * 8f, spread * 0.6f, Foam, 2, 0.45f, 34);
            }
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Vector2 path = Projectile.Center - _from;
            float length = path.Length();
            if (length < 8f)
                return false;
            float opacity = Math.Min(Projectile.timeLeft / (float)FadeTicks, 1f);
            SoAVfx.BeginAdditive(Main.spriteBatch);
            // Шлейф развёрнут остриём назад: из жемчужины струя выходит узкой и к концу расширяется
            SoAVfx.DrawSpeedRush(Main.spriteBatch, _from + path * 0.5f, path.ToRotation() + MathHelper.Pi, length + 24f,
                TrailWidth + WidthPerCharge * Charge, 1f, opacity);
            SoAVfx.EndAdditive(Main.spriteBatch);
            return false;
        }

        #endregion
    }
}
