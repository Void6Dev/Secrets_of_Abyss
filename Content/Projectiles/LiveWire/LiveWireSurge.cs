using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.Projectiles
{
    // Живой провод подрос (LiveWire.Feed): только вид, без урона. Пускает владелец, видят все.
    // Держится на игроке: в первый тик вспышка, кольцо электрической пыли и треск,
    // потом от игрока во все стороны бьют пиксельные молнии, вокруг него пульсирует
    // свечение, тело потрескивает искрами; всё мерцая гаснет за LifeTicks.
    // ai[0] = 1 — последний шаг роста: молний больше, они длиннее, вспышка ярче
    public class LiveWireSurge : ModProjectile
    {
        private const int LifeTicks = 50;
        private const int Rays = 6;
        private const int MaxedRays = 9;
        private const float RayLength = 80f;
        private const float MaxedRayLength = 120f;
        private const int FlickerTicks = 3;
        private const float GlowSize = 90f;
        private const int RingDust = 28;

        private bool _started;
        private int _seed;

        public override string Texture => "SoADev/Assets/Textures/Vfx/SoftGlow"; // рисуется молниями

        private bool Maxed => Projectile.ai[0] >= 1f;
        private float Life => Projectile.timeLeft / (float)LifeTicks;

        public override void SetDefaults()
        {
            Projectile.width = 8;
            Projectile.height = 8;
            Projectile.friendly = false;
            Projectile.hostile = false;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.timeLeft = LifeTicks;
        }

        public override void AI()
        {
            Player owner = Main.player[Projectile.owner];
            if (!owner.active)
            {
                Projectile.Kill();
                return;
            }
            Projectile.Center = owner.Center;
            Projectile.velocity = Vector2.Zero;
            if (Main.dedServ)
                return;

            if (!_started)
            {
                _started = true;
                _seed = Main.rand.Next(1 << 20);
                Start(owner);
            }

            Lighting.AddLight(owner.Center, LiveWireProjectile.ArcEdge.ToVector3() * (1.4f * Life));
            if (Main.rand.NextFloat() < Life)
            {
                Dust spark = Dust.NewDustDirect(owner.position, owner.width, owner.height, DustID.Electric, 0f, 0f, 0, default, 0.8f);
                spark.noGravity = true;
                spark.velocity *= 1.2f;
            }
            if (Main.rand.NextFloat() < Life * 0.6f)
                SoAParticles.SpawnStreak(owner.Center, Main.rand.NextVector2Unit() * Main.rand.NextFloat(3f, 6f),
                    LiveWireProjectile.SparkColor, 2f, 0.15f, Main.rand.Next(10, 18), 2f);
        }

        private void Start(Player owner)
        {
            Vector2 at = owner.Center;
            SoAImpactFx.Burst(at, Maxed ? 80f : 56f, LiveWireProjectile.ArcCore, LiveWireProjectile.ArcEdge, Maxed ? 12 : 9);
            SoAParticles.AddLight(at, LiveWireProjectile.ArcEdge, Maxed ? 2f : 1.5f, 14);
            // Кольцо разлетающейся пыли
            for (int i = 0; i < RingDust; i++)
            {
                Vector2 dir = Vector2.UnitX.RotatedBy(MathHelper.TwoPi * i / RingDust);
                Dust ring = Dust.NewDustPerfect(at + dir * 10f, DustID.Electric, dir * (Maxed ? 7f : 5f), 0, default, 1.1f);
                ring.noGravity = true;
            }
            for (int i = 0; i < 12; i++)
                SoAParticles.SpawnStreak(at, Main.rand.NextVector2Unit() * Main.rand.NextFloat(4f, 8f), LiveWireProjectile.SparkColor,
                    2f, 0.15f, Main.rand.Next(14, 22), 2f);
            SoundEngine.PlaySound(SoundID.Item94 with { Volume = Maxed ? 0.7f : 0.5f, Pitch = 0.2f }, at);
            SoundEngine.PlaySound(SoundID.Item93 with { Volume = 0.5f, Pitch = -0.2f }, at);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (!_started)
                return false;
            Vector2 center = Projectile.Center;
            int flicker = Projectile.timeLeft / FlickerTicks;
            float power = Life;
            // Под конец молнии мерцают
            if (power < 0.5f && flicker % 2 == 1)
                power *= 0.4f;

            Texture2D glow = SoAVfx.SoftGlow;
            float pulse = 0.8f + 0.2f * MathF.Sin(Projectile.timeLeft * 0.6f);
            Main.EntitySpriteDraw(glow, center - Main.screenPosition, null, SoAVfx.Additive(LiveWireProjectile.ArcEdge) * (0.6f * power * pulse),
                0f, glow.Size() / 2f, GlowSize * (Maxed ? 1.3f : 1f) / glow.Width, SpriteEffects.None, 0);

            int rays = Maxed ? MaxedRays : Rays;
            float length = Maxed ? MaxedRayLength : RayLength;
            // Молнии вытягиваются в первые тики, потом держатся и гаснут
            float reach = Math.Min(1f, (LifeTicks - Projectile.timeLeft + 1) / 6f);
            for (int i = 0; i < rays; i++)
            {
                int seed = _seed + i * 31 + flicker * 7;
                float angle = MathHelper.TwoPi * i / rays + (seed % 100) / 100f * 0.6f;
                float rayLength = length * reach * (0.65f + 0.35f * ((seed / 7) % 5) / 4f);
                Vector2 end = center + angle.ToRotationVector2() * rayLength;
                PixelLightning.Draw(center, end, seed, SoAVfx.Additive(LiveWireProjectile.ArcCore) * power,
                    SoAVfx.Additive(LiveWireProjectile.ArcEdge) * power, 10f, 7f, 0.3f, width: 1,
                    halo: LiveWireProjectile.ArcHalo * (0.8f * power), haloWidth: 1);
            }
            return false;
        }
    }
}
