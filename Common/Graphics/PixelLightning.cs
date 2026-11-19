using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.Utilities;

namespace SoA.Common.Graphics
{
    // Молния в пикселях Террарии: ломаная с острыми изломами и ответвлениями, растеризованная
    // по сетке мира 2x2 (1 арт-пиксель). Слои от центра наружу:
    //   ядро ствола (core) — width арт-пикселей; кайма (edge) — 1 пиксель вокруг;
    //   ореол (halo, необязательно) — ещё 1–2 пикселя полупрозрачного цвета;
    //   ответвления — тоньше и тусклее ствола: ядро цвета каймы, у ответвлений второго уровня
    //   ядра нет вовсе. Так у молнии видна иерархия, а не клубок одинаковых линий.
    // Мягкого свечения нет: светит Lighting.AddLight или мягкий квад у вызывающего.
    // Форма целиком от seed. Тот же seed — тот же канал (повторные удары молнии идут по нему же);
    // branchSeed меняет только ответвления. Рисовать в мировом батче с точечной выборкой
    public static class PixelLightning
    {
        private const int ArtPixel = 2;

        // MagicPixel не 1x1 — без явного источника квад тянется на всю текстуру
        private static readonly Rectangle PixelSource = new(0, 0, 1, 1);

        private static readonly HashSet<Point> Core = [];
        private static readonly HashSet<Point> Branch = [];  // ядро ответвлений первого уровня
        private static readonly HashSet<Point> Twig = [];    // ответвления второго уровня
        private static readonly HashSet<Point> Edge = [];
        private static readonly HashSet<Point> Halo = [];
        private static readonly List<Vector2> Path = [];

        // Совместимый вызов: тонкая молния в пиксель с каймой
        public static void Draw(Vector2 from, Vector2 to, int seed, Color core, Color edge,
            float segment = 14f, float jag = 9f, float forkChance = 0.2f)
            => Draw(from, to, seed, core, edge, segment, jag, forkChance, width: 1);

