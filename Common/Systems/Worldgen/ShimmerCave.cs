using System;
using System.Collections.Generic;
using Terraria;
using SoADev.Common.Utils;

namespace SoADev.Common.Systems
{
    // Очертания пещеры с мерцанием для ShimmerVaultPass: только маска, тайлов не трогает.
    // Координаты — расстояние от устья вглубь суши и строка мира.
    //
    // Ход от моря неровный и только у врат с плёнкой ровный, под их размер. Дальше спуск петляет
    // и выводит под свод зала сбоку. Зал собран из трёх пустот разного размера, со сталактитами
    // и буграми на дне; дальний от моря край дна поднят над озером — там сухой берег
    public class ShimmerCave
    {
        private enum Cell : byte { Rock, Front, Sealed }

        public const int CorridorHalfHeight = 3;
        private const int FrameMargin = 2;            // ровный ход по обе стороны врат и плёнки
        private const int MouthReach = 10;            // на столько ход открыт в сторону моря
        private const int FrontFade = 9;              // за столько тайлов до врат ход выравнивается
        private const float FrontRoughness = 3.4f;
        private const float FrontWobble = 2.5f;
        private const int RoofReserve = 12;           // строк маски над ходом

        private const float NeckShare = 0.38f;        // доля высоты под спуск
        private const int HallwayRoom = 6;            // от плёнки до середины первого зальца
        private const int BendHeight = 11;            // высота одного поворота спуска
        private const float MinSwing = 9f;
        private const float MaxSwing = 17f;
        private const float DescentRadius = 3.3f;
        private const float RadiusNoise = 1.7f;
        private const float MinRadius = 2.6f;         // уже — игрок застревает

        private const float ChamberWidthShare = 0.48f;
        private const int MinChamberHalfWidth = 31;
        private const int MaxChamberHalfWidth = 43;
        private const float ChamberShift = 0.45f;     // зал уходит вглубь суши от спуска, в долях полуширины
        private const float EdgeFrequency = 0.075f;
        private const float EdgeNoise = 0.62f;
        private const float PoolShare = 0.33f;        // доля высоты зала под озеро
        private const float FloorWave = 0.13f;        // бугры дна, в долях высоты зала
        private const int ShoreHeight = 3;            // берег выше озера
        private const float ShoreFrom = 0.45f;        // где дно начинает подниматься, в долях полуширины
        private const float ShoreTo = 0.75f;

        private const float SpikeFrequency = 0.24f;
        private const float SpikeThreshold = 0.54f;
        private const float SpikeHeight = 42f;
        private const float MaxSpike = 0.2f;          // в долях высоты зала
        private const int SmoothingSteps = 2;
        private const int PlayerWidth = 2;
        private const int PlayerHeight = 3;

        private const int ChFront = 941;
        private const int ChDescent = 947;
        private const int ChEdge = 953;
        private const int ChFloor = 983;
        private const int ChSpikes = 991;

        private readonly int _gateFrom, _filmEnd, _corridorY;
        private readonly int _phase;                  // сдвиг каналов шума: у каждой попытки своя форма
        private readonly Cell[,] _cells;

        public int From { get; }
        public int To { get; }
        public int Top { get; }
        public int Bottom { get; }
        public int HallTop { get; }
        public int PoolTop { get; }

