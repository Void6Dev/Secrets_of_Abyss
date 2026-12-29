using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.Utilities;

namespace SoADev.Common.Graphics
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

        // Линии до растеризации в сетку: ствол, ветки первого уровня, веточки второго
        private static readonly List<Point> Core = [];
        private static readonly List<Point> Branch = [];
        private static readonly List<Point> Twig = [];
        private static readonly List<Vector2> Path = [];

        // Сетка арт-пикселей вокруг молнии, на клетку — биты слоёв; виден старший. Не HashSet<Point>:
        // хеш Point — X ^ Y, у тысяч соседних пикселей он совпадал, и толстый разряд рисовался полсекунды
        private const byte HaloBit = 1, EdgeBit = 2, BranchBit = 4, CoreBit = 8;
        private const byte LineBits = CoreBit | BranchBit;
        private const byte LitBits = LineBits | EdgeBit;
        private const int MaxCells = 1 << 24;
        private static byte[] _cells = [];
        private static int _left, _top, _width, _height;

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
            int coreRadius = Math.Max(width - 1, 0), branchRadius = Math.Max(branchWidth - 1, 0);
            // Поля: толщина, кайма, ореол и пустая клетка — соседей можно смотреть без проверок
            if (!ResetGrid(Math.Max(coreRadius, branchRadius) + 1 + (halo.HasValue ? haloWidth : 0) + 1))
                return;
            Stamp(Core, coreRadius, CoreBit);
            Stamp(Branch, branchRadius, BranchBit);
            // Ветки второго уровня — сами по себе кайма
            Stamp(Twig, 0, EdgeBit);
            AddEdge();
            if (halo.HasValue)
                AddHalo(haloWidth);

            DrawRuns(core, Color.Lerp(edge, core, 0.45f), edge, halo ?? default);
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
        private static void Rasterize(Vector2 a, Vector2 b, List<Point> into)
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

        // Пустая сетка по габаритам линий с полями margin. false — рисовать нечего
        private static bool ResetGrid(int margin)
        {
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
            foreach (List<Point> line in (ReadOnlySpan<List<Point>>)[Core, Branch, Twig])
            {
                foreach (Point p in line)
                {
                    x0 = Math.Min(x0, p.X);
                    y0 = Math.Min(y0, p.Y);
                    x1 = Math.Max(x1, p.X);
                    y1 = Math.Max(y1, p.Y);
                }
            }
            if (x0 > x1)
                return false;
            _left = x0 - margin;
            _top = y0 - margin;
            _width = x1 - x0 + 1 + margin * 2;
            _height = y1 - y0 + 1 + margin * 2;
            long cells = (long)_width * _height;
            if (cells > MaxCells)
                return false;
            if (_cells.Length < cells)
                _cells = new byte[cells];
            else
                Array.Clear(_cells, 0, (int)cells);
            return true;
        }

        private static Span<byte> Row(int y) => _cells.AsSpan(y * _width, _width);

        // Каждый пиксель линии — кругом радиуса r
        private static void Stamp(List<Point> line, int r, byte bit)
        {
            foreach (Point p in line)
                Disc(p.X - _left, p.Y - _top, r, r * r + r, bit);
        }

        private static void Disc(int x, int y, int r, int limit, byte bit)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                int half = r;
                while (half * half + dy * dy > limit)
                    half--;
                foreach (ref byte cell in Row(y + dy).Slice(x - half, half * 2 + 1))
                    cell |= bit;
            }
        }

        // Кайма в пиксель вокруг ствола и веток
        private static void AddEdge()
        {
            for (int y = 1; y < _height - 1; y++)
            {
                int row = y * _width;
                for (int x = NextFilled(y, 0); x < _width; x = NextFilled(y, x + 1))
                {
                    int i = row + x;
                    if ((_cells[i] & LineBits) == 0)
                        continue;
                    _cells[i - 1] |= EdgeBit;
                    _cells[i + 1] |= EdgeBit;
                    _cells[i - _width] |= EdgeBit;
                    _cells[i + _width] |= EdgeBit;
                }
            }
        }

        // Ореол шириной r вокруг всего светящегося. Круг кладём только от крайних пикселей:
        // внутренние до ореола не достают дальше них
        private static void AddHalo(int r)
        {
            for (int y = 1; y < _height - 1; y++)
            {
                int row = y * _width;
                for (int x = NextFilled(y, 0); x < _width; x = NextFilled(y, x + 1))
                {
                    int i = row + x;
                    if ((_cells[i] & LitBits) == 0)
                        continue;
                    if ((_cells[i - 1] & LitBits) == 0 || (_cells[i + 1] & LitBits) == 0
                        || (_cells[i - _width] & LitBits) == 0 || (_cells[i + _width] & LitBits) == 0)
                        Disc(x, y, r, r * r, HaloBit);
                }
            }
        }

        // Ближайшая непустая клетка строки от from; _width — таких нет
        private static int NextFilled(int y, int from)
        {
            int skip = from < _width ? Row(y)[from..].IndexOfAnyExcept((byte)0) : -1;
            return skip < 0 ? _width : from + skip;
        }

        private static byte TopBit(byte cell)
            => (cell & CoreBit) != 0 ? CoreBit : (cell & BranchBit) != 0 ? BranchBit : (cell & EdgeBit) != 0 ? EdgeBit : HaloBit;

        // Слои не перекрываются, поэтому соседние пиксели одного слоя идут одной полосой
        private static void DrawRuns(Color core, Color branch, Color edge, Color halo)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            for (int y = 0; y < _height; y++)
            {
                Span<byte> row = Row(y);
                for (int x = NextFilled(y, 0); x < _width;)
                {
                    byte layer = TopBit(row[x]);
                    int end = x + 1;
                    while (end < _width && row[end] != 0 && TopBit(row[end]) == layer)
                        end++;
                    Color color = layer switch { CoreBit => core, BranchBit => branch, EdgeBit => edge, _ => halo };
                    if (color.PackedValue != 0)
                    {
                        Vector2 at = new Vector2((_left + x) * ArtPixel, (_top + y) * ArtPixel) - Main.screenPosition;
                        Main.EntitySpriteDraw(pixel, at, PixelSource, color, 0f, Vector2.Zero, new Vector2((end - x) * ArtPixel, ArtPixel), SpriteEffects.None, 0);
                    }
                    x = NextFilled(y, end);
                }
            }
        }
    }
}
