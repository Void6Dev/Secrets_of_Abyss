using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using Terraria.ModLoader;
using Terraria.WorldBuilding;
using SoADev.Common.Utils;
using SoADev.Content.Tiles.Nature;
using SoADev.Content.Walls;

namespace SoADev.Common.Systems.TideOcean
{
    // Коралловые арки I зоны — ориентиры открытой воды. На большом и среднем мире между рифом
    // и галеоном помещается одна огромная, во всю котловину с ареной; на малом, где море мелкое,
    // встают две-три поменьше. Сделаны рельефом, а не постройкой: своих спрайтов не требуют.
    //
    // Арка набрана из СТЕН, а не из блоков: читается силуэтом, но воду не перегораживает.
    // Пасс только дорисовывает стену в пустой воде и НИЧЕГО не вырезает. Раньше он заливал пролёт
    // водой, а место искал по первому твёрдому тайлу сверху — ровной «площадкой» на нужной
    // глубине оказывалась палуба галеона, и пята арки сносила каюту капитана
    public class CoralArchPass : GenPass
    {
        private const int MaxArches = 3;
        private const int MinHalfSpan = 18;
        private const int MaxHalfSpan = 62;
        private const int HalfSpanStep = 2;
        private const int CenterStep = 3;
        private const float MaxHeightToHalfSpan = 1.45f;
        private const float MinHeightToHalfSpan = 0.95f;   // ниже арка читается горбом
        private const float CompanionScale = 0.72f;        // каждая следующая не больше этой доли предыдущей
        private const float CompanionGap = 1.08f;          // арки не ближе суммы полупролётов на столько
        private const float ThicknessToHalfSpan = 0.21f;   // толщина дуги растёт вместе с пролётом
        private const int MinThickness = 5;
        private const int MaxThickness = 13;

        // Верхушка не подходит к зеркалу воды. Запас большой: после генерации море садится
        // тайлов на десять — вода стекает в пустой корпус галеона
        private const int WaterSurfaceMargin = 15;
        private const int RoofMargin = 5;            // и к навесу мыса маяка
        private const int ShipMargin = 7;            // вокруг галеона пусто
        private const int SeabedScanDepth = 260;
        private const int MaxFootStep = 9;           // перепад дна под самой пятой
        private const int MaxFootDrop = 5;           // и на соседний столбец: нога не встаёт в шахту печати
        private const float MaxFootTilt = 0.5f;      // разница высот двух пят к полупролёту
        private const float TiltPenalty = 0.4f;
        private const float FlareHeightShare = 0.3f; // нижняя доля дуги, где нога раздаётся к дну
        private const float FlareWidthShare = 0.9f;  // и на сколько толщин
        private const float ShapePower = 2.25f;      // плечи полнее, чем у эллипса
        private const int FootSink = 3;              // стена заходит за верхний слой дна
        private const int NoiseChannel = 91;

        private static ushort ArchWallType => (ushort)ModContent.WallType<ReefCoral_wall>();

        private struct Arch
        {
            public int CenterX, HalfSpan, Height, Thickness;
            public int LeftFloor, RightFloor;   // первый твёрдый тайл под пятами
            public int Channel;

            // Линия, соединяющая пяты: на склоне одна нога длиннее другой
            public readonly float BaseY(float x)
                => TideNoise.Lerp(LeftFloor, RightFloor, TideNoise.Clamp01((x - (CenterX - HalfSpan)) / (HalfSpan * 2f)));
        }