        // filmEnd — последний столбец плёнки, bottom — нижняя пустая строка зала
        public ShimmerCave(int gateFrom, int filmEnd, int corridorY, int bottom)
        {
            _gateFrom = gateFrom;
            _filmEnd = filmEnd;
            _corridorY = corridorY;
            _phase = WorldGen.genRand.Next(1, 1000) * 1000;

            int height = bottom - corridorY;
            int half = Math.Clamp((int)(height * ChamberWidthShare), MinChamberHalfWidth, MaxChamberHalfWidth);
            float swing = Math.Clamp(height * 0.2f, MinSwing, MaxSwing) * (0.85f + 0.3f * WorldGen.genRand.NextFloat());
            HallTop = corridorY + (int)(height * NeckShare);
            PoolTop = bottom - (int)((bottom - HallTop) * PoolShare);

            int hallway = filmEnd + HallwayRoom;
            int center = hallway + (int)(swing * 0.5f + half * ChamberShift);
            From = -MouthReach;
            To = center + half * 3 / 2;
            Top = corridorY - RoofReserve;
            Bottom = bottom;
            _cells = new Cell[To - From + 1, Bottom - Top + 1];

            CarveDescent(hallway, swing);
            CarveHall(center, half);
            for (int step = 0; step < SmoothingSteps; step++)
                Smooth();
            CarveFront();
        }

        public bool IsOpen(int distance, int y) => At(distance, y) != Cell.Rock;

        public bool IsSealed(int distance, int y) => At(distance, y) == Cell.Sealed;

        public bool IsPool(int distance, int y) => y >= PoolTop && IsSealed(distance, y);

        // Ровный проём врат и плёнки
        public bool InFrame(int distance) => distance >= _gateFrom - FrameMargin && distance <= _filmEnd + FrameMargin;

        private Cell At(int distance, int y)
            => distance < From || distance > To || y < Top || y > Bottom ? Cell.Rock : _cells[distance - From, y - Top];

        private void Set(int distance, int y, Cell cell)
        {
            if (distance >= From && distance <= To && y >= Top && y <= Bottom)
                _cells[distance - From, y - Top] = cell;
        }

        // ---------- Форма ----------

        // Спуск: повороты то к морю, то к суше. Последний отрезок заходит в зал,
        // иначе шум свода мог бы их разделить
        private void CarveDescent(int hallway, float swing)
        {
            int neck = HallTop - _corridorY;
            int bends = Math.Max(1, neck / BendHeight);
            // Начинаем от самого проёма: от середины зальца узкий ход мог с ним не сомкнуться
            for (int distance = _filmEnd + 1; distance <= hallway; distance++)
                CarveDisc(distance, _corridorY, CorridorHalfHeight + 0.5f);
            float fromX = hallway, fromY = _corridorY;
            for (int i = 1; i <= bends + 1; i++)
            {
                float jitter = (WorldGen.genRand.NextFloat() - 0.5f) * swing * 0.4f;
                float toX = hallway + (i % 2 == 1 ? swing : swing * 0.15f) + jitter;
                float toY = i > bends ? HallTop + (PoolTop - HallTop) * 0.45f : _corridorY + neck * i / (bends + 0.6f);
                CarveLeg(fromX, fromY, toX, toY);
                fromX = toX;
                fromY = toY;
            }
        }

        private void CarveLeg(float fromX, float fromY, float toX, float toY)
        {
            int steps = (int)(Math.Abs(toX - fromX) + Math.Abs(toY - fromY)) + 1;
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                // По горизонтали ход разгоняется и тормозит: углы получаются скруглёнными
                float x = TideNoise.Lerp(fromX, toX, TideNoise.SmoothStep(0f, 1f, t));
                float y = TideNoise.Lerp(fromY, toY, t);
                float radius = DescentRadius + TideNoise.Signed(x * 0.17f + y * 0.21f, _phase + ChDescent, 2) * RadiusNoise * 2f;
                CarveDisc(x, y, Math.Max(MinRadius, radius));
            }
        }

        private void CarveDisc(float centerX, float centerY, float radius)
        {
            int reach = (int)radius + 2;
            for (int distance = (int)centerX - reach; distance <= centerX + reach; distance++)
            {
                for (int y = (int)centerY - reach; y <= centerY + reach; y++)
                {
                    float dx = distance - centerX, dy = y - centerY;
                    float edge = radius + (TideNoise.Fbm(distance * 0.3f, y * 0.3f, _phase + ChEdge + 5, 2) - 0.5f) * 2f;
                    if (dx * dx + dy * dy <= edge * edge && distance > _filmEnd)
                        Set(distance, y, Cell.Sealed);
                }
            }
        }

