using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.Projectiles
{
    // След огненного рывка Когтей: чёрная тень с лавовыми жилами и раскалённым ядром (DashPass).
    // Только визуал, урона нет. Снаряд ставит тот, кто рвётся, — сеть показывает след всем.
    //   Projectile.Center — старт, ai[0] — угол отрезка, ai[1] — его длина,
    //   ai[2] — задержка в тиках: рывок, скользящий вдоль пола или стены, — это два отрезка,
    //   второй загорается, когда до него долетел игрок (LavaClawsPlayer.StartDash)
    public class LavaClawDashTrail : ModProjectile
    {
        public override string Texture => "SoADev/Assets/Textures/Vfx/SoftGlow";

        private const float RevealSpeed = 52f; // px/тик — скорость самого рывка (LavaClawsPlayer.DashSpeed)
        private const int BurnTicks = 12;      // след горит в полную силу
        private const int CoolTicks = 58;      // и потом истлевает от старта к концу
        private const float EmberStep = 26f;   // шаг угольков, всплывающих со следа

        private float Angle => Projectile.ai[0];
        private float Length => Projectile.ai[1];
        private float Delay => Projectile.ai[2];
        private ref float Age => ref Projectile.localAI[0];
        private float Lit => Age - Delay;     // тиков с тех пор, как до отрезка долетел игрок

        public override void SetDefaults()
        {
            Projectile.width = 2;
            Projectile.height = 2;
            Projectile.aiStyle = -1;
            Projectile.friendly = false;
            Projectile.hostile = false;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.timeLeft = BurnTicks + CoolTicks;
        }

        private float Cool => MathHelper.Clamp((Lit - BurnTicks) / CoolTicks, 0f, 1f);
        private float Head => MathHelper.Clamp(Lit / Math.Max(1f, Length / RevealSpeed), 0f, 1f);

        public override void AI()
        {
            if (Age == 0f)
                Projectile.timeLeft += (int)Math.Ceiling(Delay); // задержка не съедает время горения
            Age++;
            Projectile.velocity = Vector2.Zero;
            if (Main.dedServ || Length < 1f || Lit <= 0f)
                return;

            Vector2 axis = Angle.ToRotationVector2();
            float heat = 1f - Cool;
            for (float along = EmberStep * 0.5f; along < Length * Head; along += EmberStep)
            {
                Vector2 at = Projectile.Center + axis * along;
                Lighting.AddLight(at, LavaClawFx.LavaOrange.ToVector3() * (0.55f * heat));
                if (Main.rand.NextBool(7) && heat > 0.15f)
                {
                    SoAParticles.SpawnEmber(at + Main.rand.NextVector2Circular(8f, 8f),
                        new Vector2(Main.rand.NextFloatDirection() * 0.4f, -Main.rand.NextFloat(0.5f, 1.6f)),
                        Color.Lerp(LavaClawFx.DeepRed, LavaClawFx.LavaOrange, heat), Main.rand.NextBool(4) ? 4f : 2f, Main.rand.Next(30, 60));
                }
            }
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (Length < 1f || Lit <= 0f)
                return false;

            SpriteBatch sb = Main.spriteBatch;
            float head = Head;
            SoAVfx.BeginPixelImmediate(sb);
            LavaClawFx.DrawDash(Projectile.Center, Angle, Length, head, Cool, Projectile.identity * 0.6180339f % 1f);
            SoAVfx.EndPixelBatch(sb);
            return false;
        }
    }
}
