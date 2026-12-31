using System;
using System.Collections.Generic;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Рисунок агатовых стен пещеры с мерцанием (ShimmerVaultView): кольца повторяют её настоящие очертания,
    // поэтому картинка не лежит готовой, а считается по форме полости — один раз, в фоновом потоке.
    //
    // Полосы — ступени расстояния до скалы, искажённого шумом. Тонкие светлые жилы между ними освещены снизу,
    // от озера, под каждой лежит тень: кольцо читается полкой. Там, где до скалы далеко, агат обрывается
    // щёткой кристаллов, и в проёме виден дальний грот. Местами в камне сидят глазки — свои кольца вокруг пустоты.
    //
    // 1 точка = арт-пиксель (2 px мира), клетка — 8 точек. Случайность своя, от seed: у всех клиентов
    // и после перезахода рисунок один и тот же
    public sealed class AgatePainter
    {
        public const int Cell = 8;

        // Clear — ничего нет, Opening — проём в дальний грот (цвет всё равно посчитан: это агат без проёма), Stone — агат
        public const byte Clear = 0, Opening = 128, Stone = 255;
        private const byte EdgeShade = 190, SoftShade = 160;      // проём в тени от края агата

        private const float RockCrust = 3f;           // тёмная корка у самой скалы
        private const float MinRim = 17f, MaxRim = 58f;
        private const float RimShare = 0.17f;         // толщина агата в долях высоты зала над озером
        private const float CoreShare = 0.62f, CoreSquash = 0.72f;    // друза отдельного камня: доля толщи, сплюснута по высоте
        private const float LightReach = 210f;        // докуда достаёт свет озера
        private const float ShoreShare = 0.45f;       // над полом агат тоньше: проём доходит почти до берега

        // Полоса: ширина и цвет от тени к свету. Жила — тонкая, светлая, с тенью под ней
        private readonly record struct Band(float Width, int Ramp, bool Vein = false);

        private static readonly byte[][] Ramps =
        [
            Hex("0d0a1e 151029 1f1738 2c2149 3c2e5c"),     // 0 корка: почти чёрная слива
            Hex("1c0f33 2b184a 3e2360 573376 74488c"),     // 1 слива
            Hex("37194f 52265f 73376f 964d80 b86b92"),     // 2 роза
            Hex("111a3c 1a2a56 264173 355f8f 4a83a8"),     // 3 лазурь
            Hex("241b4c 362a68 4c3e86 6858a4 8a7bc2"),     // 4 сирень
            Hex("0f2c44 174458 22626e 348485 57a99e"),     // 5 бирюза
            Hex("6e4a55 a8745f dca66c f8d894 fff2cc"),     // 6 жила: золото
            Hex("2a6a7c 3f9a9c 74cdbd b6f2da f0fff2"),     // 7 жила: мята
            Hex("6c4a86 9a6fae c79bcb eccbe4 fff0f6"),     // 8 жила: молоко
        ];

        // Порядок колец от скалы вглубь; дальше последнего идут снова, начиная с Repeat
        private static readonly Band[] Bands =
        [
            new(RockCrust, 0), new(4.5f, 1), new(1f, 8, true), new(5f, 2), new(2.2f, 1), new(1f, 6, true),
            new(6f, 4), new(2f, 3), new(4.5f, 5), new(1f, 7, true), new(3f, 3), new(5.5f, 1),
            new(1f, 8, true), new(2f, 2), new(1.2f, 6, true), new(5f, 2), new(6f, 4), new(1f, 7, true), new(3.5f, 5), new(4f, 3),
        ];
        private const int Repeat = 1;

        private readonly int _tilesX, _tilesY, _pool, _seed;
        private readonly bool[] _open;                // клетки полости
        private readonly Func<int, int, bool> _noOpening;
        private readonly float[] _depth, _rim;
        private readonly Random _random;

        public int Width { get; }
        public int Height { get; }
        public byte[] Colors { get; }                 // RGBA
        public byte[] Marks { get; }                  // R — Clear/Opening/Stone, G — перелив, B — насколько повёрнуто к озеру, A — 255 внутри полости

        // Куда щётка кристаллов смотрит из стены: по этим точкам расставляется свет. Координаты в точках рисунка
        public List<(int X, int Y)> Tips { get; } = [];

        // open — клетки полости вместе со скосами; pool — первая строка озера; noOpening — где проёма быть не может (спуск)
        public AgatePainter(bool[] open, int tilesX, int tilesY, int pool, int seed, Func<int, int, bool> noOpening)
        {
            _open = open;
            _tilesX = tilesX;
            _tilesY = tilesY;
            _pool = pool * Cell;
            _seed = seed;
            _noOpening = noOpening;
            _random = new Random(seed);
            Width = tilesX * Cell;
            Height = tilesY * Cell;
            Colors = new byte[Width * Height * 4];
            Marks = new byte[Width * Height * 4];
            _rim = new float[Width * Height];
            _depth = Depth();
        }

        public void Paint()
        {
            MeasureRim();
            List<Eye> eyes = PlaceEyes();
            PaintBands(eyes);
            GrowCrystals();
            CastShade();
        }

        // Отдельный камень (AgateSlab): те же кольца, но по его телу, а в самой толще — друза
        public void PaintSlab()
        {
            int core = 0;
            for (int i = 1; i < _depth.Length; i++)
                if (_depth[i] > _depth[core])
                    core = i;
            PaintBands([new Eye(core % Width, core / Width, _depth[core] * CoreShare, CoreSquash, 0)]);
        }

        // Плавный шум вдоль кромки, -1..1
        public float Roughness(int x) => Noise(x / 5f, 0f, 60);

        // Виден ли в этой точке дальний грот
        public bool IsOpening(int x, int y)
            => x >= 0 && y >= 0 && x < Width && y < Height && Marks[(y * Width + x) * 4] is not (Clear or Stone);

        // Полость, а не порода
        public bool IsHollow(int x, int y) => IsOpen(x, y);

        private static byte[] Hex(string row)
        {
            string[] parts = row.Split(' ');
            var ramp = new byte[parts.Length * 3];
            for (int i = 0; i < parts.Length; i++)
                for (int c = 0; c < 3; c++)
                    ramp[i * 3 + c] = Convert.ToByte(parts[i].Substring(c * 2, 2), 16);
            return ramp;
        }

        #region Шум

        private float Hash(int x, int y, int channel)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263 + channel * 1274126177 + _seed * 1103515245;
                h = (h ^ (h >> 13)) * 1274126177;
                h ^= h >> 16;
                return (h & 0x7FFFFFF) / (float)0x7FFFFFF;
            }
        }

        // Плавный шум -1..1
        private float Noise(float x, float y, int channel)
        {
            int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
            float fx = Smooth(x - ix), fy = Smooth(y - iy);
            float top = Mix(Hash(ix, iy, channel), Hash(ix + 1, iy, channel), fx);
            float bottom = Mix(Hash(ix, iy + 1, channel), Hash(ix + 1, iy + 1, channel), fx);
            return Mix(top, bottom, fy) * 2f - 1f;
        }

        private static float Mix(float a, float b, float t) => a + (b - a) * t;

        private static float Smooth(float t)
        {
            t = Math.Clamp(t, 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        #endregion

        #region Глубина

        // Расстояние до скалы, сглаженное: иначе кольца повторяли бы лесенку тайлов
        private float[] Depth()
        {
            const float Far = 1e9f;
            var field = new float[Width * Height];
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                    field[y * Width + x] = _open[y / Cell * _tilesX + x / Cell] ? Far : 0f;
            var line = new float[Math.Max(Width, Height)];
            for (int x = 0; x < Width; x++)
                Transform(field, x, Width, Height, line);
            for (int y = 0; y < Height; y++)
                Transform(field, y * Width, 1, Width, line);
            for (int i = 0; i < field.Length; i++)
                field[i] = MathF.Sqrt(field[i]);
            for (int pass = 0; pass < 2; pass++)
                Blur(field, 5);
            return field;
        }

        // Квадрат расстояния вдоль одной линии (нижняя огибающая парабол)
        private static void Transform(float[] field, int start, int stride, int count, float[] line)
        {
            Span<int> roots = count <= 2048 ? stackalloc int[count] : new int[count];
            Span<float> edges = count <= 2047 ? stackalloc float[count + 1] : new float[count + 1];
            for (int i = 0; i < count; i++)
                line[i] = field[start + i * stride];
            int last = 0;
            roots[0] = 0;
            edges[0] = float.NegativeInfinity;
            edges[1] = float.PositiveInfinity;
            for (int q = 1; q < count; q++)
            {
                float cross;
                while ((cross = (line[q] + q * (float)q - line[roots[last]] - roots[last] * (float)roots[last]) / (2f * (q - roots[last]))) <= edges[last])
                    last--;
                roots[++last] = q;
                edges[last] = cross;
                edges[last + 1] = float.PositiveInfinity;
            }
            for (int q = 0, k = 0; q < count; q++)
            {
                while (edges[k + 1] < q)
                    k++;
                float d = q - roots[k];
                field[start + q * stride] = d * d + line[roots[k]];
            }
        }

        private void Blur(float[] field, int radius)
        {
            var copy = new float[Math.Max(Width, Height)];
            for (int y = 0; y < Height; y++)
                BlurLine(field, y * Width, 1, Width, radius, copy);
            for (int x = 0; x < Width; x++)
                BlurLine(field, x, Width, Height, radius, copy);
        }

        private static void BlurLine(float[] field, int start, int stride, int count, int radius, float[] copy)
        {
            for (int i = 0; i < count; i++)
                copy[i] = field[start + i * stride];
            float sum = 0f;
            for (int i = -radius; i <= radius; i++)
                sum += copy[Math.Clamp(i, 0, count - 1)];
            for (int i = 0; i < count; i++)
            {
                field[start + i * stride] = sum / (radius * 2 + 1);
                sum += copy[Math.Min(i + radius + 1, count - 1)] - copy[Math.Max(i - radius, 0)];
            }
        }

        private bool IsOpen(int x, int y)
            => x >= 0 && y >= 0 && x < Width && y < Height && _open[y / Cell * _tilesX + x / Cell];

        // Клетка полости или соседняя с ней: у блоков прозрачные края, под ними должно быть нарисовано
        private bool IsCovered(int x, int y)
        {
            int cx = x / Cell, cy = y / Cell;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if (cx + dx >= 0 && cy + dy >= 0 && cx + dx < _tilesX && cy + dy < _tilesY && _open[(cy + dy) * _tilesX + cx + dx])
                        return true;
            return false;
        }

        // Толщина агата в каждой точке: у свода больше, у берега меньше, местами вдвое уже
        private void MeasureRim()
        {
            int top = Height;
            for (int i = 0; i < _open.Length && top == Height; i++)
                if (_open[i] && !_noOpening(i % _tilesX, i / _tilesX))
                    top = i / _tilesX * Cell;
            float room = Math.Max(_pool - top, 1f);
            float rim = Math.Clamp(room * RimShare, MinRim, MaxRim);
            for (int y = 0; y < Height; y++)
            {
                float up = Math.Clamp((_pool - y) / room, 0f, 1f);
                for (int x = 0; x < Width; x++)
                {
                    float wave = 1f + 0.62f * Noise(x / 46f, y / 46f, 3) + 0.16f * Noise(x / 15f, y / 15f, 4);
                    float gap = _noOpening(x / Cell, y / Cell) || y >= _pool ? 1000f : 0f;
                    _rim[y * Width + x] = rim * wave * Mix(ShoreShare, 1.35f, up * up) + gap;
                }
            }
            // Проём не обрывается по прямоугольнику спуска, а сужается к нему
            Blur(_rim, 3);
            for (int y = _pool; y < Height; y++)
                for (int x = 0; x < Width; x++)
                    _rim[y * Width + x] = 1000f;
            for (int y = Math.Max(_pool - 4, 0); y < _pool; y++)
                for (int x = 0; x < Width; x++)
                    _rim[y * Width + x] = _rim[Math.Max(_pool - 5, 0) * Width + x];
        }

        // Глубина с изгибами: кольца то сходятся, то расходятся
        private float Warped(int x, int y)
        {
            float depth = _depth[y * Width + x];
            float loose = Smooth(depth / 14f);
            return depth + loose * (5.5f * Noise(x / 31f, y / 31f, 1) + 1.5f * Noise(x / 10f, y / 10f, 2));
        }

        private bool IsHole(int x, int y)
            => x >= 0 && y >= 0 && x < Width && y < Height && _depth[y * Width + x] > _rim[y * Width + x];

        #endregion

        #region Кольца

        private readonly record struct Eye(float X, float Y, float Radius, float Squash, int Seed);

        private List<Eye> PlaceEyes()
        {
            var eyes = new List<Eye>();
            int wanted = 2 + _tilesX * _tilesY / 2600;
            for (int attempt = 0; attempt < 900 && eyes.Count < wanted; attempt++)
            {
                int x = _random.Next(Width), y = _random.Next(Height);
                float depth = _depth[y * Width + x];
                float radius = 6f + 11f * (float)_random.NextDouble();
                if (depth < radius * 0.9f || y > _pool - 10 || _rim[y * Width + x] < depth + radius)
                    continue;
                bool apart = true;
                foreach (Eye other in eyes)
                    apart &= MathF.Abs(other.X - x) + MathF.Abs(other.Y - y) > 110f;
                if (apart)
                    eyes.Add(new Eye(x, y, radius, 0.7f + 0.5f * (float)_random.NextDouble(), eyes.Count));
            }
            return eyes;
        }

        private void PaintBands(List<Eye> eyes)
        {
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    if (!IsCovered(x, y))
                        continue;
                    float depth = Warped(x, y);
                    float gradX = Warped(Math.Min(x + 1, Width - 1), y) - Warped(Math.Max(x - 1, 0), y);
                    float gradY = Warped(x, Math.Min(y + 1, Height - 1)) - Warped(x, Math.Max(y - 1, 0));
                    float facing = Facing(x, y, gradX, gradY);

                    // Глазок раздвигает кольца вокруг себя и рисует свои
                    float around = float.MaxValue;
                    Eye inside = default;
                    foreach (Eye eye in eyes)
                    {
                        float ex = (x - eye.X) * eye.Squash, ey = (y - eye.Y) / eye.Squash;
                        float r = MathF.Sqrt(ex * ex + ey * ey) / eye.Radius + 0.3f * Noise(x / 9f, y / 9f, 20 + eye.Seed) + 0.1f * Noise(x / 4f, y / 4f, 40 + eye.Seed);
                        if (r >= around)
                            continue;
                        around = r;
                        inside = eye;
                    }
                    if (around < 1f)
                    {
                        PaintEye(x, y, around, inside, facing);
                        continue;
                    }
                    if (around < 2f)
                        depth += (2f - around) * (2f - around) * 5f;

                    PaintBand(x, y, depth, facing);
                }
            }
        }

        // 1 — стенка смотрит на озеро, -1 — от него
        private float Facing(int x, int y, float gradX, float gradY)
        {
            float toX = (Width / 2f - x) * 0.45f, toY = _pool - y;
            float length = MathF.Sqrt((toX * toX + toY * toY) * (gradX * gradX + gradY * gradY));
            return length < 0.001f ? 0f : (gradX * toX + gradY * toY) / length;
        }

        private float Glow(int y) => Math.Clamp(1f - Math.Max(_pool - y, 0) / LightReach, 0f, 1f);

        private void PaintBand(int x, int y, float depth, float facing)
        {
            // Кольца где-то шире, где-то уже
            float at = Math.Max(depth, 0f) * (1f + 0.16f * Noise(x / 60f, y / 60f, 5));
            int index = 0;
            while (at >= Bands[index].Width)
            {
                at -= Bands[index].Width;
                if (++index == Bands.Length)
                    index = Repeat;
            }
            Band band = Bands[index];
            Band next = Bands[index + 1 == Bands.Length ? Repeat : index + 1];
            float light = Glow(y);
            float tone;
            byte opal = 0;
            if (band.Vein)
            {
                // Жила гаснет ступенями там, где отвёрнута от озера, и кое-где пропадает совсем
                tone = 1.3f + 1.5f * facing + 1.5f * light;
                if (Noise(x / 17f, y / 17f, 8 + index) > 0.62f)
                    tone = 0f;
                opal = (byte)Math.Clamp(tone * 62f, 0f, 255f);
            }
            else
            {
                float ring = MathF.Sin(depth * 2.1f + index) * 0.5f;
                tone = 0.75f + 1.15f * light + 0.45f * facing + ring * 0.55f + 0.5f * Noise(x / 38f, y / 38f, 6);
                if (index == 0)
                    tone -= 0.4f;
                // Под жилой лежит её тень
                else if (next.Vein && band.Width - at < 1.4f)
                    tone -= 1.4f;
                if (depth < 9f)
                    tone -= (9f - depth) * 0.11f;
            }
            Put(x, y, Ramps[band.Ramp], tone, IsHole(x, y) ? Opening : Stone, opal, facing * light);
        }

        private void PaintEye(int x, int y, float around, Eye eye, float facing)
        {
            float light = Glow(y);
            (int ramp, float tone, byte opal) = around switch
            {
                // Пустота с кристалликами на стенках: точки света вразброс
                < 0.34f => Hash(x, y, 50) > 0.8f ? (7, 2f + 1.6f * light, (byte)255) : (3, 0.2f, (byte)0),
                < 0.42f => (4, 2.2f + light, (byte)60),
                < 0.58f => (5, 1f + light, (byte)0),
                < 0.70f => (3, 0.8f + light, (byte)0),
                < 0.77f => (eye.Seed % 2 == 0 ? 6 : 8, 1.3f + 1.6f * light, (byte)130),
                < 0.92f => (2, 1f + light, (byte)0),
                _ => (0, 0.6f, (byte)0),
            };
            // Сверху глазка тень его края, снизу отсвет
            float tilt = (y - eye.Y) / eye.Radius;
            Put(x, y, Ramps[ramp], tone + tilt * 0.8f, IsHole(x, y) ? Opening : Stone, opal, facing * light);
        }

        private void Put(int x, int y, byte[] ramp, float tone, byte kind, byte opal, float facing)
        {
            int step = Math.Clamp((int)MathF.Round(tone), 0, ramp.Length / 3 - 1) * 3;
            int i = (y * Width + x) * 4;
            Colors[i] = ramp[step];
            Colors[i + 1] = ramp[step + 1];
            Colors[i + 2] = ramp[step + 2];
            Colors[i + 3] = 255;
            Marks[i] = kind;
            Marks[i + 1] = opal;
            Marks[i + 2] = (byte)Math.Clamp((facing + 0.35f) * 190f, 0f, 255f);
            Marks[i + 3] = (byte)(IsOpen(x, y) ? 255 : 0);
        }

        #endregion

        #region Щётка кристаллов

        private static readonly byte[][] CrystalRamps =
        [
            Hex("2b1a52 46307a 6a4ea2 9478c6 c4a8e2 f0dcf6"),     // сирень
            Hex("17305c 23558a 3a86ae 62b8c8 a4e2dc ecfff4"),     // мята
            Hex("4a1f58 74336f a5528a d07fa4 f0b4bc fff0dc"),     // роза
        ];

        // Кристаллы растут от края агата в проём; длинные собраны кучками, голые места между ними остаются
        private void GrowCrystals()
        {
            var roots = new List<(int X, int Y, float DirX, float DirY)>();
            for (int y = 2; y < _pool - 2; y++)
            {
                for (int x = 2; x < Width - 2; x++)
                {
                    if (IsHole(x, y) || !(IsHole(x + 1, y) || IsHole(x - 1, y) || IsHole(x, y + 1) || IsHole(x, y - 1)))
                        continue;
                    float dirX = 0f, dirY = 0f;
                    for (int dx = -4; dx <= 4; dx++)
                    {
                        for (int dy = -4; dy <= 4; dy++)
                        {
                            if (!IsHole(x + dx, y + dy))
                                continue;
                            dirX += dx;
                            dirY += dy;
                        }
                    }
                    float length = MathF.Sqrt(dirX * dirX + dirY * dirY);
                    if (length > 0.5f)
                        roots.Add((x, y, dirX / length, dirY / length));
                }
            }

            // Вразбивку, а не строками: соседи перекрывают друг друга как попало
            for (int i = roots.Count - 1; i > 0; i--)
            {
                int j = _random.Next(i + 1);
                (roots[i], roots[j]) = (roots[j], roots[i]);
            }
            var taken = new List<(int X, int Y, float Room)>();
            foreach ((int x, int y, float dirX, float dirY) in roots)
            {
                float group = Noise(x / 24f, y / 24f, 11);
                if (group < -0.45f)
                    continue;
                float size = 3f + 5f * (float)_random.NextDouble() + Smooth((group + 0.1f) / 0.8f) * (6f + 17f * MathF.Pow((float)_random.NextDouble(), 1.6f));
                // У берега короче: проём там низкий
                size *= dirY < -0.5f ? 0.6f : 1f;
                float room = 1.6f + size * 0.16f;
                bool free = true;
                foreach ((int tx, int ty, float other) in taken)
                {
                    float dx = tx - x, dy = ty - y, near = Math.Max(room, other);
                    if (dx * dx + dy * dy < near * near)
                    {
                        free = false;
                        break;
                    }
                }
                if (!free)
                    continue;
                taken.Add((x, y, room));
                float turn = ((float)_random.NextDouble() - 0.5f) * 1.1f;
                (float sin, float cos) = MathF.SinCos(turn);
                int color = Noise(x / 70f, y / 70f, 12) switch { > 0.22f => 1, < -0.42f => 2, _ => 0 };
                DrawCrystal(x, y, dirX * cos - dirY * sin, dirX * sin + dirY * cos, size, 1.1f + size * 0.13f, CrystalRamps[color]);
                if (size > 13f)
                    Tips.Add((x + (int)(dirX * size), y + (int)(dirY * size)));
            }
        }

        // Призма с гранёным концом: светлая, средняя и тёмная грань, вершина чуть сбоку
        private void DrawCrystal(int rootX, int rootY, float dirX, float dirY, float length, float half, byte[] ramp)
        {
            // Грань, обращённая вниз, ловит свет озера
            float sideX = -dirY, sideY = dirX;
            if (sideY < 0f)
            {
                sideX = -sideX;
                sideY = -sideY;
            }
            float cap = Math.Min(half * 2.1f, length * 0.6f), apex = ((float)_random.NextDouble() - 0.5f) * half * 0.9f;
            float edge = (0.1f + 0.35f * (float)_random.NextDouble()) * half, light = Glow(rootY);
            int reach = (int)(length + half) + 2;
            for (int y = Math.Max(rootY - reach, 0); y <= Math.Min(rootY + reach, _pool - 1); y++)
            {
                for (int x = Math.Max(rootX - reach, 0); x <= Math.Min(rootX + reach, Width - 1); x++)
                {
                    float along = (x - rootX) * dirX + (y - rootY) * dirY, across = (x - rootX) * sideX + (y - rootY) * sideY;
                    if (along < -3f || along > length || !IsOpen(x, y))
                        continue;
                    // К вершине грани сходятся
                    float shrink = along > length - cap ? (length - along) / cap : 1f;
                    float v = across - apex * (1f - shrink);
                    if (MathF.Abs(v) > half * shrink + 0.15f)
                        continue;
                    float ridge = edge * shrink;
                    float grow = Math.Clamp(along / length, 0f, 1f);
                    float tone = (v > ridge ? 3.1f : v > -half * 0.45f * shrink ? 2.1f : 1.0f) + grow * 1.5f + light * 0.9f - 0.8f;
                    if (shrink < 1f && v > ridge)
                        tone += 0.8f;
                    if (MathF.Abs(v - ridge) < 0.5f && half > 2f)
                        tone += 1.1f;
                    if (along < 1.5f)
                        tone -= 1.3f;
                    Put(x, y, ramp, tone, Stone, (byte)(tone > 3.5f ? 150 : 40), 0.35f + 0.4f * light);
                }
            }
        }

        // Край агата отбрасывает тень в проём: две ступени, без размытия
        private void CastShade()
        {
            for (int y = 0; y < _pool; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int i = (y * Width + x) * 4;
                    if (Marks[i] != Opening)
                        continue;
                    int near = 4;
                    for (int dy = -3; dy <= 1; dy++)
                    {
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx >= 0 && ny >= 0 && nx < Width && ny < _pool && Marks[(ny * Width + nx) * 4] == Stone)
                                near = Math.Min(near, Math.Max(Math.Abs(dx), Math.Abs(dy)));
                        }
                    }
                    Marks[i] = near switch { 1 => EdgeShade, 2 or 3 => SoftShade, _ => Opening };
                }
            }
        }

        #endregion
    }
}