        private void CarveHall(int center, int half)
        {
            int height = Bottom - HallTop;
            for (int distance = From; distance <= To; distance++)
            {
                float across = (distance - center) / (float)half;
                int stalactite = SpikeAt(distance, ChSpikes);
                float shore = TideNoise.SmoothStep(ShoreFrom, ShoreTo, across) * (Bottom - PoolTop + ShoreHeight);
                float rise = shore + TideNoise.Value(distance * 0.11f, _phase + ChFloor) * FloorWave * height + SpikeAt(distance, ChSpikes + 7) * 0.6f;

                for (int y = HallTop; y <= Bottom - (int)rise; y++)
                {
                    float noise = (TideNoise.Fbm(distance * EdgeFrequency, y * EdgeFrequency, _phase + ChEdge, 3) - 0.5f) * EdgeNoise;
                    float down = (y - HallTop) / (float)height;
                    float hung = (y - stalactite - HallTop) / (float)height;
                    if (Hollow(across, down) + noise < 1f && Hollow(across, hung) + noise < 1f)
                        Set(distance, y, Cell.Sealed);
                }
            }
        }

        // Меньше 1 — внутри одной из трёх пустот. across и down — доли полуширины и высоты зала
        private static float Hollow(float across, float down)
            => Math.Min(Ellipse(across + 0.1f, down - 0.6f, 0.75f, 0.55f),
                Math.Min(Ellipse(across - 0.8f, down - 0.55f, 0.5f, 0.3f), Ellipse(across + 0.75f, down - 0.8f, 0.4f, 0.28f)));

        private static float Ellipse(float dx, float dy, float halfWidth, float halfHeight)
            => MathF.Sqrt(dx * dx / (halfWidth * halfWidth) + dy * dy / (halfHeight * halfHeight));

        private int SpikeAt(int distance, int channel)
            => (int)Math.Clamp((TideNoise.Fbm(distance * SpikeFrequency, _phase + channel, 2) - SpikeThreshold) * SpikeHeight, 0f, (Bottom - HallTop) * MaxSpike);

