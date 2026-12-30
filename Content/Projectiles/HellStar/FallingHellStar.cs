using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.Projectiles.HellStar
{
    // Звезда ада, пока падает: ведёт себя и выглядит как ванильная упавшая звезда, только огненная.
    // Где и когда — HellStarfall. Коснулась земли или лавы — разбивается, на месте остаётся предмет
    public class FallingHellStar : ModProjectile
    {
        private const int ItemFrames = 8, HotFrame = 4;
        private static readonly Vector2 StarOffset = new(0f, 3f);   // середина звезды от середины кадра предмета
        private static readonly Color TrailColor = new(255, 70, 10, 0), CoreColor = new(255, 190, 80, 0);
        private static readonly Color HaloColor = new(255, 110, 20);

        private static readonly SoundStyle Launch = SoundID.Item88 with { Volume = 0.5f, Pitch = -0.3f, MaxInstances = 2 };
        private static readonly SoundStyle Twinkle = SoundID.Item9 with { Pitch = -0.4f, MaxInstances = 3 };
        private static readonly SoundStyle Impact = SoundID.Item89 with { Volume = 0.75f, Pitch = -0.15f, MaxInstances = 2 };
        private static readonly SoundStyle Shatter = SoundID.Item10 with { Pitch = -0.3f, MaxInstances = 2 };

        public override string Texture => "SoADev/Content/Items/Materials/Ores/HellStar";

        public override void SetStaticDefaults() => ProjectileID.Sets.DrawScreenCheckFluff[Type] = 400;

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 16;
            Projectile.penetrate = -1;
            Projectile.ignoreWater = true;
            Projectile.extraUpdates = 1;
            Projectile.timeLeft = 600;
        }

        public override bool? CanDamage() => false;

        public override void AI()
        {
            if (Projectile.localAI[0]++ == 0f)
                SoundEngine.PlaySound(Launch, Projectile.Center);
            if (Projectile.soundDelay == 0)
            {
                Projectile.soundDelay = 40 + Main.rand.Next(60);
                SoundEngine.PlaySound(Twinkle, Projectile.Center);
            }
            Projectile.rotation += Projectile.velocity.Length() * 0.012f * (Projectile.velocity.X < 0f ? -1f : 1f);

            if (Collision.LavaCollision(Projectile.position, Projectile.width, Projectile.height))
            {
                Projectile.Kill();
                return;
            }
            if (Main.dedServ)
                return;
            Lighting.AddLight(Projectile.Center, 1.3f, 0.5f, 0.1f);
            Vector2 back = -Projectile.velocity * 0.12f;
            if (Main.rand.NextBool(2))
                SoAParticles.SpawnEmber(Projectile.Center + Main.rand.NextVector2Circular(8f, 8f), back + Main.rand.NextVector2Circular(0.8f, 0.8f),
                    Main.rand.NextBool() ? HaloColor : CoreColor with { A = 255 }, Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(24, 46));
            if (Main.rand.NextBool(3))
            {
                Dust dust = Dust.NewDustDirect(Projectile.position, Projectile.width, Projectile.height, DustID.Torch, back.X, back.Y, 60, default, 1.6f);
                dust.noGravity = true;
            }
        }

        public override void OnKill(int timeLeft)
        {
            if (Projectile.owner == Main.myPlayer)
                Item.NewItem(Projectile.GetSource_DropAsItem(), Projectile.Hitbox, ModContent.ItemType<Items.Materials.Ores.HellStar>());
            if (Main.dedServ)
                return;

            Vector2 at = Projectile.Center;
            SoundEngine.PlaySound(Impact, at);
            SoundEngine.PlaySound(Shatter, at);
            ScreenShake.Punch(at, Vector2.UnitY, 4f, 8f, 14, 900f, "SoAHellStar");
            SoAParticles.AddLight(at, HaloColor, 2.2f, 20);
            SoAParticles.SpawnGlint(at, CoreColor with { A = 255 }, 34f, 12);
            Crack(at);
            for (int i = 0; i < 16; i++)
                SoAParticles.SpawnMolten(at, new Vector2(Main.rand.NextFloat(-4.5f, 4.5f), -Main.rand.NextFloat(1.5f, 7f)), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(50, 90));
            for (int side = -1; side <= 1; side += 2)
                SoAParticles.SpawnPuff(at + new Vector2(side * 14f, 0f), new Vector2(side * 1.8f, -0.3f), new Color(92, 62, 66), 2, 0.8f, 32);
            for (int i = 0; i < 18; i++)
            {
                Dust dust = Dust.NewDustPerfect(at, DustID.Torch, Main.rand.NextVector2Circular(6f, 6f), 40, default, Main.rand.NextFloat(1.4f, 2.4f));
                dust.noGravity = true;
            }
        }

        // Раскалённые трещины по блокам под ударом, сами блоки целы
        private static void Crack(Vector2 at)
        {
            int centerX = (int)(at.X / 16f), row = (int)(at.Y / 16f);
            for (int x = centerX - 1; x <= centerX + 1; x++)
                for (int y = row; y <= row + 2; y++)
                {
                    if (!WorldGen.InWorld(x, y) || !WorldGen.SolidTile(x, y))
                        continue;
                    SoAParticles.SpawnTileCrack(x, y, x == centerX ? 3 : 1, 220, heat: 90);
                    break;
                }
        }

        // Как Main.DrawProj рисует упавшую звезду: три шлейфа кружат вокруг неё, два коротких бегут по середине
        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D streak = TextureAssets.Extra[ExtrasID.FallingStar].Value;
            Vector2 streakOrigin = new(streak.Width / 2f, 10f);
            float time = (float)Main.timeForVisualEffects / 60f;
            float along = Projectile.velocity.ToRotation() + MathHelper.PiOver2;
            Vector2 step = Projectile.velocity * (1 + Projectile.extraUpdates);
            Vector2 head = Projectile.Center + step - Main.screenPosition, tail = Projectile.Center - step * 0.5f - Main.screenPosition;

            ReadOnlySpan<float> sizes = [1.5f, 1.1f, 1.3f];
            for (int i = 0; i < sizes.Length; i++)
                Main.EntitySpriteDraw(streak, head + new Vector2(0f, -10f).RotatedBy(MathHelper.TwoPi * (time + i / 3f)), null, TrailColor * 0.38f,
                    along, streakOrigin, sizes[i], SpriteEffects.None);
            for (float phase = 0f; phase < 1f; phase += 0.5f)
            {
                float run = (time % 0.5f / 0.5f + phase) % 1f;
                float bright = 1f - MathF.Abs(run * 2f - 1f);
                Main.EntitySpriteDraw(streak, tail, null, CoreColor * (0.6f * bright), along, streakOrigin, 0.3f + run * 0.5f, SpriteEffects.None);
            }

            Texture2D soft = SoAVfx.SoftGlow;
            Main.EntitySpriteDraw(soft, Projectile.Center - Main.screenPosition, null, SoAVfx.Additive(HaloColor) * 0.55f, 0f, soft.Size() / 2f, 72f / soft.Width, SpriteEffects.None);
            Texture2D star = TextureAssets.Projectile[Type].Value;
            Rectangle frame = star.Frame(1, ItemFrames, 0, HotFrame);
            Main.EntitySpriteDraw(star, Projectile.Center - Main.screenPosition, frame, Color.White, Projectile.rotation, frame.Size() / 2f + StarOffset, 1f, SpriteEffects.None);
            return false;
        }
    }
}
