using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Content.NPCs.Bosses;

namespace SoA.Content.Projectiles.VoidWandererFight
{
    // Ядро из краденой пушки: летит прямо, сквозь постройки, и рвётся на отметке. Ранит и самого скитальца, если
    // подвести его под выстрел. ai[0] — босс, ai[1], ai[2] — отметка.
    // Спрайт — 4 кадра поворота, тёмный чугун с огненной каймой: на космосе арены видна она
    public class StolenCannonball : ModProjectile
    {
        internal const float Speed = 17f;
        internal const float Blast = 74f;
        private const int Tail = 10, BlastTicks = 12, HurtTicks = 4;
        private const int SafeTicks = 8;

        private ref float Age => ref Projectile.localAI[0];
        private ref float Burst => ref Projectile.localAI[1];       // тики взрыва

        private Vector2 Mark => new(Projectile.ai[1], Projectile.ai[2]);

        public override string Texture => "SoA/Content/Projectiles/VoidWanderer/StolenCannonball";

        public override void SetStaticDefaults()
        {
            Main.projFrames[Type] = 4;
            ProjectileID.Sets.TrailCacheLength[Type] = Tail;
            ProjectileID.Sets.TrailingMode[Type] = 0;
        }

        public override void SetDefaults()
        {
            Projectile.width = 26;
            Projectile.height = 26;
            Projectile.hostile = true;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.timeLeft = 160;
        }

        public override void AI()
        {
            if (++Age == 1f && !Main.dedServ)
            {
                SoundEngine.PlaySound(SoundID.Item14 with { Pitch = 0.1f, Volume = 0.9f, MaxInstances = 6 }, Projectile.Center);
                for (int i = 0; i < 16; i++)
                {
                    Vector2 puff = Projectile.velocity.SafeNormalize(Vector2.UnitY).RotatedByRandom(0.5) * Main.rand.NextFloat(1f, 8f);
                    Dust.NewDustPerfect(Projectile.Center + puff * 3f, Main.rand.NextBool(3) ? DustID.Torch : DustID.Smoke, puff, 80, default, 1.7f).noGravity = true;
                }
            }
            Lighting.AddLight(Projectile.Center, 0.9f, 0.5f, 0.2f);
            if (Burst > 0f)
            {
                Projectile.velocity = Vector2.Zero;
                if (++Burst > BlastTicks)
                    Projectile.Kill();
                return;
            }
            Projectile.frameCounter++;
            Projectile.frame = Projectile.frameCounter / 4 % 4;
            if (Main.rand.NextBool(2) && !Main.dedServ)
                Dust.NewDustPerfect(Projectile.Center, DustID.Torch, -Projectile.velocity * 0.08f, 40, default, 1.4f).noGravity = true;

            // долетело до отметки: следующий шаг её уже перескочит
            if (Vector2.Dot(Mark - Projectile.Center, Projectile.velocity) <= Projectile.velocity.LengthSquared() * 0.5f)
            {
                Explode(Mark);
                return;
            }
            VoidWanderer boss = VoidWanderer.Of(Projectile.ai[0]);
            if (boss != null && Age > SafeTicks && Projectile.Hitbox.Intersects(boss.NPC.Hitbox))
            {
                if (Main.netMode != NetmodeID.MultiplayerClient)
                    boss.HitByBall(Math.Sign(Projectile.velocity.X));
                Explode(Projectile.Center);
            }
        }

        private void Explode(Vector2 at)
        {
            Burst = 1f;
            Projectile.Center = at;
            Projectile.velocity = Vector2.Zero;
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(SoundID.Item14 with { Pitch = 0.35f, Volume = 0.7f, MaxInstances = 6 }, at);
            for (int i = 0; i < 22; i++)
                Dust.NewDustPerfect(at, i % 3 == 0 ? DustID.Smoke : DustID.Torch, Main.rand.NextVector2Circular(7f, 7f), 60, default, 1.8f).noGravity = true;
            for (int i = 0; i < 8; i++)
                VoidWanderer.Spark(at, Main.rand.NextVector2Circular(6f, 6f), 1.2f);
        }

        public override bool CanHitPlayer(Player target) => Burst <= HurtTicks;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
            => Burst <= 0f ? null : Vector2.Distance(Vector2.Clamp(Projectile.Center, targetHitbox.TopLeft(), targetHitbox.BottomRight()), Projectile.Center) < Blast;

        public override void OnHitPlayer(Player target, Player.HurtInfo info)
        {
            if (Burst <= 0f)
                Explode(Projectile.Center);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            SpriteBatch sb = Main.spriteBatch;
            Color fire = new(255, 128, 40), hot = new(255, 226, 150);
            SoAVfx.BeginPixelDeferred(sb);
            if (Burst > 0f)
            {
                float t = Burst / BlastTicks, left = 1f - t;
                float radius = Blast * (0.6f + 0.4f * MathF.Sqrt(t));
                for (float r = radius; r > radius * (0.15f + 0.8f * t); r -= 5f)
                    VoidWanderer.DrawArc(sb, Projectile.Center, r, 0f, MathHelper.TwoPi, Color.Lerp(hot, fire, r / radius) * (left * 0.75f), 2);
                VoidWanderer.DrawArc(sb, Projectile.Center, radius, 0f, MathHelper.TwoPi, Color.White * left, 2);
                SoAVfx.EndPixelBatch(sb);
                return false;
            }

            VoidWanderer.DrawMark(sb, Mark, 1f);
            for (int i = Tail - 1; i > 0; i--)
            {
                if (Projectile.oldPos[i] == Vector2.Zero)
                    continue;
                float left = 1f - i / (float)Tail;
                Vector2 a = Projectile.oldPos[i] + Projectile.Size / 2f, b = Projectile.oldPos[i - 1] + Projectile.Size / 2f;
                int size = 4 + (int)(left * 9f) * 2;
                for (int k = 0; k < 3; k++)
                    VoidWanderer.Pixels(sb, VoidWanderer.Snap(Vector2.Lerp(a, b, k / 3f)) - new Vector2(size / 2 / 2 * 2), size, size, Color.Lerp(fire, hot, left * left) * (left * 0.45f));
            }
            Texture2D sheet = TextureAssets.Projectile[Type].Value;
            Rectangle frame = sheet.Frame(1, 4, 0, Projectile.frame);
            Vector2 corner = VoidWanderer.Snap(Projectile.Center) - Main.screenPosition;
            Texture2D shape = SilhouetteCache.Get(sheet);
            for (int i = 0; i < 4; i++)
                sb.Draw(shape, corner.Floor() + (i * MathHelper.PiOver2).ToRotationVector2() * 4f, frame, fire * 0.7f, 0f, frame.Size() / 2f, 1f, SpriteEffects.None, 0f);
            sb.Draw(sheet, corner.Floor(), frame, Color.White, 0f, frame.Size() / 2f, 1f, SpriteEffects.None, 0f);
            SoAVfx.EndPixelBatch(sb);
            return false;
        }
    }
}