        // Клеточный автомат: снимает одиночные выступы и щели в один тайл
        private void Smooth()
        {
            var next = (Cell[,])_cells.Clone();
            for (int distance = From; distance <= To; distance++)
            {
                for (int y = Top; y <= Bottom; y++)
                {
                    int open = 0;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            if ((dx != 0 || dy != 0) && IsOpen(distance + dx, y + dy))
                                open++;
                        }
                    }
                    if (open >= 5 && distance > _filmEnd)
                        next[distance - From, y - Top] = Cell.Sealed;
                    else if (open <= 3)
                        next[distance - From, y - Top] = Cell.Rock;
                }
            }
            Array.Copy(next, _cells, next.Length);
        }

        // Ход от моря до плёнки. Идёт последним: проём врат сглаживать нельзя
        private void CarveFront()
        {
            for (int distance = From; distance <= _filmEnd + FrameMargin; distance++)
            {
                float rough = TideNoise.SmoothStep(0f, FrontFade, _gateFrom - FrameMargin - distance);
                float middle = _corridorY + TideNoise.Signed(distance * 0.12f, _phase + ChFront, 2) * FrontWobble * rough;
                int top = (int)MathF.Round(middle - CorridorHalfHeight - TideNoise.Value(distance * 0.28f, _phase + ChFront + 3) * FrontRoughness * rough);
                int bottom = (int)MathF.Round(middle + CorridorHalfHeight + TideNoise.Value(distance * 0.24f, _phase + ChFront + 5) * FrontRoughness * 0.6f * rough);
                if (InFrame(distance))
                {
                    for (int y = Top; y <= _corridorY + CorridorHalfHeight + 1; y++)
                        Set(distance, y, Cell.Rock);
                }
                for (int y = top; y <= bottom; y++)
                    Set(distance, y, distance >= _gateFrom ? Cell.Sealed : Cell.Front);
            }
        }

        // ---------- Проверка места ----------

        // Убирает полости, вокруг которых не помещается скорлупа, и всё, что от этого отрезалось.
        // fits — можно ли занять клетку скорлупой
        public void Trim(int shell, Func<int, int, bool> fits)
        {
            var blocked = new List<(int, int)>();
            for (int distance = _filmEnd + 1; distance <= To; distance++)
                CollectBlocked(distance, Top, shell, fits, blocked);
            for (int distance = From; distance <= _filmEnd; distance++)
                CollectBlocked(distance, _corridorY + CorridorHalfHeight + 1, shell, fits, blocked);
            foreach ((int distance, int y) in blocked)
                Set(distance, y, Cell.Rock);
            KeepConnected();
        }

        private void CollectBlocked(int distance, int top, int shell, Func<int, int, bool> fits, List<(int, int)> blocked)
        {
            for (int y = top; y <= Bottom; y++)
            {
                if (IsSealed(distance, y) && !ShellFits(distance, y, shell, fits))
                    blocked.Add((distance, y));
            }
        }

        private bool ShellFits(int distance, int y, int shell, Func<int, int, bool> fits)
        {
            for (int dx = -shell; dx <= shell; dx++)
            {
                for (int dy = -shell; dy <= shell; dy++)
                {
                    if (At(distance + dx, y + dy) == Cell.Front || !fits(distance + dx, y + dy))
                        return false;
                }
            }
            return true;
        }

        private void KeepConnected()
        {
            var reached = new bool[_cells.GetLength(0), _cells.GetLength(1)];
            var queue = new Queue<(int, int)>();

            void Visit(int distance, int y)
            {
                if (!IsSealed(distance, y) || reached[distance - From, y - Top])
                    return;
                reached[distance - From, y - Top] = true;
                queue.Enqueue((distance, y));
            }

            Visit(_filmEnd, _corridorY);
            while (queue.Count > 0)
            {
                (int distance, int y) = queue.Dequeue();
                Visit(distance + 1, y);
                Visit(distance - 1, y);
                Visit(distance, y + 1);
                Visit(distance, y - 1);
            }

            for (int distance = From; distance <= To; distance++)
            {
                for (int y = Top; y <= Bottom; y++)
                {
                    if (IsSealed(distance, y) && !reached[distance - From, y - Top])
                        Set(distance, y, Cell.Rock);
                }
            }
        }

        // Дойдёт ли игрок (2x3 тайла) от плёнки до озера
        public bool Passable()
        {
            var seen = new HashSet<(int, int)>();
            var queue = new Queue<(int, int)>();

            void Visit(int distance, int y)
            {
                for (int dx = 0; dx < PlayerWidth; dx++)
                {
                    for (int dy = 0; dy < PlayerHeight; dy++)
                    {
                        if (!IsSealed(distance + dx, y + dy))
                            return;
                    }
                }
                if (seen.Add((distance, y)))
                    queue.Enqueue((distance, y));
            }

            Visit(_filmEnd, _corridorY);
            while (queue.Count > 0)
            {
                (int distance, int y) = queue.Dequeue();
                if (y >= PoolTop)
                    return true;
                Visit(distance + 1, y);
                Visit(distance - 1, y);
                Visit(distance, y + 1);
                Visit(distance, y - 1);
            }
            return false;
        }

        public int PoolSize()
        {
            int size = 0;
            for (int distance = From; distance <= To; distance++)
            {
                for (int y = PoolTop; y <= Bottom; y++)
                {
                    if (IsPool(distance, y))
                        size++;
                }
            }
            return size;
        }
    }
}