        // Миры, созданные до этой версии пасса: арка могла встать пятами на палубу галеона.
        // Такая арка снимается целиком при загрузке мира, стоящие в стороне остаются.
        // Коралловую стену игрок поставить не может — задеть его постройку нельзя.
        // Рамки стен не хранятся в мире и считаются позже, обновлять их здесь не нужно
        internal static void RemoveFromShip(Rectangle ship)
        {
            ushort wall = ArchWallType;
            var queue = new Queue<Point>();
            int removed = 0;

            void Take(int x, int y)
            {
                if (!GenTiles.InBounds(x, y) || Main.tile[x, y].WallType != wall)
                    return;
                GenTiles.SetWall(x, y, WallID.None);
                queue.Enqueue(new Point(x, y));
                removed++;
            }

            for (int x = ship.Left; x < ship.Right; x++)
                for (int y = ship.Top; y < ship.Bottom; y++)
                    Take(x, y);

            while (queue.Count > 0)
            {
                Point c = queue.Dequeue();
                for (int ox = -1; ox <= 1; ox++)
                    for (int oy = -1; oy <= 1; oy++)
                        Take(c.X + ox, c.Y + oy);
            }

            if (removed > 0)
                SoALog.Info("CoralArch", $"старая арка снята с галеона, клеток: {removed}");
        }

        // Столбцы моря: навес сверху и дно под ним, в тайлах мира
        private int _left, _waterTop;
        private int[] _roof, _floor;

        public CoralArchPass(string name, float loadWeight) : base(name, loadWeight)
        {
        }

        protected override void ApplyPass(GenerationProgress progress, GameConfiguration configuration)
        {
            progress.Message = Terraria.Localization.Language.GetTextValue("Mods.SoADev.WorldGen.CoralArch");

            if (TideOceanPass.SeaEdgeX <= 0 || TideOceanPass.SeaShoreX <= 0)
            {
                SoALog.Info("CoralArch", "моря нет, арки не ставятся");
                return;
            }

            _waterTop = TideOceanPass.SeaWaterTopY;
            MeasureSea();

            Rectangle ship = SunkenShipSystem.Area;
            if (!ship.IsEmpty)
                ship.Inflate(ShipMargin, ShipMargin);

            var arches = new List<Arch>();
            int limit = MaxHalfSpan;
            while (arches.Count < MaxArches && limit >= MinHalfSpan && TryFindSite(limit, ship, arches, out Arch arch))
            {
                arches.Add(arch);
                limit = Math.Min(limit, (int)(arch.HalfSpan * CompanionScale));
            }

            if (arches.Count == 0)
                SoALog.Info("CoralArch", "свободной глубокой воды под арку не нашлось");

            foreach (Arch arch in arches)
            {
                BuildArch(arch, ship);
                Decorate(arch, ship);
                SoALog.Info("CoralArch", $"арка: x={arch.CenterX}, пяты={arch.LeftFloor}/{arch.RightFloor}, "
                    + $"пролёт={arch.HalfSpan * 2}, высота={arch.Height}, толщина={arch.Thickness}");
            }
        }

        // Под маяком столбец начинается с породы мыса: вода и дно ищутся уже под ней
        private void MeasureSea()
        {
            _left = Math.Min(TideOceanPass.SeaEdgeX, TideOceanPass.SeaShoreX);
            int count = Math.Abs(TideOceanPass.SeaShoreX - TideOceanPass.SeaEdgeX) + 1;
            int bottom = Math.Min(Main.maxTilesY - 40, _waterTop + SeabedScanDepth);
            _roof = new int[count];
            _floor = new int[count];

            for (int i = 0; i < count; i++)
            {
                int x = _left + i;
                int y = _waterTop + 1;
                while (y < bottom && GenTiles.IsSolid(x, y))
                    y++;
                _roof[i] = y == _waterTop + 1 ? _waterTop - RoofMargin + WaterSurfaceMargin : y;

                while (y < bottom && !GenTiles.IsSolid(x, y))
                    y++;
                _floor[i] = y < bottom ? y : -1;
            }
        }

        private bool InSea(int x) => x >= _left && x < _left + _floor.Length && _floor[x - _left] > 0;

