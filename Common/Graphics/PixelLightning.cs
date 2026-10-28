using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.Utilities;

namespace SoA.Common.Graphics
{
    // Молния в пикселях Террарии: ломаная с острыми изломами и короткими ответвлениями,
    // растеризованная по сетке мира 2x2 (1 арт-пиксель). Ядро в 1 пиксель, вокруг — кайма
    // в 1 пиксель своего цвета. Без мягкого свечения: светит Lighting.AddLight у вызывающего.
    // Форма целиком от seed — меняй seed раз в несколько тиков, и молния перескакивает, а не плывёт.
    // Рисовать в обычном мировом батче
    public static class PixelLightning
    {
        private const int ArtPixel = 2;

        // MagicPixel не 1x1 — без явного источника квад тянется на всю текстуру
        private static readonly Rectangle PixelSource = new(0, 0, 1, 1);

        private static readonly HashSet<Point> Core = [];
        private static readonly HashSet<Point> Edge = [];
        private static readonly List<Vector2> Path = [];

        // segment — длина звена в мире, jag — наибольший отскок от прямой,
        // forkChance — шанс ответвления на каждом изломе
        public static void Draw(Vector2 from, Vector2 to, int seed, Color core, Color edge,
            float segment = 14f, float jag = 9f, float forkChance = 0.2f)
        {
            Core.Clear();
            Edge.Clear();
            var rand = new UnifiedRandom(seed);

            BuildPath(from, to, rand, segment, jag);
            for (int i = 1; i < Path.Count; i++)
                Rasterize(Path[i - 1], Path[i]);

            // Ответвления: короткие, уходят под углом и мельчают. Копия пути — BuildPath его перезапишет
            Vector2[] joints = Path.ToArray();
            Vector2 along = (to - from).SafeNormalize(Vector2.UnitX);
            for (int i = 1; i < joints.Length - 1; i++)
            {
                if (rand.NextFloat() >= forkChance)
                    continue;
                float side = rand.NextBool() ? 1f : -1f;
                Vector2 direction = along.RotatedBy(side * rand.NextFloat(0.5f, 1.1f));
                Vector2 start = joints[i];
                Vector2 end = start + direction * segment * rand.NextFloat(1.5f, 2.5f);
                BuildPath(start, end, rand, segment * 0.6f, jag * 0.5f);
                for (int k = 1; k < Path.Count; k++)
                    Rasterize(Path[k - 1], Path[k]);
            }

            foreach (Point p in Core)
            {
                TryEdge(p.X + 1, p.Y);
                TryEdge(p.X - 1, p.Y);
                TryEdge(p.X, p.Y + 1);
                TryEdge(p.X, p.Y - 1);
            }

            DrawPixels(Edge, edge);
            DrawPixels(Core, core);
        }

        // Зигзаг: отскок чаще в другую сторону от прошлого — изломы острые, а не волна.
        // Звенья и отскоки разной длины, иначе выходит ровная пружина.
        // У концов отскок гаснет за полтора звена, чтобы молния выходила ровно из точек
        private static void BuildPath(Vector2 from, Vector2 to, UnifiedRandom rand, float segment, float jag)
        {
            Path.Clear();
            Vector2 span = to - from;
            float length = span.Length();
            Vector2 normal = span.SafeNormalize(Vector2.UnitX).RotatedBy(MathHelper.PiOver2);
            float side = rand.NextBool() ? 1f : -1f;

            Path.Add(from);
            for (float d = segment * rand.NextFloat(0.4f, 1.4f); d < length - segment * 0.5f; d += segment * rand.NextFloat(0.4f, 1.6f))
            {
                float t = d / length;
                if (rand.NextFloat() < 0.65f)
                    side = -side;
                float envelope = Math.Min(1f, Math.Min(t, 1f - t) * length / (segment * 1.5f));
                Path.Add(from + span * t + normal * (side * rand.NextFloat(0.15f, 1f) * jag * envelope));
            }
            Path.Add(to);
        }

        // Брезенхем по арт-пикселям: линия ровно в 1 пиксель, без дыр на диагоналях
        private static void Rasterize(Vector2 a, Vector2 b)
        {
            int x0 = (int)Math.Floor(a.X / ArtPixel), y0 = (int)Math.Floor(a.Y / ArtPixel);
            int x1 = (int)Math.Floor(b.X / ArtPixel), y1 = (int)Math.Floor(b.Y / ArtPixel);
            int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1;
            int error = dx + dy;
            while (true)
            {
                Core.Add(new Point(x0, y0));
                if (x0 == x1 && y0 == y1)
                    return;
                int e2 = 2 * error;
                if (e2 >= dy)
                {
                    error += dy;
                    x0 += sx;
                }
                if (e2 <= dx)
                {
                    error += dx;
                    y0 += sy;
                }
            }
        }

        private static void TryEdge(int x, int y)
        {
            Point p = new(x, y);
            if (!Core.Contains(p))
                Edge.Add(p);
        }

        private static void DrawPixels(HashSet<Point> pixels, Color color)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Vector2 size = new(ArtPixel);
            foreach (Point p in pixels)
            {
                Vector2 at = new Vector2(p.X * ArtPixel, p.Y * ArtPixel) - Main.screenPosition;
                Main.EntitySpriteDraw(pixel, at, PixelSource, color, 0f, Vector2.Zero, size, SpriteEffects.None, 0);
            }
        }
    }
}
