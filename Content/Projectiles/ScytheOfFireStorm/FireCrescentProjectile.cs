using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Buffs;

namespace SoADev.Content.Projectiles
{
    // Огненный серп Косы огненной бури — ответ на короткий клик без заряда.
    // Короткий бросок: быстро тормозит и гаснет, прошивает врагов и поджигает.
    // Раскалённая кромка дугой навстречу полёту, за ней срываются языки (ScytheFire.fx, CrescentPass)
    public class FireCrescentProjectile : ModProjectile
    {
        private const int Lifetime = 26;
        private const int FadeTicks = 10;
        private const float Drag = 0.92f;
        private const float ArcRadius = 34f;
        private const float ArcHalfAngle = 1.15f;
        private const float ArcThickness = 14f;
        private const float TailPerSpeed = 2.6f;    // длина языков на 1 px/тик скорости
        private const float MinTail = 12f;
        private const float HitRadius = 40f;
        private const int BurnTicks = 90;

        private float Fade => Math.Min(Projectile.timeLeft / (float)FadeTicks, 1f);

        public override string Texture => "SoADev/Content/Items/Weapons/ScytheOfFireStorm"; // сам не рисуется, см. PreDraw

        public override void SetDefaults()
        {
            Projectile.width = 16;
            Projectile.height = 16;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Magic;
            Projectile.penetrate = -1;
            Projectile.tileCollide = true;
            Projectile.ignoreWater = true;
            Projectile.timeLeft = Lifetime;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
        }

        public override void AI()
        {
            Projectile.velocity *= Drag;
            Projectile.rotation = Projectile.velocity.ToRotation();
            Lighting.AddLight(Projectile.Center, new Vector3(1.1f, 0.5f, 0.1f) * Fade);

            if (!Main.dedServ && Main.rand.NextBool(2))
            {
                Vector2 edge = ArcPoint(Main.rand.NextFloat(-ArcHalfAngle, ArcHalfAngle));
                Dust d = Dust.NewDustPerfect(edge, DustID.Torch, -Projectile.velocity * 0.2f);
                d.noGravity = true;
                d.scale = 1.2f * Fade;
                if (Main.rand.NextBool(3))
                    SoAParticles.SpawnEmber(edge, Projectile.velocity * 0.3f - Vector2.UnitY, new Color(254, 121, 10), 2f, 34);
            }
        }

        // Точка дуги: angle 0 — вершина серпа по ходу полёта
        private Vector2 ArcPoint(float angle)
        {
            Vector2 forward = Projectile.rotation.ToRotationVector2();
            return Projectile.Center - forward * (ArcRadius * 0.5f) + forward.RotatedBy(angle) * ArcRadius;
        }

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            Vector2 nearest = Vector2.Clamp(Projectile.Center, targetHitbox.TopLeft(), targetHitbox.BottomRight());
            return Vector2.DistanceSquared(nearest, Projectile.Center) <= HitRadius * HitRadius;
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
            => target.AddBuff(ModContent.BuffType<HellFireDebuff>(), BurnTicks);

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            SoundEngine.PlaySound(SoundID.Item20 with { Volume = 0.35f, Pitch = 0.2f, PitchVariance = 0.15f, MaxInstances = 3 }, Projectile.Center);
            for (int i = 0; i < 10; i++)
            {
                Dust d = Dust.NewDustPerfect(Projectile.Center, DustID.Torch, Main.rand.NextVector2Circular(4f, 4f));
                d.noGravity = true;
                d.scale = 1.4f;
            }
            return true;
        }

        public override bool PreDraw(ref Color lightColor)
        {
            SoAVfx.BeginPixelImmediate(Main.spriteBatch);
            ScytheFireFx.DrawCrescent(Main.spriteBatch, Projectile.Center, Projectile.rotation, ArcRadius, ArcThickness,
                MinTail + TailPerSpeed * Projectile.velocity.Length(), 1f - Fade, Projectile.identity * 0.137f % 1f);
            SoAVfx.EndPixelBatch(Main.spriteBatch);
            return false;
        }
    }
}
