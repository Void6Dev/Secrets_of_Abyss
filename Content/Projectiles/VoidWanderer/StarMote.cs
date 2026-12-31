using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Content.Projectiles.VoidWandererFight
{
    // Пыль кометы: осыпалась со следа, повисла, вспыхнула — и летит за игроком. Поворачивает плохо: уводить её
    // надо кругом или пропустить мимо себя. ai[0] — сколько висит, ai[1] — оттенок 0..1
    public class StarMote : ModProjectile
    {
        private const int HuntTicks = 120, FadeTicks = 20;
        private const float MaxSpeed = 10f, Accel = 0.24f, Turn = 0.052f;
        private const int Tail = 24;

        private ref float Age => ref Projectile.localAI[0];
        private float Hunt => Age - Projectile.ai[0];       // тики охоты; минус — ещё висит

        public override string Texture => "SoADev/Assets/Textures/Vfx/SoftGlow";     // рисуется пикселями

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailCacheLength[Type] = Tail;
            ProjectileID.Sets.TrailingMode[Type] = 0;
        }

        public override void SetDefaults()
        {
            Projectile.width = 12;
            Projectile.height = 12;
            Projectile.hostile = true;
            Projectile.tileCollide = false;
            Projectile.timeLeft = 220;
        }

        public override bool CanHitPlayer(Player target) => Hunt > 6f;

        public override void AI()
        {
            Age++;
            Lighting.AddLight(Projectile.Center, VoidWanderer.IrisColor(Projectile.ai[1]).ToVector3() * 0.3f);
            if (Hunt < 0f)
            {
                Projectile.velocity *= 0.93f;
                Projectile.velocity.Y += 0.03f;
                return;
            }
            if (Hunt == 0f && Projectile.ai[1] < 0.25f && !Main.dedServ)
                SoundEngine.PlaySound(SoundID.Item25 with { Pitch = 0.6f, Volume = 0.3f, MaxInstances = 3 }, Projectile.Center);
            if (Hunt > HuntTicks + FadeTicks)
            {
                Projectile.Kill();
                return;
            }
            Player near = Main.player[Player.FindClosest(Projectile.position, Projectile.width, Projectile.height)];
            Vector2 way = near.Center - Projectile.Center;
            float speed = MathF.Min(Projectile.velocity.Length() + Accel, MaxSpeed);
            float now = Projectile.velocity.ToRotation();
            if (Hunt < 8f)
                now = now.AngleLerp(way.ToRotation(), 0.35f);
            else if (Hunt < HuntTicks)
                now += MathHelper.Clamp(MathHelper.WrapAngle(way.ToRotation() - now), -Turn, Turn);
            Projectile.velocity = now.ToRotationVector2() * MathF.Max(speed, 1f);
            if (Main.rand.NextBool(6))
                VoidWanderer.Spark(Projectile.Center, Projectile.velocity * 0.1f, 0.7f);
        }

        public override void OnHitPlayer(Player target, Player.HurtInfo info) => Projectile.Kill();

        public override void OnKill(int timeLeft)
        {
            for (int i = 0; i < 4 && !Main.dedServ; i++)
                VoidWanderer.Spark(Projectile.Center, Main.rand.NextVector2Circular(2f, 2f), 0.8f);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            SpriteBatch sb = Main.spriteBatch;
            Color tone = VoidWanderer.IrisColor(Projectile.ai[1]);
            float alpha = 1f - MathHelper.Clamp((Hunt - HuntTicks) / FadeTicks, 0f, 1f);
            float wake = MathHelper.Clamp(1f + Hunt / 10f, 0f, 1f);        // просыпается — разгорается
            SoAVfx.BeginPixelDeferred(sb);
            // Трассер: тёмная кромка, цветная лента и белая жила у самой звезды. Слоями, иначе кромка ложилась бы на соседний отрезок
            for (int layer = 0; layer < 3 && Hunt > 0f; layer++)
            {
                for (int i = layer == 2 ? Tail / 2 : Tail - 1; i > 0; i--)
                {
                    if (Projectile.oldPos[i] == Vector2.Zero)
                        continue;
                    float left = 1f - i / (float)Tail;
                    Vector2 a = Projectile.oldPos[i] + Projectile.Size / 2f, b = Projectile.oldPos[i - 1] + Projectile.Size / 2f;
                    int edge = left > 0.7f ? 4 : left > 0.35f ? 2 : 0;
                    if (layer == 0)
                        VoidWanderer.Stroke(sb, a, b, new Color(8, 5, 32) * (0.45f * left * alpha), edge + 2);
                    else if (layer == 1)
                        VoidWanderer.Stroke(sb, a, b, tone * (MathF.Min(1f, left * 1.25f) * 0.85f * alpha), edge);
                    else
                        VoidWanderer.Stroke(sb, a, b, Color.White * ((left * 2f - 1f) * alpha), left > 0.8f ? 1 : 0);
                }
            }
            Vector2 at = VoidWanderer.Snap(Projectile.Center);
            VoidWanderer.Pixels(sb, at - new Vector2(4f), 10, 10, new Color(8, 5, 32) * (0.6f * alpha * wake));
            VoidWanderer.Cross(sb, at, wake >= 1f ? 3 : 2, tone * alpha);
            VoidWanderer.Cross(sb, at, 1, Color.Lerp(tone, Color.White, wake) * alpha);
            SoAVfx.EndPixelBatch(sb);
            return false;
        }
    }
}