        // segment — длина звена в мире, jag — наибольший отскок от прямой, forkChance — шанс
        // ответвления на изломе. width — толщина ядра ствола в арт-пикселях, branchWidth — веток. halo — цвет ореола
        // (A < 255 — полупрозрачный), haloWidth — его ширина. reach 0..1 — нарисовать только
        // начало канала (лидер молнии растёт от неба вниз). branchSeed — форма ответвлений,
        // -1 — от seed. branchReach — доля длины ответвлений (растут вместе с лидером)
        public static void Draw(Vector2 from, Vector2 to, int seed, Color core, Color edge,
            float segment, float jag, float forkChance, int width, Color? halo = null, int haloWidth = 1,
            float reach = 1f, int branchSeed = -1, float branchReach = 1f, bool twigs = false, int branchWidth = 1)
        {
            Core.Clear();
            Branch.Clear();
            Twig.Clear();
            Edge.Clear();
            Halo.Clear();
            var rand = new UnifiedRandom(seed);
            var forkRand = new UnifiedRandom(branchSeed < 0 ? seed * 31 + 7 : branchSeed);

            BuildPath(from, to, rand, segment, jag);
            Vector2[] trunk = TrimToReach(reach);
            for (int i = 1; i < trunk.Length; i++)
                Rasterize(trunk[i - 1], trunk[i], Core);

            // Ответвления: уходят под углом от ствола, мельчают; у них свои под-ответвления
            Vector2 along = (to - from).SafeNormalize(Vector2.UnitX);
            for (int i = 1; i < trunk.Length - 1; i++)
            {
                if (forkRand.NextFloat() >= forkChance)
                    continue;
                float side = forkRand.NextBool() ? 1f : -1f;
                Vector2 direction = along.RotatedBy(side * forkRand.NextFloat(0.45f, 1.05f));
                Vector2 end = trunk[i] + direction * segment * forkRand.NextFloat(1.6f, 3.2f) * branchReach;
                BuildPath(trunk[i], end, forkRand, segment * 0.6f, jag * 0.6f);
                Vector2[] fork = Path.ToArray();
                for (int k = 1; k < fork.Length; k++)
                    Rasterize(fork[k - 1], fork[k], Branch);

                if (!twigs)
                    continue;
                for (int k = 1; k < fork.Length - 1; k++)
                {
                    if (forkRand.NextFloat() >= 0.4f)
                        continue;
                    Vector2 twigDir = (fork[k] - fork[k - 1]).SafeNormalize(direction).RotatedBy(forkRand.NextFloatDirection() * 0.9f);
                    BuildPath(fork[k], fork[k] + twigDir * segment * forkRand.NextFloat(0.6f, 1.3f) * branchReach, forkRand, segment * 0.4f, jag * 0.4f);
                    for (int m = 1; m < Path.Count; m++)
                        Rasterize(Path[m - 1], Path[m], Twig);
                }
            }

            // Толщина ствола и веток: ядро раздувается кругом радиуса width - 1
            if (width > 1)
                Thicken(Core, width - 1);
            if (branchWidth > 1)
                Thicken(Branch, branchWidth - 1);

            // Кайма вокруг ядра ствола и ответвлений; ветки второго уровня — сами по себе кайма
            Ring(Core, Edge, 1, null);
            Ring(Branch, Edge, 1, Core);
            foreach (Point p in Twig)
            {
                if (!Core.Contains(p) && !Branch.Contains(p))
                    Edge.Add(p);
            }
            Branch.ExceptWith(Core);
            Edge.ExceptWith(Core);
            Edge.ExceptWith(Branch);

            if (halo is Color haloColor)
            {
                HashSet<Point> lit = [.. Core, .. Branch, .. Edge];
                Ring(lit, Halo, haloWidth, null);
                Halo.ExceptWith(lit);
                DrawPixels(Halo, haloColor);
            }

            DrawPixels(Edge, edge);
            DrawPixels(Branch, Color.Lerp(edge, core, 0.45f));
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

        // Ломаная Path, обрезанная по доле длины
        private static Vector2[] TrimToReach(float reach)
        {
            if (reach >= 1f)
                return Path.ToArray();
            float total = 0f;
            for (int i = 1; i < Path.Count; i++)
                total += Vector2.Distance(Path[i - 1], Path[i]);
            float left = total * Math.Max(0f, reach);
            List<Vector2> cut = [Path[0]];
            for (int i = 1; i < Path.Count && left > 0f; i++)
            {
                float len = Vector2.Distance(Path[i - 1], Path[i]);
                if (len >= left)
                {
                    cut.Add(Path[i - 1] + (Path[i] - Path[i - 1]) * (left / Math.Max(len, 0.001f)));
                    break;
                }
                cut.Add(Path[i]);
                left -= len;
            }
            return cut.ToArray();
        }

        // Брезенхем по арт-пикселям: линия ровно в 1 пиксель, без дыр на диагоналях
        private static void Rasterize(Vector2 a, Vector2 b, HashSet<Point> into)
        {
            int x0 = (int)Math.Floor(a.X / ArtPixel), y0 = (int)Math.Floor(a.Y / ArtPixel);
            int x1 = (int)Math.Floor(b.X / ArtPixel), y1 = (int)Math.Floor(b.Y / ArtPixel);
            int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1;
            int error = dx + dy;
            while (true)
            {
                into.Add(new Point(x0, y0));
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

        // Раздуть набор пикселей кругом радиуса r (в арт-пикселях)
        private static readonly List<Point> Scratch = [];

        private static void Thicken(HashSet<Point> set, int r)
        {
            Scratch.Clear();
            Scratch.AddRange(set);
            foreach (Point p in Scratch)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (dx * dx + dy * dy <= r * r + r)
                            set.Add(new Point(p.X + dx, p.Y + dy));
                    }
                }
            }
        }

        // Кольцо шириной r вокруг source (крест на r = 1, круг дальше); skip — куда не класть
        private static void Ring(HashSet<Point> source, HashSet<Point> into, int r, HashSet<Point> skip)
        {
            foreach (Point p in source)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (dx == 0 && dy == 0 || dx * dx + dy * dy > r * r)
                            continue;
                        Point q = new(p.X + dx, p.Y + dy);
                        if (!source.Contains(q) && (skip == null || !skip.Contains(q)))
                            into.Add(q);
                    }
                }
            }
        }

        private static void DrawPixels(HashSet<Point> pixels, Color color)
        {
            if (color.A == 0 && color.R == 0 && color.G == 0 && color.B == 0)
                return;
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