        // Самая большая арка, которая помещается целиком. Из одинаковых выбирается
        // та, у которой пяты стоят ровнее
        private bool TryFindSite(int maxHalfSpan, Rectangle ship, List<Arch> placed, out Arch best)
        {
            best = default;
            float bestScore = float.MinValue;
            int channel = NoiseChannel + placed.Count * 17;

            for (int half = maxHalfSpan; half >= MinHalfSpan; half -= HalfSpanStep)
            {
                // Меньшие пролёты уже не обгонят найденное даже на идеально ровном дне
                if (half < bestScore)
                    break;

                for (int x = _left + WorldGen.genRand.Next(CenterStep); x < _left + _floor.Length; x += CenterStep)
                {
                    if (!TryFit(x, half, channel, ship, placed, out Arch arch))
                        continue;

                    float score = half - Math.Abs(arch.LeftFloor - arch.RightFloor) * TiltPenalty;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = arch;
                    }
                }
            }
            return bestScore > float.MinValue;
        }

        private bool TryFit(int centerX, int half, int channel, Rectangle ship, List<Arch> placed, out Arch arch)
        {
            arch = default;
            foreach (Arch other in placed)
                if (Math.Abs(other.CenterX - centerX) < (other.HalfSpan + half) * CompanionGap)
                    return false;

            int thickness = Math.Clamp((int)(half * ThicknessToHalfSpan), MinThickness, MaxThickness);
            int left = centerX - half - thickness / 2, right = centerX + half + thickness / 2;
            if (!TryFoot(left, thickness, out int leftFloor) || !TryFoot(right, thickness, out int rightFloor)
                || Math.Abs(leftFloor - rightFloor) > half * MaxFootTilt)
                return false;

            arch = new Arch
            {
                CenterX = centerX, HalfSpan = half, Thickness = thickness,
                LeftFloor = leftFloor, RightFloor = rightFloor, Channel = channel
            };

            float middle = (leftFloor + rightFloor) * 0.5f;
            int height = (int)Math.Min(half * MaxHeightToHalfSpan, middle - _waterTop - WaterSurfaceMargin - thickness);
            if (height < half * MinHeightToHalfSpan)
                return false;
            arch.Height = height;

            // Пролёт должен быть открыт: бугор дна посередине закрыл бы его
            if (!InSea(centerX) || _floor[centerX - _left] < middle - height * 0.4f)
                return false;

            return OutlineFits(arch, ship);
        }

        private bool TryFoot(int x, int thickness, out int floor)
        {
            floor = 0;
            int highest = int.MaxValue, lowest = 0;
            for (int k = x - thickness; k <= x + thickness; k++)
            {
                if (!InSea(k))
                    return false;
                if (k > x - thickness && Math.Abs(_floor[k - _left] - _floor[k - 1 - _left]) > MaxFootDrop)
                    return false;
                highest = Math.Min(highest, _floor[k - _left]);
                lowest = Math.Max(lowest, _floor[k - _left]);
            }
            floor = _floor[x - _left];
            return lowest - highest <= MaxFootStep * 2 && Math.Abs(floor - highest) <= MaxFootStep;
        }

        // Наружный край дуги столбец за столбцом: не задевает галеон и не упирается в навес
        private bool OutlineFits(in Arch arch, Rectangle ship)
        {
            int reach = OuterReach(arch);
            for (int x = arch.CenterX - reach; x <= arch.CenterX + reach; x++)
            {
                if (!InSea(x))
                    return false;

                int top = int.MaxValue;
                for (int y = (int)arch.BaseY(x) - arch.Height - arch.Thickness * 2; y < _floor[x - _left]; y++)
                {
                    if (!InBand(arch, x, y))
                        continue;
                    if (top == int.MaxValue)
                        top = y;
                    if (ship.Contains(x, y))
                        return false;
                }

                if (top != int.MaxValue && top < _roof[x - _left] + RoofMargin)
                    return false;
            }
            return true;
        }

        private static int OuterReach(in Arch arch)
            => arch.HalfSpan + (int)(arch.Thickness * (1.35f + FlareWidthShare)) + 2;

