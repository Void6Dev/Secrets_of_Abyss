using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.Projectiles
{
    // Взрыв лавовой метки Когтей: снаряд игрока, поставившего метку (см. FireBurstProjectile).
    // Первым вспыхивает клеймо — три гигантских разреза по углу последнего удара, — затем
    // звезда, шар, выгорающий изнутри, и рваный фронт. Комья лавы разлетаются и застывают на полу.
    //   damage — накопленный меткой урон, ai[0] — радиус взрыва, ai[1] — угол последнего удара
    public class LavaClawBurst : FireBurstProjectile
    {
        private const float MinRadius = 90f;
        private const float MaxRadius = 180f;
        public const float FullIntensityDamage = 350f; // с какого накопленного урона взрыв максимален

        protected override DamageClass BurstDamageClass => DamageClass.Melee;
        protected override float DefaultRadius => MinRadius;
        protected override float Intensity => MathHelper.Clamp((Radius - MinRadius) / (MaxRadius - MinRadius), 0f, 1f);
        protected override int Lifetime => 34;     // урон всё так же только в первые тики

        public static float RadiusFor(int accumulatedDamage)
            => MathHelper.Lerp(MinRadius, MaxRadius, MathHelper.Clamp(accumulatedDamage / FullIntensityDamage, 0f, 1f));

        protected override void SpawnParticles(Vector2 at, float intensity)
        {
            float power = 0.6f + 0.6f * intensity;

            for (int i = 0; i < SparkCount; i++)
            {
                Vector2 dir = Main.rand.NextVector2Unit();
                SoAParticles.SpawnStreak(at + dir * 10f, dir * Main.rand.NextFloat(5f, 14f) * power,
                    Color.Lerp(LavaOrange, HotWhite, Main.rand.NextFloat(0.5f)), Main.rand.NextFloat(2.5f, 4.5f),
                    gravity: 0.18f, life: Main.rand.Next(20, 36), lengthPerSpeed: 2.6f);
            }

            // Комья лавы: летят дугой и остывают там, где упали
            for (int i = 0; i < 16 + (int)(22 * intensity); i++)
            {
                Vector2 velocity = Main.rand.NextVector2Circular(8.5f, 8.5f) * power + new Vector2(0f, -3.5f);
                SoAParticles.SpawnMolten(at + Main.rand.NextVector2Circular(Radius * 0.25f, Radius * 0.25f), velocity,
                    Main.rand.NextBool(2) ? 4f : 2f, Main.rand.Next(80, 160));
            }

            // Угольки висят над воронкой дольше всего остального
            for (int i = 0; i < 14 + (int)(20 * intensity); i++)
            {
                Vector2 offset = Main.rand.NextVector2Circular(Radius * 0.7f, Radius * 0.7f);
                SoAParticles.SpawnEmber(at + offset, offset * 0.015f + new Vector2(0f, -Main.rand.NextFloat(0.4f, 1.8f)),
                    Color.Lerp(LavaOrange, DeepRed, Main.rand.NextFloat()), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(60, 120));
            }

            for (int i = 0; i < 8; i++)
            {
                SoAParticles.SpawnSmoke(at + Main.rand.NextVector2Circular(Radius * 0.35f, Radius * 0.35f),
                    new Vector2(Main.rand.NextFloatDirection() * 1.2f, -Main.rand.NextFloat(0.6f, 1.8f)),
                    new Color(46, 30, 30), 40f, 110f + 60f * intensity, 0.5f, Main.rand.Next(55, 90));
            }

            SoAParticles.SpawnGlow(at, Vector2.Zero, HotWhite * 0.7f, Radius * 0.5f, Radius * 1.5f, 10);
            SoAParticles.AddLight(at, LavaOrange, 2.4f + 1.4f * intensity, 26);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            SpriteBatch sb = Main.spriteBatch;
            SoAVfx.BeginPixelImmediate(sb);
            LavaClawFx.DrawBurst(Projectile.Center, Radius, Age / Lifetime, Projectile.ai[1], Intensity,
                Projectile.identity * 0.6180339f % 1f);
            SoAVfx.EndPixelBatch(sb);
            return false;
        }
    }
}
