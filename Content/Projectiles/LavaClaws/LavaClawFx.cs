using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using SoA.Common.Graphics;

namespace SoA.Content.Projectiles
{
    // Отрисовка огня Когтей (LavaClaw.fx) и общая геометрия когтя на руке.
    // Все Draw* звать внутри SoAVfx.BeginPixelImmediate / EndPixelBatch
    public static class LavaClawFx
    {
        public static readonly Color HotWhite = new(255, 248, 214);
        public static readonly Color Gold = new(249, 163, 27);
        public static readonly Color LavaOrange = new(250, 106, 10);
        public static readonly Color DeepRed = new(180, 32, 42);

        // Запястье на спрайте — середина тёмного манжета; лапа смотрит вправо-вверх, ~52° над горизонталью
        private static readonly Vector2 WristOrigin = new(10f, 38f);
        private const float SpriteForward = -0.9f;

        // ClawsOfLavaShadow_Held: кончики вправо, запястье на чётных пикселях — на сетке арт-пикселей 2×2
        private static readonly Vector2 HeldWristOrigin = new(2f, 10f);
        private const float HeldRotationStep = MathHelper.Pi / 8f;

        public static void DrawSlash(Vector2 pivot, float aim, float side, float arc, float head, float cool,
            float reach, float spacing, float halfWidth, bool heavy, float seed)
        {
            float extent = reach * 1.12f + spacing * 1.15f + (heavy ? 62f : 16f);
            MiscShaderData shader = GameShaders.Misc["SoA:LavaSlash"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(side, arc, head, cool));
            shader.Shader.Parameters["uB"]?.SetValue(new Vector4(reach, spacing, halfWidth, heavy ? 1f : 0f));
            DrawPass(shader, pivot, new Vector2(extent), aim, seed);
        }

        public static void DrawBurst(Vector2 center, float radius, float progress, float rakeAngle, float intensity, float seed)
        {
            float extent = radius * 1.75f;
            MiscShaderData shader = GameShaders.Misc["SoA:LavaBurst"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(progress, radius, intensity, 0f));
            DrawPass(shader, center, new Vector2(extent), rakeAngle, seed);
        }

        public static void DrawImpact(Vector2 center, float angle, float progress, float size)
        {
            MiscShaderData shader = GameShaders.Misc["SoA:LavaImpact"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(progress, size, 0f, 0f));
            DrawPass(shader, center, new Vector2(size * 1.15f), angle, 0f);
        }

        public static void DrawScar(Vector2 center, float angle, float heat, float length, float spacing, float width, float seed)
        {
            float extent = length * 1.2f + spacing * 2f + 8f;
            MiscShaderData shader = GameShaders.Misc["SoA:LavaScar"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(heat, length, spacing, width));
            DrawPass(shader, center, new Vector2(extent), angle, seed);
        }

        // Квад охватывает весь путь рывка: от него шейдер меряет расстояния в своих осях
        public static void DrawDash(Vector2 start, float angle, float length, float head, float cool, float seed)
        {
            const float Margin = 48f;
            Vector2 end = start + angle.ToRotationVector2() * length;
            Vector2 min = Vector2.Min(start, end) - new Vector2(Margin);
            Vector2 max = Vector2.Max(start, end) + new Vector2(Margin);
            MiscShaderData shader = GameShaders.Misc["SoA:LavaDash"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(length, head, cool, 0f));
            DrawRegion(shader, min, max - min, start, angle, seed);
        }

        private static void DrawPass(MiscShaderData shader, Vector2 pivot, Vector2 extent, float angle, float seed)
            => DrawRegion(shader, pivot - extent, extent * 2f, pivot, angle, seed);

