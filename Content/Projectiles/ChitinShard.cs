using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.Projectiles
{
    // Осколок лопнувшего панциря хитинового комплекта (ChitinSetPlayer). ai[0] — вид осколка
    public class ChitinShard : ModProjectile
    {
        public const int Variants = 3;

        private const int StraightTicks = 18;      // столько летит прямо, потом падает
        private const float Gravity = 0.35f;
        private const float MaxFallSpeed = 14f;

        private static readonly Color ShellColor = new(214, 35, 31);

        public override void SetStaticDefaults() => Main.projFrames[Type] = Variants;

        public override void SetDefaults()
        {
            Projectile.width = 8;
            Projectile.height = 8;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Generic;
            Projectile.penetrate = 1;
            Projectile.timeLeft = 120;
            // Осколки прилетают пачкой: общая неуязвимость врага съела бы все, кроме первого
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
        }

        public override void AI()
        {
            Projectile.frame = (int)Projectile.ai[0] % Variants;
            Projectile.rotation += Projectile.velocity.X * 0.04f + (Projectile.velocity.X >= 0f ? 0.12f : -0.12f);
            if (++Projectile.localAI[0] > StraightTicks)
                Projectile.velocity.Y = MathHelper.Min(Projectile.velocity.Y + Gravity, MaxFallSpeed);
        }

        public override void OnKill(int timeLeft)
        {
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(SoundID.Dig with { Pitch = 0.6f, Volume = 0.35f, MaxInstances = 3 }, Projectile.Center);
            for (int i = 0; i < 3; i++)
                SoAParticles.SpawnShard(Projectile.Center, -Projectile.velocity * 0.15f + Main.rand.NextVector2Circular(1.5f, 1.5f),
                    ShellColor, Main.rand.NextFloat(2f, 3.5f), 30);
        }
    }
}
