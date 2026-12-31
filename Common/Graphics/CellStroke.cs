using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;

namespace SoADev.Common.Graphics
{
    // Штрих по кривой клетками 2x2 на сетке мира: щупальца, резина, лоскуты, хвост ягоды. Кромка всегда пиксельная,
    // без сглаживания и поворота спрайтов. along — доля пути 0..1
    public static class CellStroke
    {
        public delegate int WidthFunction(float along);       // толщина в клетках, 0 — ничего
        public delegate Color ColorFunction(float along);
        public delegate void Put(Vector2 world, Vector2 size, Color color);

        public static readonly Rectangle Pixel = new(0, 0, 1, 1);

        public static void Draw(SpriteBatch sb, ReadOnlySpan<Vector2> path, WidthFunction width, ColorFunction color, Vector2 shift = default)
            => Walk(path, width, color, (world, size, tint) => sb.Draw(TextureAssets.MagicPixel.Value, world + shift - Main.screenPosition, Pixel, tint,
                0f, Vector2.Zero, size, SpriteEffects.None, 0f));

        // Те же клетки, но рисует их вызывающий: слою героя нужны DrawData, а не батч
        public static void Walk(ReadOnlySpan<Vector2> path, WidthFunction width, ColorFunction color, Put put)
        {
            float length = 0f;
            for (int i = 1; i < path.Length; i++)
                length += Vector2.Distance(path[i - 1], path[i]);
            if (length < 0.5f)
                return;

            float walked = 0f;
            var last = new Point(int.MinValue, int.MinValue);
            for (int i = 1; i < path.Length; i++)
            {
                float segment = Vector2.Distance(path[i - 1], path[i]);
                int steps = Math.Max(1, (int)MathF.Ceiling(segment / 2f));
                for (int s = 0; s < steps; s++)
                {
                    float t = s / (float)steps, along = Math.Min((walked + segment * t) / length, 1f);
                    int cells = width(along);
                    if (cells <= 0)
                        continue;
                    Vector2 at = Vector2.Lerp(path[i - 1], path[i], t);
                    var cell = new Point((int)MathF.Floor(at.X / 2f) - (cells - 1) / 2, (int)MathF.Floor(at.Y / 2f) - (cells - 1) / 2);
                    if (cell == last)
                        continue;
                    last = cell;
                    put(new Vector2(cell.X, cell.Y) * 2f, new Vector2(cells * 2f), color(along));
                }
                walked += segment;
            }
        }

        public static void Bezier(Span<Vector2> into, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            for (int i = 0; i < into.Length; i++)
            {
                float t = i / (float)(into.Length - 1), u = 1f - t;
                into[i] = a * (u * u * u) + b * (3f * u * u * t) + c * (3f * u * t * t) + d * (t * t * t);
            }
        }
    }
}