        // Угол квада — на сетке арт-пикселей мира: пиксели эффекта не плавают относительно тайлов
        private static void DrawRegion(MiscShaderData shader, Vector2 topLeft, Vector2 size, Vector2 pivot, float angle, float seed)
        {
            topLeft = new Vector2(MathF.Floor(topLeft.X / 2f) * 2f, MathF.Floor(topLeft.Y / 2f) * 2f);

            shader.Shader.Parameters["uSizePx"]?.SetValue(size);
            shader.Shader.Parameters["uPivot"]?.SetValue(pivot - topLeft);
            shader.Shader.Parameters["uRot"]?.SetValue(new Vector2(MathF.Cos(-angle), MathF.Sin(-angle)));
            shader.Shader.Parameters["uSeed"]?.SetValue(seed);
            shader.UseOpacity(1f);
            shader.Apply();
            SoAVfx.BindNoise();

            Texture2D tex = SoAVfx.Quad;
            Main.EntitySpriteDraw(tex, topLeft - Main.screenPosition, null, Color.White, 0f, Vector2.Zero,
                size / tex.Size(), SpriteEffects.None, 0);
        }

        // Поворот, точка привязки и отражение спрайта когтя: кончики — по направлению angle
        public static void ClawPlacement(Texture2D tex, float angle, int direction, out float rotation, out Vector2 origin,
            out SpriteEffects effects)
            => Place(tex, WristOrigin, SpriteForward, angle, direction, out rotation, out origin, out effects);

        // То же для маленького когтя в руке. Поворот ступенчатый: мелкий спрайт не рябит от дыхания
        // стойки, а в стойке встаёт ровно на 0 и совпадает с пикселями героя
        public static void HeldClawPlacement(Texture2D tex, float angle, int direction, out float rotation, out Vector2 origin,
            out SpriteEffects effects)
        {
            Place(tex, HeldWristOrigin, 0f, angle, direction, out rotation, out origin, out effects);
            rotation = MathF.Round(rotation / HeldRotationStep) * HeldRotationStep;
        }

        private static void Place(Texture2D tex, Vector2 wrist, float spriteForward, float angle, int direction,
            out float rotation, out Vector2 origin, out SpriteEffects effects)
        {
            bool flipped = direction == -1;
            float forward = flipped ? MathHelper.Pi - spriteForward : spriteForward;
            rotation = angle - forward;
            origin = flipped ? new Vector2(tex.Width - wrist.X, wrist.Y) : wrist;
            effects = flipped ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
        }

        // Смир: спрайт диагональный, поэтому разный масштаб по осям текстуры работает как сдвиг
        // вдоль его поперечника. Знак выбираем так, чтобы кончики отставали от движения.
        // amount 0 — без искажения, ~0.25 — сильный хлёст
        public static Vector2 SmearScale(float scale, float rotation, int direction, Vector2 motion, float amount)
        {
            Vector2 shearAxis = new Vector2(direction == -1 ? -1f : 1f, 1f).RotatedBy(rotation);
            float skew = amount * (Vector2.Dot(shearAxis, motion) > 0f ? -1f : 1f);
            return new Vector2(scale * (1f + skew), scale * (1f - skew));
        }
    }

    // Живая лава на спрайтах когтей: кадры палитровой анимации считаются из спрайта при первом
    // показе. Светлые волны бегут от запястья к кончикам, форма и контур остаются как нарисованы.
    // Обычные текстуры, а не шейдер — чтобы тот же кадр рисовался и в слое игрока
    public class LavaClawSprites : ModSystem
    {
        private const int FrameCount = 12;
        private const int TicksPerFrame = 2;

        // От горячего к холодному. Индексы 2–6 — цвета спрайта, 0 и 1 — накал сверх него
        private static readonly Color[] Ramp =
        {
            new(255, 248, 214), new(255, 217, 102), new(249, 163, 27), new(250, 106, 10),
            new(232, 28, 13), new(180, 32, 42), new(115, 23, 45),
        };
        private const int CoolestLit = 6;

        // Большой коготь удара: арт-пиксели 2×2, кончики смотрят вправо-вверх
        private static readonly Sheet Strike = new("SoA/Content/Items/Weapons/ClawsOfLavaShadow",
            cell: 2, wrist: new Vector2(5f, 19f), flow: new Vector2(1f, -1f), waveDensity: 0.36f);