        // Клетка внутри дуги. Толщина гуляет по шуму вдоль дуги, внутренний край рваный,
        // нога к дну раздаётся — иначе дуга выходит чертёжной и стоит на двух карандашах
        private static bool InBand(in Arch arch, int x, int y)
        {
            float dy = arch.BaseY(x) - y;
            float bend = TideNoise.Signed(y * 0.045f, arch.Channel + 5, 2) * arch.Thickness * 0.45f;
            float dx = x - arch.CenterX + bend;
            float rise = MathF.Max(0f, dy);

            float along = dx * 0.06f + (dx < 0f ? -rise : rise) * 0.05f;
            float thickness = arch.Thickness * (0.75f + 0.6f * TideNoise.Fbm(along, arch.Channel, 3));
            float foot = 1f - TideNoise.Clamp01(rise / (arch.Height * FlareHeightShare));
            thickness += arch.Thickness * FlareWidthShare * foot * foot;

            float bite = (TideNoise.Fbm(x * 0.11f, y * 0.11f, arch.Channel + 9, 2) - 0.5f) * arch.Thickness * 0.7f;
            float half = arch.HalfSpan + bite;
            float height = arch.Height + bite;
            return Radius(dx, rise, half, height) >= 1f
                && Radius(dx, rise, half + thickness, height + thickness) <= 1f;
        }

        private static float Radius(float dx, float dy, float half, float height)
            => MathF.Pow(MathF.Pow(MathF.Abs(dx) / half, ShapePower) + MathF.Pow(dy / height, ShapePower), 1f / ShapePower);

        private void BuildArch(in Arch arch, Rectangle ship)
        {
            ushort wall = ArchWallType;
            int reach = OuterReach(arch);
            int top = int.MaxValue, bottom = 0;

            for (int x = arch.CenterX - reach; x <= arch.CenterX + reach; x++)
            {
                int floor = _floor[x - _left];
                for (int y = _waterTop + WaterSurfaceMargin / 2; y < floor + FootSink; y++)
                {
                    if (ship.Contains(x, y) || !InBand(arch, x, y))
                        continue;

                    Tile tile = Main.tile[x, y];
                    if (tile.WallType != WallID.None || !tile.HasTile && tile.LiquidAmount == 0)
                        continue;
                    GenTiles.SetWall(x, y, wall);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
            }

            if (bottom > 0)
                WorldGen.RangeFrame(arch.CenterX - reach - 1, top - 1, arch.CenterX + reach + 1, bottom + 1);
        }

        // Стены декор не держат — кораллы и ракушки садятся на дно. Светящаяся кайма
        // идёт под пролётом и гуще к середине: сверху виден светлый овал и дуга рифа над ним
        private void Decorate(in Arch arch, Rectangle ship)
        {
            int glowShellType = ModContent.TileType<GlowShell_tile>();
            ushort stoneType = (ushort)ModContent.TileType<Tidestone_tile>();
            ushort sandType = (ushort)ModContent.TileType<Tidesand_tile>();

            for (int dx = -arch.HalfSpan; dx <= arch.HalfSpan; dx += 3)
            {
                int x = arch.CenterX + dx;
                if (!InSea(x))
                    continue;

                int groundY = _floor[x - _left] - 1;
                Tile ground = Main.tile[x, groundY + 1];
                if (ship.Contains(x, groundY) || ground.TileType != stoneType && ground.TileType != sandType
                    || Main.tile[x, groundY].HasTile || Main.tile[x, groundY].LiquidAmount < 200)
                    continue;

                float centerShare = 1f - Math.Abs(dx) / (float)arch.HalfSpan;
                float shellChance = 0.08f + 0.34f * centerShare;
                float coralChance = 0.2f * (1f - centerShare);

                float roll = WorldGen.genRand.NextFloat();
                if (roll < shellChance)
                    WorldGen.PlaceObject(x, groundY, glowShellType, true, WorldGen.genRand.Next(3));
                else if (roll < shellChance + coralChance)
                    ReefDecor.PlaceCoral(x, groundY);
            }
        }
    }
}
