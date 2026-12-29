using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Projectiles
{
    // Известковая пробка балянуса-пушкаря: летит дугой. На воздухе падает с обычной тяжестью,
    // в воде вязнет — тормозит и опускается медленно. О тайл или игрока рассыпается крошкой.
    // Прицел (Aim) прогоняет полёт той же физикой (Step), поэтому попадает и с потолка, и через воду
    public class BarnaclePlug : ModProjectile
    {
        private const int Size = 12;
        private const float AirGravity = 0.22f;
        private const float WaterGravity = 0.07f;
        private const float WaterDrag = 0.975f;
        private const float MaxFall = 12f;

        public override void SetDefaults()
        {
            Projectile.width = Size;
            Projectile.height = Size;
            Projectile.hostile = true;
            Projectile.friendly = false;
            Projectile.tileCollide = true;
            Projectile.ignoreWater = true;   // скорость в воде задаёт Step
            Projectile.penetrate = 1;
            Projectile.timeLeft = 300;
            Projectile.aiStyle = -1;
        }

        // Один тик полёта; одинаков для снаряда и для прицела
        internal static Vector2 Step(Vector2 center, Vector2 velocity)
        {
            if (Collision.WetCollision(center - new Vector2(Size / 2f), Size, Size))
            {
                velocity *= WaterDrag;
                velocity.Y += WaterGravity;
            }
            else
            {
                velocity.Y += AirGravity;
            }
            if (velocity.Y > MaxFall)
                velocity.Y = MaxFall;
            return velocity;
        }

        // Перебор углов в конусе вокруг нормали и нескольких скоростей, потом точнее вокруг лучшего;
        // лучший — тот, что проходит ближе всего к цели, при почти равных — более быстрый полёт
        internal static Vector2 Aim(Vector2 from, Vector2 target, Vector2 normal)
        {
            float baseAngle = normal.ToRotation();
            float bestAngle = baseAngle, bestSpeed = 8f;
            float bestScore = float.MaxValue;

            void Search(float a0, float a1, float aStep, float s0, float s1, float sStep)
            {
                for (float a = a0; a <= a1; a += aStep)
                {
                    for (float speed = s0; speed <= s1; speed += sStep)
                    {
                        float score = Simulate(from, a.ToRotationVector2() * speed, target);
                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestAngle = a;
                            bestSpeed = speed;
                        }
                    }
                }
            }

            Search(baseAngle - 1.3f, baseAngle + 1.3f, 0.065f, MinSpeed, MaxSpeed, 1.3f);
            float ca = bestAngle, cs = bestSpeed;
            Search(ca - 0.065f, ca + 0.065f, 0.0125f, Math.Max(MinSpeed, cs - 1.3f), Math.Min(MaxSpeed, cs + 1.3f), 0.26f);
            return bestAngle.ToRotationVector2() * bestSpeed;
        }

        private const float MinSpeed = 5.5f;
        private const float MaxSpeed = 12f;

        private static float Simulate(Vector2 p, Vector2 v, Vector2 target)
        {
            float closest = float.MaxValue;
            int when = 0;
            for (int t = 1; t <= 150; t++)
            {
                v = Step(p, v);
                p += v;
                float d = Vector2.Distance(p, target);
                if (d < closest)
                {
                    closest = d;
                    when = t;
                }
                if (t > 3 && Collision.SolidCollision(p - new Vector2(Size / 2f), Size, Size))
                    break;
                if (v.Y > 0f && p.Y > target.Y + 240f)
                    break;
            }
            return Math.Max(closest, 6f) + when * 0.05f;
        }

        public override void AI()
        {
            Projectile.velocity = Step(Projectile.Center, Projectile.velocity);
            Projectile.rotation += Projectile.velocity.X * 0.05f + 0.05f;
            if (Main.netMode != NetmodeID.Server && Projectile.wet && Main.rand.NextBool(4))
            {
                Dust bubble = Dust.NewDustPerfect(Projectile.Center, DustID.BreatheBubble, -Projectile.velocity * 0.1f, 0, default, 0.8f);
                bubble.noGravity = true;
            }
        }

        public override void OnKill(int timeLeft)
        {
            SoundEngine.PlaySound(SoundID.Dig with { Pitch = 0.5f, Volume = 0.6f }, Projectile.Center);
            for (int i = 0; i < 8; i++)
                Dust.NewDust(Projectile.position, Projectile.width, Projectile.height, DustID.Pearlsand,
                    Projectile.velocity.X * 0.2f, Projectile.velocity.Y * 0.2f);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            Main.EntitySpriteDraw(tex, (Projectile.Center - Main.screenPosition).Floor(), null, lightColor, Projectile.rotation,
                tex.Size() / 2f, 1f, SpriteEffects.None, 0);
            return false;
        }
    }
}
