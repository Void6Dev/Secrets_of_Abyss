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

namespace SoADev.Content.Projectiles
{
    // Разряд из жала ската: рваный сгусток летит по прямой, за ним тянется ломаный хвост молнии — у головы белый,
    // дальше золотой, к концу бордовый. Игрока пробивает насквозь, о блоки рассыпается искрами.
    // Урон наносит только голова — хвост остаётся позади и не цепляет
    public class StingrayBolt : ModProjectile
    {
        // Лист 44x22 на кадр, пиксели 2x2, летит вправо (sparks.py в ~/.cache/soa-art/stingray)
        public override string Texture => "SoADev/Content/Projectiles/Stingray/StingrayBolt";

        // Ток золотой, под цвет жала: на синей воде голубой терялся, и с угрём его не спутать
        public static readonly Color CoreColor = new(255, 255, 255);
        public static readonly Color EdgeColor = new(255, 221, 110);
        public static readonly Color SparkColor = new(197, 239, 254);
        public static readonly Color GlowColor = new(255, 196, 90);
        private static readonly Color HaloColor = new(150, 92, 40, 90);
        private static readonly Color CoolCore = new(255, 251, 187);
        private static readonly Color CoolEdge = new(219, 178, 122);
        private static readonly Color DeadEdge = new(90, 32, 30);

        private const int HitboxSize = 14;
        private const int LifeTicks = 80;
        private const int FadeTicks = 12;
        private const float TailLength = 108f;
        private const int FlickTicks = 2;
        private const int FrameCount = 3;
        private const int FrameTicks = 3;
        private const int ElectrifiedTicks = 60;

        private ref float Age => ref Projectile.localAI[0];

        public override void SetStaticDefaults() => Main.projFrames[Type] = FrameCount;

        public override void SetDefaults()
        {
            Projectile.width = HitboxSize;
            Projectile.height = HitboxSize;
            Projectile.hostile = true;
            Projectile.friendly = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = LifeTicks;
        }

        public override void AI()
        {
            Age++;
            Projectile.rotation = Projectile.velocity.ToRotation();
            Projectile.frame = (int)Age / FrameTicks % FrameCount;
            Lighting.AddLight(Projectile.Center, GlowColor.ToVector3() * 0.8f);
            if (Main.dedServ)
                return;

            if (Main.rand.NextBool(3))
            {
                SoAParticles.SpawnStreak(Projectile.Center, Projectile.velocity.RotatedByRandom(1.2f) * Main.rand.NextFloat(0.15f, 0.4f),
                    Main.rand.NextBool(3) ? SparkColor : EdgeColor, 2f, 0.04f, Main.rand.Next(8, 15), 2.5f);
            }
            if (Main.rand.NextBool(3) && Collision.WetCollision(Projectile.position, Projectile.width, Projectile.height))
            {
                SoAParticles.SpawnBubble(Projectile.Center + Main.rand.NextVector2Circular(5f, 5f), Main.rand.NextVector2Circular(0.5f, 0.5f),
                    Main.rand.NextFloat(2f, 3f), new Color(170, 215, 255), Main.rand.Next(35, 60));
            }
        }

        public override void OnHitPlayer(Player target, Player.HurtInfo info)
        {
            target.AddBuff(BuffID.Electrified, ElectrifiedTicks);
            SoAImpactFx.Burst(target.Center, 52f, CoreColor, EdgeColor, 8);
            Scatter(target.Center, Projectile.velocity.SafeNormalize(Vector2.UnitX), 1.5f, 10);
        }

        // Долетел до конца — просто погас, о стену — рассыпался
        public override void OnKill(int timeLeft)
        {
            if (Main.dedServ || timeLeft <= 0)
                return;
            SoundEngine.PlaySound(SoundID.Item94 with { Volume = 0.35f, Pitch = 0.7f }, Projectile.Center);
            SoAImpactFx.Burst(Projectile.Center, 40f, CoreColor, EdgeColor, 9);
            SoAParticles.AddLight(Projectile.Center, GlowColor, 0.9f, 10);
            Scatter(Projectile.Center, -Projectile.oldVelocity.SafeNormalize(Vector2.UnitY), 1.3f, 11);
        }

        private static void Scatter(Vector2 at, Vector2 way, float spread, int count)
        {
            for (int i = 0; i < count; i++)
            {
                SoAParticles.SpawnStreak(at, way.RotatedByRandom(spread) * Main.rand.NextFloat(2f, 6f),
                    i % 3 == 0 ? SparkColor : i % 3 == 1 ? EdgeColor : CoolEdge, 2f, 0.1f, Main.rand.Next(12, 22), 2.5f);
            }
        }

        public override bool PreDraw(ref Color lightColor)
        {
            float fade = Math.Min(1f, Projectile.timeLeft / (float)FadeTicks);
            Vector2 forward = Projectile.velocity.SafeNormalize(Vector2.UnitX);
            Vector2 head = Projectile.Center;
            // Хвост вырастает из жала, а не появляется целиком
            Vector2 tail = head - forward * Math.Min(TailLength, Age * Projectile.velocity.Length());

            Texture2D halo = SoAVfx.SoftGlow;
            Main.EntitySpriteDraw(halo, head - Main.screenPosition, null, SoAVfx.Additive(GlowColor * (0.6f * fade)), 0f, halo.Size() / 2f,
                52f / halo.Width, SpriteEffects.None, 0);

            // Хвост тремя кусками от старого к свежему: остывает и ветвится чем дальше от головы, тем сильнее
            int seed = Projectile.identity * 7919 + (int)Age / FlickTicks;
            Vector2 cool = Vector2.Lerp(head, tail, 0.4f), dead = Vector2.Lerp(head, tail, 0.72f);
            SoAVfx.BeginPixelDeferred(Main.spriteBatch);
            PixelLightning.Draw(dead, tail, seed + 2, CoolEdge * fade, DeadEdge * fade, 11f, 11f, 0.3f, width: 1, branchReach: 0.6f);
            PixelLightning.Draw(cool, dead, seed + 1, CoolCore * fade, CoolEdge * fade, 12f, 10f, 0.3f, width: 1, branchReach: 0.6f);
            PixelLightning.Draw(head, cool, seed, CoreColor * fade, EdgeColor * fade, 12f, 7f, 0.15f, width: 2, halo: HaloColor * fade, branchReach: 0.6f);

            Texture2D texture = TextureAssets.Projectile[Type].Value;
            Rectangle source = texture.Frame(1, FrameCount, 0, Projectile.frame);
            // Остриё сгустка чуть впереди хитбокса
            Main.EntitySpriteDraw(texture, head - Main.screenPosition, source, Color.White * fade, Projectile.rotation,
                new Vector2(source.Width * 0.62f, source.Height / 2f), Projectile.scale, SpriteEffects.None);
            SoAVfx.EndPixelBatch(Main.spriteBatch);
            return false;
        }
    }
}
