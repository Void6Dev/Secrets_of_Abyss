using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.CloakArena;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Content.Projectiles.VoidWandererFight
{
    // Проглоченное мешком и выплюнутое обратно: в сердцевине летит сам снаряд игрока, вокруг — звезда его
    // цвета и с его повадками. ai[0] — вкус (SpatFlavor), ai[1] — каким снарядом был (0 — простая звезда),
    // ai[2] = 1 — осколок расколовшегося
    public class SpatShot : ModProjectile
    {
        private const int Tail = 12;
        private const float Gain = 1.05f, MaxSpeed = 17f, PierceSpeed = 23f;
        private const int BlastFuse = 22;
        private const float BlastRadius = 92f, BlastTrigger = 120f;
        private const int SplitAt = 26;

        private SpatFlavor Flavor => (SpatFlavor)(int)Projectile.ai[0];
        private bool Shard => Projectile.ai[2] == 1f;
        private ref float Age => ref Projectile.localAI[0];
        private ref float Fuse => ref Projectile.localAI[1];        // взрывной: тики с тех пор, как почуял игрока

        public override string Texture => "SoADev/Assets/Textures/Vfx/SoftGlow";     // рисуется пикселями

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailCacheLength[Type] = Tail;
            ProjectileID.Sets.TrailingMode[Type] = 0;
        }

        public override void SetDefaults()
        {
            Projectile.width = 18;
            Projectile.height = 18;
            Projectile.hostile = true;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.timeLeft = 200;
        }

        public override void AI()
        {
            Age++;
            float limit = Flavor == SpatFlavor.Pierce ? PierceSpeed : MaxSpeed;
            if (Fuse > 0f)
                Projectile.velocity *= 0.86f;
            else if (Projectile.velocity.Length() < limit)
                Projectile.velocity *= Gain;
            // за стенкой мешка её никто не поймает
            if (CloakArenaSystem.InRect(Projectile.Center) && !CloakArenaSystem.Inside(Projectile.Center))
            {
                for (int i = 0; i < 5 && !Main.dedServ; i++)
                    VoidWanderer.Spark(Projectile.Center, Main.rand.NextVector2Circular(2.5f, 2.5f), 0.9f);
                Projectile.Kill();
                return;
            }

            switch (Flavor)
            {
                case SpatFlavor.Ichor:
                    Projectile.velocity.Y += 0.09f;
                    break;
                case SpatFlavor.Homing when Age is > 8f and < 70f:
                    Player near = Main.player[Player.FindClosest(Projectile.position, Projectile.width, Projectile.height)];
                    float turn = MathHelper.WrapAngle((near.Center - Projectile.Center).ToRotation() - Projectile.velocity.ToRotation());
                    Projectile.velocity = Projectile.velocity.RotatedBy(MathHelper.Clamp(turn, -0.026f, 0.026f));
                    break;
                case SpatFlavor.Blast:
                    Blow();
                    break;
                case SpatFlavor.Crystal when !Shard && Age == SplitAt:
                    Split();
                    break;
            }

            Vector3 light = SpatFlavors.Tone(Flavor).ToVector3() * 0.5f;
            Lighting.AddLight(Projectile.Center, light);
            if (Main.rand.NextBool(3) && !Main.dedServ)
                Dust.NewDustPerfect(Projectile.Center, SpatFlavors.DustOf(Flavor), Projectile.velocity * 0.12f, 60, default, 1.1f).noGravity = true;
        }

        // Почуял игрока — тормозит, мигает и рвётся: от него надо отойти, а не проскочить мимо
        private void Blow()
        {
            if (Fuse == 0f)
            {
                Player near = Main.player[Player.FindClosest(Projectile.position, Projectile.width, Projectile.height)];
                if (Vector2.Distance(near.Center, Projectile.Center) < BlastTrigger || Age > 60f)
                    Fuse = 1f;
                return;
            }
            if (++Fuse < BlastFuse)
                return;
            Vector2 center = Projectile.Center;
            Projectile.Resize((int)BlastRadius * 2, (int)BlastRadius * 2);
            Projectile.Center = center;
            if (Fuse == BlastFuse && !Main.dedServ)
            {
                SoundEngine.PlaySound(SoundID.Item14 with { Pitch = 0.3f, Volume = 0.7f, MaxInstances = 4 }, center);
                for (int i = 0; i < 26; i++)
                    Dust.NewDustPerfect(center, i % 3 == 0 ? DustID.Smoke : DustID.Torch, Main.rand.NextVector2Circular(8f, 8f), 60, default, 1.8f).noGravity = true;
                for (int i = 0; i < 12; i++)
                    VoidWanderer.Spark(center, Main.rand.NextVector2Circular(7f, 7f), 1.3f);
            }
            if (Fuse > BlastFuse + 3)
                Projectile.Kill();
        }

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            if (Flavor == SpatFlavor.Blast && Fuse >= BlastFuse)
                return Vector2.Distance(Vector2.Clamp(Projectile.Center, targetHitbox.TopLeft(), targetHitbox.BottomRight()), Projectile.Center) < BlastRadius;
            if (Flavor != SpatFlavor.Pierce)
                return null;
            float at = 0f;
            return Collision.CheckAABBvLineCollision(targetHitbox.TopLeft(), targetHitbox.Size(), Projectile.Center, Projectile.Center - Projectile.velocity * 2.5f, 12f, ref at);
        }

        private void Split()
        {
            if (!Main.dedServ)
            {
                SoundEngine.PlaySound(SoundID.Item27 with { Pitch = 0.4f, Volume = 0.5f, MaxInstances = 4 }, Projectile.Center);
                for (int i = 0; i < 8; i++)
                    Dust.NewDustPerfect(Projectile.Center, DustID.PinkCrystalShard, Main.rand.NextVector2Circular(4f, 4f), 0, default, 1.2f).noGravity = true;
            }
            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                for (int i = -1; i <= 1; i += 2)
                    Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.Center, Projectile.velocity.RotatedBy(i * 0.24f), Type, Projectile.damage,
                        Projectile.knockBack, Main.myPlayer, Projectile.ai[0], Projectile.ai[1], 1f);
            }
            Projectile.ai[2] = 1f;
        }

        public override void OnHitPlayer(Player target, Player.HurtInfo info) => SpatFlavors.Sting(Flavor, target);

        public override bool PreDraw(ref Color lightColor)
        {
            SpriteBatch sb = Main.spriteBatch;
            Color tone = SpatFlavors.Tone(Flavor);
            float alpha = MathHelper.Clamp(Projectile.timeLeft / 14f, 0f, 1f);
            if (Fuse >= BlastFuse)
            {
                DrawBlast(sb, tone);
                return false;
            }
            SoAVfx.BeginPixelDeferred(sb);
            for (int i = Tail - 1; i > 0; i--)
            {
                if (Projectile.oldPos[i] == Vector2.Zero)
                    continue;
                float left = 1f - i / (float)Tail;
                Vector2 a = Projectile.oldPos[i] + Projectile.Size / 2f, b = Projectile.oldPos[i - 1] + Projectile.Size / 2f;
                int pieces = Math.Clamp((int)(Vector2.Distance(a, b) / 5f), 1, 6);
                for (int k = 0; k < pieces; k++)
                {
                    int size = left > 0.66f ? 6 : left > 0.33f ? 4 : 2;
                    VoidWanderer.Pixels(sb, VoidWanderer.Snap(Vector2.Lerp(a, b, k / (float)pieces)) - new Vector2(size / 2 - 1), size, size,
                        Color.Lerp(VoidWanderer.IrisColor(i * 0.06f), tone, 0.7f) * (left * alpha * 0.75f));
                }
            }
            Vector2 at = VoidWanderer.Snap(Projectile.Center);
            float pulse = Fuse > 0f ? (int)(Fuse / 3f) % 2 : 0f;
            // тёмная кромка под звездой: и на космосе, и на свету видно, где она
            VoidWanderer.Pixels(sb, at - new Vector2(8f, 4f), 18, 10, new Color(8, 5, 32) * (0.75f * alpha));
            VoidWanderer.Pixels(sb, at - new Vector2(4f, 8f), 10, 18, new Color(8, 5, 32) * (0.75f * alpha));
            int arm = Shard ? 3 : 5;
            VoidWanderer.Cross(sb, at, arm + (int)(pulse * 3f), tone * (0.8f * alpha));
            VoidWanderer.Pixels(sb, at - new Vector2(4f), 10, 10, tone * alpha);
            VoidWanderer.Pixels(sb, at - new Vector2(2f), 6, 6, Color.White * alpha);
            if (Fuse > 0f)
                VoidWanderer.DrawArc(sb, at, BlastRadius * (0.35f + 0.65f * Fuse / BlastFuse), 0f, MathHelper.TwoPi, tone * (0.45f + 0.45f * pulse), 0);
            SoAVfx.EndPixelBatch(sb);

            if (Projectile.ai[1] > 0f)
                DrawAmmo(sb, (int)Projectile.ai[1], tone, alpha);
            return false;
        }

        // Сам проглоченный снаряд, в светлой кайме своего вкуса
        private void DrawAmmo(SpriteBatch sb, int type, Color tone, float alpha)
        {
            if (type >= TextureAssets.Projectile.Length)
                return;
            Main.instance.LoadProjectile(type);
            Texture2D tex = TextureAssets.Projectile[type].Value;
            Rectangle frame = tex.Frame(1, Math.Max(1, Main.projFrames[type]));
            if (frame.Width > 64 || frame.Height > 80)
                return;         // это не снаряд, а лист эффекта
            Vector2 at = Projectile.Center - Main.screenPosition;
            float turn = Projectile.velocity.ToRotation() + MathHelper.PiOver2;
            Texture2D shape = SilhouetteCache.Get(tex);
            float scale = Shard ? 0.8f : 1.1f;
            for (int i = 0; i < 4; i++)
                sb.Draw(shape, at + (i * MathHelper.PiOver2).ToRotationVector2() * 2f, frame, tone * alpha, turn, frame.Size() / 2f, scale, SpriteEffects.None, 0f);
            sb.Draw(tex, at, frame, Color.White * alpha, turn, frame.Size() / 2f, scale, SpriteEffects.None, 0f);
        }

        private void DrawBlast(SpriteBatch sb, Color tone)
        {
            float t = (Fuse - BlastFuse) / 4f;
            SoAVfx.BeginPixelDeferred(sb);
            for (int i = 0; i < 3; i++)
                VoidWanderer.DrawArc(sb, Projectile.Center, BlastRadius * (0.7f + 0.3f * t) - i * 14f, 0f, MathHelper.TwoPi, (i == 0 ? Color.White : tone) * (1f - t), 4);
            SoAVfx.EndPixelBatch(sb);
        }
    }
}