        // Маленький коготь в руке: арт-пиксели 2×2, как у героя, кончики смотрят вправо
        private static readonly Sheet Held = new("SoA/Content/Items/Weapons/ClawsOfLavaShadow_Held",
            cell: 2, wrist: new Vector2(1f, 5f), flow: Vector2.UnitX, waveDensity: 0.8f);

        public static Texture2D Base => Strike.Base;
        public static Texture2D HotMask => Strike.HotMask;
        public static Texture2D Current => Strike.Current;
        public static Texture2D HeldCurrent => Held.Current;
        public static Texture2D HeldHotMask => Held.HotMask;

        public override void Unload()
        {
            Strike.Unload();
            Held.Unload();
        }

        // Ближайший цвет лавовой линейки; -1 — пиксель не лава (тёмный металл)
        private static int Nearest(Color pixel)
        {
            if (pixel.R < 90)
                return -1;
            int best = 0;
            int bestDistance = int.MaxValue;
            for (int i = 0; i < Ramp.Length; i++)
            {
                int dr = Ramp[i].R - pixel.R, dg = Ramp[i].G - pixel.G, db = Ramp[i].B - pixel.B;
                int distance = dr * dr + dg * dg + db * db;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }
            return best;
        }

        // Спрайт и его кадры. wrist — в арт-пикселях, flow — куда бегут волны, waveDensity —
        // сколько радиан фазы на арт-пиксель
        private sealed class Sheet(string path, int cell, Vector2 wrist, Vector2 flow, float waveDensity)
        {
            private Asset<Texture2D> _asset;
            private Texture2D[] _frames;

            public Texture2D Base => (_asset ??= ModContent.Request<Texture2D>(path, AssetRequestMode.ImmediateLoad)).Value;

            // Только раскалённые пиксели: их вспышка не трогает тёмное запястье
            public Texture2D HotMask => SilhouetteCache.Get(Base, "LavaClawHot", static c => c.R > 190);

            public Texture2D Current
            {
                get
                {
                    if (_frames == null || _frames[0].IsDisposed)
                        BuildFrames();
                    return _frames[(int)(Main.GameUpdateCount / TicksPerFrame % FrameCount)];
                }
            }

            private void BuildFrames()
            {
                Texture2D source = Base;
                var original = new Color[source.Width * source.Height];
                source.GetData(original);

                _frames = new Texture2D[FrameCount];
                var pixels = new Color[original.Length];
                for (int f = 0; f < FrameCount; f++)
                {
                    float time = MathHelper.TwoPi * f / FrameCount;
                    for (int y = 0; y < source.Height; y++)
                    {
                        for (int x = 0; x < source.Width; x++)
                        {
                            int i = y * source.Width + x;
                            pixels[i] = Shifted(original[i], x / cell, y / cell, time);
                        }
                    }
                    _frames[f] = new Texture2D(source.GraphicsDevice, source.Width, source.Height);
                    _frames[f].SetData(pixels);
                }
            }

            // x, y — арт-пиксель: блок 2×2 меняет цвет целиком
            private Color Shifted(Color pixel, int x, int y, float time)
            {
                if (pixel.A == 0)
                    return pixel;
                int index = Nearest(pixel);
                if (index < 0)
                    return pixel;   // тёмное запястье лавой не течёт

                float distance = Vector2.Dot(new Vector2(x, y) - wrist, flow);
                float jitter = ((x * 7 + y * 13) % 5) * 0.18f;
                float wave = (float)Math.Sin(distance * waveDensity - time + jitter);

                // Контур вспыхивает только на гребне волны, тело течёт сильнее
                int shift = wave > 0.75f ? -2 : wave > 0.25f ? -1 : wave < -0.8f ? 1 : 0;
                if (index >= CoolestLit)
                    shift = wave > 0.75f ? -1 : 0;
                return shift == 0 ? pixel : Ramp[Math.Clamp(index + shift, 0, CoolestLit)];
            }

            public void Unload()
            {
                Texture2D[] frames = _frames;
                _frames = null;
                _asset = null;
                if (frames == null)
                    return;
                Main.QueueMainThreadAction(() =>
                {
                    foreach (Texture2D frame in frames)
                        frame?.Dispose();
                });
            }
        }
    }
}
