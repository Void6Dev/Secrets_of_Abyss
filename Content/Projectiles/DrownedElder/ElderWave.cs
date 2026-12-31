using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Bosses.KingCrab;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Content.Projectiles.DrownedElderFight
{
    // Волна от удара сваи: бежит по тому, что под ней, — по земле, мосткам или по воде.
    // Перепрыгивается. Уступ выше ClimbTiles или обрыв глубже DropTiles — гаснет.
    // Спрайт — Docs/art_sources/ElderWave.aseprite, смотрит вправо
    public class ElderWave : ModProjectile
    {
        public const float Speed = 6.5f;
        private const int Life = 64;
        private const int FadeTicks = 16;

        // Кадры спрайта подряд: волна вырастает, катится по кругу, обрушивается
        private const int RiseFrames = 4;
        private const int RollFrames = 8;
        private const int FallFrames = 5;
        private const int RiseFrameTicks = 2;
        private const int RollFrameTicks = 4;
        private const int LipLandsAt = 9;          // timeLeft, когда упавший гребень бьёт о землю
        private const int RushSoundAt = 5;         // шум волны — чуть позже удара, что её поднял
        private const int ClimbTiles = 3;
        private const int DropTiles = 7;
        private const float FollowRate = 0.45f;
        private const int WakeTicks = 13;          // столько тиков за волной тянется вода
        private const float WakeHeight = 24f;

        // Тона спрайта волны
        private static readonly Color Foam = new(247, 181, 154);
        private static readonly Color Light = new(221, 90, 78);
        private static readonly Color Body = new(176, 44, 54);
        private static readonly Color Dark = new(110, 22, 42);

        private bool _broken;

        public override string Texture => "SoADev/Content/Projectiles/DrownedElder/ElderWave";

        public override void SetStaticDefaults()
        {
            Main.projFrames[Type] = RiseFrames + RollFrames + FallFrames;
            ProjectileID.Sets.TrailCacheLength[Type] = WakeTicks;
            ProjectileID.Sets.TrailingMode[Type] = 0;
        }

        public override void SetDefaults()
        {
            Projectile.width = 34;
            Projectile.height = 34;
            Projectile.hostile = true;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = Life;
        }

        private float Strength => MathHelper.Clamp(Projectile.timeLeft / (float)FadeTicks, 0f, 1f)
            * MathHelper.Clamp((Life - Projectile.timeLeft) / 5f, 0.3f, 1f);

        public override bool CanHitPlayer(Player target) => Strength > 0.5f;

        public override void AI()
        {
            Projectile.direction = Projectile.spriteDirection = Math.Sign(Projectile.velocity.X);

            bool grounded = TryFindSurface(out float surface);
            if (grounded)
                Projectile.position.Y = MathHelper.Lerp(Projectile.position.Y, surface - Projectile.height, FollowRate);
            else if (Projectile.timeLeft > FadeTicks)
                Projectile.timeLeft = FadeTicks;
            Projectile.frame = CurrentFrame();

            if (Main.netMode == NetmodeID.Server)
                return;
            if (Projectile.timeLeft == Life - RushSoundAt)
                SoundEngine.PlaySound(CrabSounds.KingWaveRush with { Volume = 0.4f, Pitch = 0.1f }, Projectile.Center);
            if (!_broken && Projectile.timeLeft <= FadeTicks)
            {
                _broken = true;
                Break();
            }
            if (grounded && Projectile.timeLeft == LipLandsAt)
                LipSplash();
            Lighting.AddLight(Projectile.Center, 0.3f * Strength, 0.05f, 0.05f);
            if (_broken)
                return;

            // Ветер срывает пену с гребня назад, под гребнем вода брызжет вперёд
            Vector2 crest = new(Projectile.Center.X + Projectile.direction * 10f, Projectile.position.Y + 4f);
            SoAParticles.SpawnBloodDrop(crest + Main.rand.NextVector2Circular(6f, 3f),
                new Vector2(Projectile.velocity.X * Main.rand.NextFloat(0f, 0.35f), -Main.rand.NextFloat(0.8f, 2.8f)),
                Main.rand.NextBool(3) ? Foam : Main.rand.NextBool() ? Light : Body, Main.rand.NextBool(4) ? 4f : 2f, 24);
            if (Main.rand.NextBool(3))
                SoAParticles.SpawnBloodDrop(new Vector2(Projectile.Center.X + Projectile.direction * 18f, Projectile.Bottom.Y - 4f),
                    new Vector2(Projectile.velocity.X * Main.rand.NextFloat(0.9f, 1.3f), -Main.rand.NextFloat(0.6f, 1.8f)), Foam, 2f, 16);
            if (Main.rand.NextBool(3))
                Dust.NewDust(new Vector2(Projectile.position.X, Projectile.Bottom.Y - 6f), Projectile.width, 4, DustID.Water_BloodMoon,
                    -Projectile.velocity.X * 0.2f, -1f);
        }

        // Старосту добили — волна опадает брызгами, а не пропадает. Догоревшая сама уже рассыпалась
        public override void OnKill(int timeLeft)
        {
            if (Main.dedServ || _broken)
                return;
            SoundEngine.PlaySound(SoundID.SplashWeak with { Volume = 0.6f, Pitch = -0.3f, MaxInstances = 2 }, Projectile.Center);
            Break();
        }

        private int CurrentFrame()
        {
            if (Projectile.timeLeft <= FadeTicks)
                return RiseFrames + RollFrames + Math.Min((FadeTicks - Projectile.timeLeft) * FallFrames / FadeTicks, FallFrames - 1);
            int age = Life - Projectile.timeLeft;
            int rise = RiseFrames * RiseFrameTicks;
            return age < rise ? age / RiseFrameTicks : RiseFrames + (age - rise) / RollFrameTicks % RollFrames;
        }

        // Гребень упал: вода выбивается из-под него вперёд и вверх
        private void LipSplash()
        {
            Vector2 at = new(Projectile.Center.X + Projectile.direction * 32f, Projectile.Bottom.Y - 4f);
            SoundEngine.PlaySound(SoundID.SplashWeak with { Volume = 0.7f, Pitch = -0.2f, PitchVariance = 0.1f, MaxInstances = 2 }, at);
            for (int i = 0; i < 16; i++)
                SoAParticles.SpawnBloodDrop(at + new Vector2(Main.rand.NextFloat(-10f, 6f), 0f),
                    new Vector2(Projectile.direction * Main.rand.NextFloat(-1f, 5f), -Main.rand.NextFloat(1f, 4.5f)),
                    Main.rand.NextBool(3) ? Foam : Main.rand.NextBool() ? Light : Body, Main.rand.NextBool(3) ? 4f : 2f, 28);
        }

        // Волна начинает рушиться: с гребня срывает воду. Само падение нарисовано в кадрах
        private void Break()
        {
            for (int i = 0; i < 12; i++)
                SoAParticles.SpawnBloodDrop(Projectile.Center + Main.rand.NextVector2Circular(16f, 12f),
                    new Vector2(Projectile.velocity.X * Main.rand.NextFloat(0.2f, 0.8f), -Main.rand.NextFloat(0.5f, 3.5f)),
                    Main.rand.NextBool(3) ? Foam : Body, Main.rand.NextBool(3) ? 4f : 2f, 34);
        }

        // Верх земли, платформы или воды под передним краем волны
        private bool TryFindSurface(out float surface)
        {
            int x = (int)((Projectile.Center.X + Projectile.velocity.X) / 16f);
            int feet = (int)((Projectile.Bottom.Y - 2f) / 16f);
            surface = 0f;
            for (int y = feet - ClimbTiles; y <= feet + DropTiles; y++)
            {
                if (!WorldGen.InWorld(x, y, 2) || WaterShore.BlocksFall(x, y - 1))
                    continue;
                if (WaterShore.IsWater(x, y) && Main.tile[x, y - 1].LiquidAmount == 0)
                {
                    surface = WaterShore.SurfacePoint(x, y).Y + 4f;
                    return true;
                }
                if (WaterShore.Standable(x, y) && Main.tile[x, y - 1].LiquidAmount == 0)
                {
                    surface = y * 16f;
                    return true;
                }
            }
            return false;
        }

        // Вода позади гребня: столбики в 2 px на пройденном пути, поэтому шлейф идёт по уступам вслед за волной.
        // Высота и тон привязаны к месту в мире — пена остаётся лежать и оседает, а не едет за волной
        private void DrawWake(Color tint)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Rectangle source = new(0, 0, 1, 1);
            Vector2 half = new(Projectile.width * 0.5f, Projectile.height);
            void Bar(float x, float top, float height, Color color)
            {
                if (height > 0f)
                    Main.EntitySpriteDraw(pixel, new Vector2(x, top) - Main.screenPosition, source, color.MultiplyRGB(tint), 0f,
                        Vector2.Zero, new Vector2(2f, height), SpriteEffects.None, 0);
            }

            Vector2 from = Projectile.position + half;
            for (int i = 0; i < Projectile.oldPos.Length && Projectile.oldPos[i] != Vector2.Zero; i++)
            {
                Vector2 to = Projectile.oldPos[i] + half;
                int steps = (int)Math.Ceiling(Math.Abs(to.X - from.X) / 2f);
                for (int s = 0; s < steps; s++)
                {
                    float along = (i + s / (float)steps) / WakeTicks;
                    Vector2 at = Vector2.Lerp(from, to, s / (float)steps);
                    int column = (int)Math.Floor(at.X / 2f);
                    float grain = Hash(column);
                    float swell = 0.5f + 0.5f * (float)Math.Sin(column * 0.45f + Hash(column / 7) * 3f);
                    // К хвосту вода редеет до отдельных лужиц
                    if (grain < (along - 0.5f) * 1.6f)
                        continue;
                    float height = 2f * MathF.Round(WakeHeight * 0.5f * (float)Math.Pow(1f - along, 1.3f)
                        * (0.55f + 0.3f * swell + 0.25f * grain) * Strength);
                    if (height < 2f)
                        continue;

                    float x = column * 2f;
                    float bottom = MathF.Floor(at.Y / 2f) * 2f + 2f;
                    float cap = height > 10f ? 2f : 0f;
                    Bar(x, bottom - height, 2f, Foam);
                    Bar(x, bottom - height + 2f, cap, Light);
                    Bar(x, bottom - height + 2f + cap, height - 2f - cap, grain < 0.35f ? Dark : grain > 0.8f ? Light : Body);
                }
                from = to;
            }
        }

        private static float Hash(int n)
        {
            float f = (float)Math.Sin(n * 12.9898f) * 43758.547f;
            return f - (float)Math.Floor(f);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            DrawWake(new Color(SoAImpactFx.BloodWaterLight(Projectile.Center)));
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            int frameH = tex.Height / Main.projFrames[Type];
            Rectangle frame = new(0, frameH * Projectile.frame, tex.Width, frameH);
            SpriteEffects fx = Projectile.direction > 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
            // Подъём и обрушение нарисованы в кадрах; прозрачность — только у последних луж
            Color color = Color.Lerp(lightColor, Color.White, 0.45f) * Math.Min(1f, Projectile.timeLeft / 5f);
            Main.EntitySpriteDraw(tex, (Projectile.Bottom + new Vector2(0f, 2f) - Main.screenPosition).Floor(), frame, color, 0f,
                new Vector2(tex.Width / 2f, frameH), 1f, fx, 0);
            return false;
        }
    }
}
