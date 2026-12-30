using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Systems.BlackForest;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Graphics.Kelp
{
    // Короткие настилы Чёрного леса не висят в воде: позади них тёмная скала. Просвет между двумя плитами она заполняет
    // целиком, а под нижней лежит тонкой коркой, с которой свисают сталактиты. В мире её нет, и мест он не хранит: каждый
    // клиент находит настилы по тайлам. Здесь — где скала есть, край ей режет KelpForestRenderer.Rock
    public sealed partial class KelpForestRenderer
    {
        private const int SlabMaxThickness = 9;            // толще — уже не настил, а порода
        private const int SlabMinWidth = 6;
        private const int SlabReach = 46;                  // от столбца до свободного края
        private const float SlabSteep = 0.6f;              // тайлов вниз на тайл вбок: с такого уклона плита уже косая
        private const int SlopeReach = 4;
        private const float FlatFill = 7f, SteepFill = 18f;        // просвет не больше этого скала закрывает целиком
        private const int FillMinWidth = 5;                // уже стольких столбцов просвет не закрывается
        private const float FillHollow = 0.3f, FillHollowMax = 4.5f;    // открытый бок закрытого просвета вогнут: доля просвета и предел, тайлы
        private const float CrustDepth = 1.6f;             // корка под настилом, тайлы
        private const int CrustTaper = 5;                  // к краю плиты корка сходит на нет, а зубья — и к закрытому просвету
        private const int UnderReach = 5;                  // столбцов в обе стороны: низ настила без ступенек
        private const int PocketSize = 40;                 // замкнутая дыра не больше стольких тайлов зарастает
        private const float OpenWater = -4f;               // тайлов до скалы там, где её нет
        private const float InGround = 1f;                 // скала в самой породе: больше — выглянула бы с другой её стороны

        // Сталактиты: по одному на шаг, у каждого свои место, ширина и длина
        private const int ToothStep = 4;
        private const float ToothHalfMin = 1.4f, ToothHalfMax = 2.6f;
        private const float ToothMin = 2f, ToothMax = 9f, ToothRarity = 1.6f;    // чем реже, тем меньше длинных
        private const int SlabTeeth = 991;                 // зерно зубьев под плитами

        private struct Slab
        {
            public int Column;
            public int Top, Under, Floor;                  // строки сетки: верх, первая пустая под настилом, порода под ней
            public int ToLeft, ToRight;                    // столбцов до свободного края
            public int Left, Right;                        // тот же настил в соседних столбцах, -1 — нет
            public bool Filled;                            // просвет под ним закрыт
            public int FillLeft, FillRight;                // столбцов до открытого бока закрытого просвета
            public int FromFill;                           // столбцов от ближайшего закрытого просвета
        }

        // Сетка обхода шире кадра: настил должен дотянуться до своего края и за ним
        private static Rectangle _slabArea;
        private static bool[] _slabSolid = Array.Empty<bool>();
        private static float[] _mass = Array.Empty<float>();       // тайлов внутрь скалы от её края, меньше нуля — вода
        private static float[] _massDrop = Array.Empty<float>();   // тайлов от нижней грани настила, -1 — скалы нет
        private static readonly List<Slab> _slabs = new();
        private static bool[] _pocketSeen = Array.Empty<bool>();
        private static readonly List<int> _pocket = new();
        private static readonly List<int> _slabColumns = new();    // с какого настила начинается столбец

        private static void MeasureSlabs(Rectangle view)
        {
            int above = (int)SteepFill + SlabMaxThickness + 2;
            // Снизу запас на самый высокий просвет: иначе дно не видно, и он кажется коротким
            _slabArea = new Rectangle(view.X - SlabReach - SlopeReach, view.Y - above, view.Width + (SlabReach + SlopeReach) * 2, view.Height + above + (int)SteepFill + 2);
            int columns = _slabArea.Width, rows = _slabArea.Height, size = columns * rows;
            if (_mass.Length < size)
            {
                _slabSolid = new bool[size];
                _pocketSeen = new bool[size];
                _mass = new float[size];
                _massDrop = new float[size];
            }
            Array.Fill(_mass, OpenWater, 0, size);
            Array.Fill(_massDrop, -1f, 0, size);

            FindSlabs(columns, rows);
            MeasureEnds(columns);
            MeasureFills(rows);
            foreach (Slab slab in _slabs)
                AddMass(slab, rows);
            ClosePockets(columns, rows);
            GrowIntoGround(columns, rows);
        }

        // Сетка лежит столбцами: настилы ищутся сверху вниз
        private static void FindSlabs(int columns, int rows)
        {
            _slabs.Clear();
            _slabColumns.Clear();
            for (int x = 0; x < columns; x++)
            {
                _slabColumns.Add(_slabs.Count);
                int at = x * rows;
                for (int y = 0; y < rows; y++)
                    _slabSolid[at + y] = IsRock(_slabArea.X + x, _slabArea.Y + y);

                int row = 0;
                while (row < rows && _slabSolid[at + row])     // порода у верха сетки: толщина не видна
                    row++;
                while (row < rows)
                {
                    while (row < rows && !_slabSolid[at + row])
                        row++;
                    int under = row;
                    while (under < rows && _slabSolid[at + under])
                        under++;
                    if (under >= rows)
                        break;
                    int floor = under;
                    while (floor < rows && !_slabSolid[at + floor])
                        floor++;
                    if (under - row <= SlabMaxThickness && IsForestRock(_slabArea.X + x, _slabArea.Y + row)
                        && !BlackForestSystem.InLair(new Vector2(_slabArea.X + x, _slabArea.Y + under + 1) * 16f))
                        _slabs.Add(new Slab { Column = x, Top = row, Under = under, Floor = floor, Left = -1, Right = -1 });
                    row = floor;
                }
            }
            _slabColumns.Add(_slabs.Count);
        }

        // Короткий настил где-то кончается. Сплошной ярус и уступ, вросший в породу обоими концами, скалы не просят
        private static void MeasureEnds(int columns)
        {
            for (int x = 0; x < columns; x++)
                MeasureEnd(x, x - 1, columns, true);
            for (int x = columns - 1; x >= 0; x--)
                MeasureEnd(x, x + 1, columns, false);
        }

        private static void MeasureEnd(int x, int beside, int columns, bool left)
        {
            for (int i = _slabColumns[x]; i < _slabColumns[x + 1]; i++)
            {
                Slab slab = _slabs[i];
                int link = -1, reach = SlabReach + 1;          // край сетки: чем настил кончается, неизвестно
                if (beside >= 0 && beside < columns)
                {
                    for (int k = _slabColumns[beside]; k < _slabColumns[beside + 1] && link < 0; k++)
                    {
                        if (_slabs[k].Top < slab.Under && slab.Top < _slabs[k].Under)
                            link = k;
                    }
                    reach = link < 0 ? 0 : (left ? _slabs[link].ToLeft : _slabs[link].ToRight) + 1;
                    for (int y = slab.Top; link < 0 && y < slab.Under; y++)
                    {
                        if (_slabSolid[beside * _slabArea.Height + y])
                            reach = SlabReach + 1;
                    }
                }
                if (left)
                    (slab.Left, slab.ToLeft) = (link, reach);
                else
                    (slab.Right, slab.ToRight) = (link, reach);
                _slabs[i] = slab;
            }
        }

        private static bool HasRock(in Slab slab)
            => Math.Min(slab.ToLeft, slab.ToRight) <= SlabReach && slab.ToLeft + slab.ToRight + 1 >= SlabMinWidth;

        private static void MeasureFills(int rows)
        {
            for (int i = 0; i < _slabs.Count; i++)
            {
                Slab slab = _slabs[i];
                float steep = MathHelper.SmoothStep(0f, 1f, Math.Min(SlopeOf(slab) / SlabSteep, 1f));
                slab.Filled = HasRock(slab) && slab.Floor - slab.Under <= MathHelper.Lerp(FlatFill, SteepFill, steep);
                _slabs[i] = slab;
            }
            for (int i = 0; i < _slabs.Count; i++)
                _slabs[i] = _slabs[i] with { FillLeft = FillEnd(_slabs[i], true, rows), FromFill = FromFill(_slabs[i], _slabs[i].Left) };
            for (int i = _slabs.Count - 1; i >= 0; i--)
                _slabs[i] = _slabs[i] with { FillRight = FillEnd(_slabs[i], false, rows), FromFill = Math.Min(_slabs[i].FromFill, FromFill(_slabs[i], _slabs[i].Right)) };
        }

        private static int FromFill(in Slab slab, int beside) => slab.Filled ? 0 : beside >= 0 ? _slabs[beside].FromFill + 1 : SlabReach;

        private static int FillEnd(in Slab slab, bool left, int rows)
        {
            if (!slab.Filled)
                return 0;
            int link = left ? slab.Left : slab.Right;
            if (link >= 0)
                return _slabs[link].Filled ? Math.Min((left ? _slabs[link].FillLeft : _slabs[link].FillRight) + 1, SlabReach) : 0;

            // Настил кончился: бок открыт, если рядом вода, а не порода
            int beside = slab.Column + (left ? -1 : 1), ground = 0;
            if (beside < 0 || beside >= _slabArea.Width)
                return SlabReach;
            for (int y = slab.Under; y < Math.Min(slab.Floor, rows); y++)
                ground += _slabSolid[beside * rows + y] ? 1 : 0;
            return ground * 2 > slab.Floor - slab.Under ? SlabReach : 0;
        }

        private static void AddMass(in Slab slab, int rows)
        {
            if (!HasRock(slab))
                return;
            int end = Math.Min(slab.ToLeft, slab.ToRight), at = slab.Column * rows;
            for (int y = slab.Top; y < slab.Under; y++)
                RaiseMass(at + y, Math.Min(end, InGround), 0);

            if (slab.Filled && slab.FillLeft + slab.FillRight + 1 >= FillMinWidth)
            {
                float gap = slab.Floor - slab.Under, hollow = Math.Min(gap * FillHollow, FillHollowMax);
                for (int y = slab.Under; y < Math.Min(slab.Floor, rows); y++)
                {
                    float across = (y + 0.5f - slab.Under) / gap * 2f - 1f;
                    RaiseMass(at + y, Math.Min(slab.FillLeft, slab.FillRight) + 0.5f - hollow * MathF.Sqrt(1f - across * across), y - slab.Under);
                }
            }

            float taper = MathHelper.SmoothStep(0f, 1f, Math.Min(end / (float)CrustTaper, 1f));
            float bottom = UnderLine(slab) + CrustDepth * taper;
            float teeth = taper * Math.Min(slab.FromFill / (float)CrustTaper, 1f);
            for (int y = slab.Under; y < Math.Min(slab.Floor, rows); y++)
            {
                float below = y + 0.5f - bottom, inside = Math.Max(-below, InTooth(_slabArea.X + slab.Column + 0.5f, below, teeth, SlabTeeth));
                if (inside <= OpenWater)
                    break;
                RaiseMass(at + y, inside, y - slab.Under);
            }
        }

        private static void RaiseMass(int at, float inside, int drop)
        {
            if (inside <= _mass[at])
                return;
            _mass[at] = inside;
            _massDrop[at] = drop;
        }

        // Низ настила, сглаженный по соседним столбцам
        private static float UnderLine(in Slab slab)
        {
            float sum = slab.Under;
            int count = 1;
            for (int i = 0, k = slab.Left; i < UnderReach && k >= 0; i++, k = _slabs[k].Left, count++)
                sum += _slabs[k].Under;
            for (int i = 0, k = slab.Right; i < UnderReach && k >= 0; i++, k = _slabs[k].Right, count++)
                sum += _slabs[k].Under;
            return sum / count;
        }

        // Тайлов внутрь ближайшего зуба от его края, меньше нуля — мимо. below — сколько от корня зубьев до точки, scale — длина ряда
        private static float InTooth(float tileX, float below, float scale, int seed)
        {
            float inside = OpenWater;
            if (scale <= 0f)
                return inside;
            int near = (int)MathF.Floor(tileX / ToothStep);
            for (int i = near - 1; i <= near + 1; i++)
            {
                // Остриё точно в середине столбца: форма считается по столбцам, иначе оно срежется
                float middle = MathF.Floor((i + KelpLayout.Hash01(i, seed)) * ToothStep) + 0.5f;
                float half = MathHelper.Lerp(ToothHalfMin, ToothHalfMax, KelpLayout.Hash01(i, seed + 1));
                float length = MathHelper.Lerp(ToothMin, ToothMax, MathF.Pow(KelpLayout.Hash01(i, seed + 2), ToothRarity)) * scale;
                float steep = length / half;
                inside = Math.Max(inside, (length - steep * Math.Abs(tileX - middle) - below) / MathF.Sqrt(1f + steep * steep));
            }
            return inside;
        }

        // Окошки внутри скалы: под случайным блоком в просвете или на стыке двух плит
        private static void ClosePockets(int columns, int rows)
        {
            Array.Clear(_pocketSeen, 0, columns * rows);
            for (int start = 0; start < columns * rows; start++)
            {
                if (!IsPocket(start))
                    continue;
                bool closed = true, atRock = false;
                _pocket.Clear();
                _pocket.Add(start);
                _pocketSeen[start] = true;
                for (int i = 0; i < _pocket.Count; i++)
                {
                    int at = _pocket[i], x = at / rows, y = at % rows;
                    if (x == 0 || y == 0 || x == columns - 1 || y == rows - 1)
                    {
                        closed = false;                        // дальше сетки не видно
                        continue;
                    }
                    Spread(at - 1, ref atRock);
                    Spread(at + 1, ref atRock);
                    Spread(at - rows, ref atRock);
                    Spread(at + rows, ref atRock);
                }
                if (!closed || !atRock || _pocket.Count > PocketSize)
                    continue;
                foreach (int at in _pocket)
                    RaiseMass(at, 1f, 0);
            }
        }

        private static void Spread(int at, ref bool atRock)
        {
            atRock |= _mass[at] > 0f;
            if (!IsPocket(at))
                return;
            _pocketSeen[at] = true;
            _pocket.Add(at);
        }

        private static bool IsPocket(int at) => !_pocketSeen[at] && !_slabSolid[at] && _mass[at] <= 0f;

        // Порода рядом со скалой — тоже скала, иначе у стены и дна осталась бы щель
        private static void GrowIntoGround(int columns, int rows)
        {
            bool IsWaterRock(int at) => !_slabSolid[at] && _mass[at] > 0f;

            for (int at = rows; at < (columns - 1) * rows; at++)
            {
                if (_slabSolid[at] && (IsWaterRock(at - 1) || IsWaterRock(at + 1) || IsWaterRock(at - rows) || IsWaterRock(at + rows)))
                    _mass[at] = InGround;
            }
        }

        private static float SlopeOf(in Slab slab)
        {
            Slab left = slab, right = slab;
            int width = 0;
            for (int i = 0; i < SlopeReach && left.Left >= 0; i++, width++)
                left = _slabs[left.Left];
            for (int i = 0; i < SlopeReach && right.Right >= 0; i++, width++)
                right = _slabs[right.Right];
            return width == 0 ? 0f : Math.Abs(left.Under - right.Under) / (float)width;
        }

        private static bool IsRock(int x, int y)
        {
            if (!WorldGen.InWorld(x, y, 1))
                return true;
            Tile tile = Main.tile[x, y];
            return tile.HasTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];
        }

        private static bool IsForestRock(int x, int y)
            => ZoneStones.Contains(Main.tile[x, y].TileType) || Main.tile[x, y].TileType == ModContent.TileType<Tidesand_tile>();
    }
}
