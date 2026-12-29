using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Buffs;

namespace SoADev.Content.Projectiles
{
    // Взрыв Инферно-сюрикена (см. FireBurstProjectile): от маленького хлопка лёгкого броска
    // до широкого взрыва на полном Жаре. Выглядит как ванильный взрыв (граната, взрывная пуля):
    // пыль факела, дым и клубы дыма — без своих свечений и колец.
    //   ai[0] — радиус, ai[1] — сила эффектов 0..1
    public class InfernoShurikenBurst : FireBurstProjectile
    {
        private const float PunchIntensity = 0.3f;   // тряска камеры — только у идеального броска
        private const int HellFireTicks = 300;

        protected override DamageClass BurstDamageClass => DamageClass.Ranged;
        protected override float CameraPunch => Intensity >= PunchIntensity ? 6f * Intensity : 0f;

        protected override void SpawnParticles(Vector2 at, float intensity)
        {
            float reach = Radius / 48f;
            int fire = 16 + (int)(24 * intensity);
            for (int i = 0; i < fire; i++)
            {
                Dust d = Dust.NewDustPerfect(at + Main.rand.NextVector2Circular(8f, 8f), DustID.Torch,
                    Main.rand.NextVector2Circular(5f, 5f) * reach, 100, default, Main.rand.NextFloat(2f, 3.5f));
                d.noGravity = true;
                if (Main.rand.NextBool(3))
                {
                    d.noGravity = false;
                    d.scale *= 0.6f;
                }
            }
            for (int i = 0; i < 6 + (int)(8 * intensity); i++)
            {
                Dust d = Dust.NewDustPerfect(at + Main.rand.NextVector2Circular(10f, 10f), DustID.Smoke,
                    Main.rand.NextVector2Circular(2.5f, 2.5f) * reach, 100, default, Main.rand.NextFloat(1.4f, 2f));
                d.velocity.Y -= 0.8f;
            }
            int gores = intensity >= PunchIntensity ? 3 : 1;
            for (int i = 0; i < gores; i++)
            {
                Gore g = Gore.NewGoreDirect(Projectile.GetSource_FromThis(), at - new Vector2(24f), Main.rand.NextVector2Circular(1.5f, 1.5f),
                    GoreID.Smoke1 + Main.rand.Next(3));
                g.scale = 0.8f + 0.3f * intensity;
            }
            Lighting.AddLight(at, new Vector3(1f, 0.45f, 0.1f) * (1.5f + intensity));
        }

        // Огонь и дым — пылью; сам снаряд не рисуется
        public override bool PreDraw(ref Color lightColor) => false;

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            target.AddBuff(ModContent.BuffType<HellFireDebuff>(), HellFireTicks);
            InfernoEmberGlobalNPC.Mark(target, Projectile.owner, HellFireTicks);
        }
    }
}
