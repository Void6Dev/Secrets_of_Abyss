using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Utils;
using SoADev.Content.Tiles.Nature;
using SoADev.Content.Walls;

namespace SoADev.Common.Systems
{
    // Убранство пещеры с мерцанием: агат на стенках, островок посреди озера, друзы кварца. Форму пещеры не меняет
    // и берёт её из самого мира, поэтому годится и генератору (ShimmerVaultPass), и миру, созданному раньше
    // (/soashimmer dress). Кольца агата и дальний грот рисует поверх стен ShimmerVaultView.
    //
    // Островок — срез агата на ножке: шляпка чуть выше воды, под водой сходится к ножке, как трутовик.
    // С одного края уступ с высоким кристаллом, остальное ровное — там стоит игрок
    public static class ShimmerVaultDecor
    {
        private const int LiningThickness = 2;        // столько податливого камня кладёт ShimmerVaultPass
        private const int FilmMargin = 5;             // у плёнки кристаллов нет

        private const int MinLake = 24;               // в озере у́же островку тесно
        private const float IslandShare = 0.28f;      // ширина островка в долях озера
        private const int MinIsland = 13, MaxIsland = 16;
        private const int MinHeadroom = 4, GoodHeadroom = 11;
        private const int LedgeWidth = 4;             // уступ под кристаллом
        private const int CupDepth = 4;               // толщина шляпки посередине
        private const int StemHalf = 1, StemLean = 5;

        private const int SpireSpacing = 11, ClumpSpacing = 7, PendantSpacing = 6;
        private const int TilesPerSpire = 26, TilesPerClump = 13, TilesPerPendant = 9;     // столбцов пещеры на одну друзу
        private const int WallPerPatch = 12;          // щётки растут пятнами, между ними голый камень: клеток стенки на пятно
        private const int PatchRadius = 3;
        private const float PatchDensity = 0.55f;

        // Пузыри плёнки прозрачны, а скос закрывает клетку не целиком: за ним видна стена
        internal static bool IsRock(Tile tile)
            => tile.HasUnactuatedTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]
                && tile.TileType != TileID.Bubble && tile.Slope == SlopeType.Solid && !tile.IsHalfBlock;

        public static void Dress()
        {
            if (!ShimmerVaultSystem.Placed)
                return;
            List<Point> cave = Flood();
            if (cave.Count == 0)
                return;
            RemoveQuartz(cave);
            LineWithAgate(cave);
            if (ShimmerVaultSystem.Island.IsEmpty)
                RaiseIsland();
            GrowQuartz(cave);

            Rectangle area = Rectangle.Union(ShimmerVaultSystem.Neck, ShimmerVaultSystem.Chamber);
            WorldGen.RangeFrame(area.Left - LiningThickness, area.Top - LiningThickness, area.Right + LiningThickness, area.Bottom + LiningThickness);
            SoALog.Info("ShimmerVault", $"убранство: клеток {cave.Count}, островок {ShimmerVaultSystem.Island}");
        }

        private static bool Inside(int x, int y) => ShimmerVaultSystem.Neck.Contains(x, y) || ShimmerVaultSystem.Chamber.Contains(x, y);

        // Полость от плёнки до дна озера, вместе со скосами на стенках
        private static List<Point> Flood()
        {
            Rectangle film = ShimmerVaultSystem.Film;
            bool inlandRight = film.X > ShimmerVaultSystem.Gate.X;
            var seen = new HashSet<Point>();
            var cave = new List<Point>();

            void Visit(int x, int y)
            {
                if (Inside(x, y) && !IsRock(Main.tile[x, y]) && seen.Add(new Point(x, y)))
                    cave.Add(new Point(x, y));
            }

            Visit(inlandRight ? film.Right : film.Left - 1, film.Top + film.Height / 2);
            for (int i = 0; i < cave.Count; i++)
            {
                (int x, int y) = (cave[i].X, cave[i].Y);
                Visit(x + 1, y);
                Visit(x - 1, y);
                Visit(x, y + 1);
                Visit(x, y - 1);
            }
            return cave;
        }

        // Блоки остаются такими же мягкими и на тех же местах: печатный камень за ними не трогаем
        private static void LineWithAgate(List<Point> cave)
        {
            ushort stone = (ushort)ModContent.TileType<Tidestone_tile>(), agate = (ushort)ModContent.TileType<Agate_tile>();
            ushort wall = (ushort)ModContent.WallType<Agate_wall>();
            foreach (Point cell in cave)
            {
                Main.tile[cell.X, cell.Y].WallType = wall;
                for (int dx = -LiningThickness; dx <= LiningThickness; dx++)
                {
                    for (int dy = -LiningThickness; dy <= LiningThickness; dy++)
                    {
                        Tile tile = Main.tile[cell.X + dx, cell.Y + dy];
                        if (!tile.HasTile || tile.TileType != stone)
                            continue;
                        tile.TileType = agate;
                        tile.WallType = wall;
                    }
                }
            }
        }

        #region Островок

        private static bool IsLake(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            return !tile.HasTile && tile.LiquidAmount > 0 && tile.LiquidType == LiquidID.Shimmer;
        }

        private static void RaiseIsland()
        {
            // Верхняя строка бывает налита не везде: берега меряем строкой ниже
            int pool = ShimmerVaultSystem.PoolTop;
            (int from, int length) = LongestRun(pool + 1);
            if (length < MinLake)
                return;

            int width = Math.Clamp((int)(length * IslandShare), MinIsland, MaxIsland);
            int left = FindPlace(from, length, width, pool);
            if (left < 0)
                return;

            int ledge = WorldGen.genRand.NextBool() ? 1 : -1;       // с какой стороны уступ
            int stem = left + width / 2 + ledge;                    // ножка не посередине и к дну уходит вбок
            int top = pool, bottom = pool;
            var placed = new HashSet<Point>();
            for (int x = left; x < left + width; x++)
            {
                int edge = Math.Min(x - left, left + width - 1 - x);
                int fromLedge = ledge > 0 ? left + width - 1 - x : x - left;
                int surface = edge == 0 ? pool : fromLedge > 1 && fromLedge <= LedgeWidth + 1 ? pool - 2 : pool - 1;
                float share = Math.Min(edge / (width * 0.5f), 1f);
                int depth = Math.Max(1, (int)MathF.Round(CupDepth * MathF.Sqrt(share) + WorldGen.genRand.NextFloat() * 1.2f));
                for (int y = surface; Inside(x, y); y++)
                {
                    if (IsRock(Main.tile[x, y]) || y > pool + depth && Math.Abs(x - stem + ledge * (y - pool) / StemLean) > StemHalfAt(x, y, pool))
                        break;
                    Place(x, y);
                    placed.Add(new Point(x, y));
                    bottom = Math.Max(bottom, y);
                }
                top = Math.Min(top, surface);
            }
            var island = new Rectangle(left, top, width, bottom - top + 1);
            ShimmerVaultSystem.SetIsland(island);
            MarkBed(island, placed);

            for (int x = island.Left; x < island.Right; x++)
            {
                for (int y = island.Top; y < island.Bottom; y++)
                {
                    if (Main.tile[x, y].HasTile)
                        Tile.SmoothSlope(x, y, applyToNeighbors: false);
                }
            }

            // Высокий кристалл на уступе
            int spire = ledge > 0 ? left + width - 2 - LedgeWidth : left + 2;
            TryGrow(ModContent.GetInstance<QuartzSpire_tile>(), spire, pool - 3, 1);
            // На другом краю — пара щёток, чтобы под ногами осталось ровно
            var shard = ModContent.GetInstance<QuartzShard_tile>();
            int far = ledge > 0 ? left + 1 : left + width - 2;
            TryShard(shard, far, pool - 2, 2);
            TryShard(shard, far + ledge, pool - 2, 1);
        }

        private static (int From, int Length) LongestRun(int y)
        {
            Rectangle hall = ShimmerVaultSystem.Chamber;
            int best = 0, from = 0, run = 0;
            for (int x = hall.Left; x <= hall.Right; x++)
            {
                run = x < hall.Right && IsLake(x, y) ? run + 1 : 0;
                if (run <= best)
                    continue;
                best = run;
                from = x - run + 1;
            }
            return (from, best);
        }

        // Ближе всего к середине озера, но не под сталактитом: над головой должно хватать места
        private static int FindPlace(int from, int length, int width, int pool)
        {
            int middle = from + (length - width) / 2, reach = length / 6;
            int best = -1, bestRoom = MinHeadroom - 1;
            for (int step = 0; step <= reach * 2; step++)
            {
                int left = middle + (step % 2 == 0 ? step / 2 : -(step + 1) / 2);
                int room = Headroom(left, width, pool);
                if (room >= GoodHeadroom)
                    return left;
                if (room <= bestRoom)
                    continue;
                bestRoom = room;
                best = left;
            }
            return best;
        }

        // Пустых строк над ровной частью, самое низкое место
        private static int Headroom(int left, int width, int pool)
        {
            int room = GoodHeadroom;
            for (int x = left - 1; x <= left + width; x++)
            {
                int free = 0;
                while (free < room && Inside(x, pool - 2 - free) && !Main.tile[x, pool - 2 - free].HasTile)
                    free++;
                room = Math.Min(room, free);
            }
            return room;
        }

        // Под шляпкой и у дна ножка расходится
        private static int StemHalfAt(int x, int y, int pool)
        {
            int underCap = Math.Max(0, pool + CupDepth + 3 - y);
            int floor = IsRock(Main.tile[x, y + 1]) ? 2 : IsRock(Main.tile[x, y + 2]) ? 1 : 0;
            return StemHalf + Math.Max(Math.Min(underCap, 2), floor);
        }

        // Дно озера, попавшее в рамку островка, остаётся без стены: по ней рисунок среза отличает его от дна
        private static void MarkBed(Rectangle island, HashSet<Point> placed)
        {
            for (int x = island.Left; x < island.Right; x++)
            {
                for (int y = island.Top; y < island.Bottom; y++)
                {
                    if (IsRock(Main.tile[x, y]) && !placed.Contains(new Point(x, y)))
                        Main.tile[x, y].WallType = WallID.None;
                }
            }
        }

        private static void Place(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            tile.ResetToType((ushort)ModContent.TileType<Agate_tile>());
            tile.WallType = (ushort)ModContent.WallType<Agate_wall>();
            tile.LiquidAmount = 0;
        }

        #endregion

        #region Друзы

        private static void RemoveQuartz(List<Point> cave)
        {
            foreach (Point cell in cave)
            {
                Tile tile = Main.tile[cell.X, cell.Y];
                if (tile.HasTile && TileLoader.GetTile(tile.TileType) is QuartzTile)
                    tile.HasTile = false;
            }
        }

        private static void GrowQuartz(List<Point> cave)
        {
            var cells = new List<Point>(cave);
            for (int i = cells.Count - 1; i > 0; i--)
            {
                int other = WorldGen.genRand.Next(i + 1);
                (cells[i], cells[other]) = (cells[other], cells[i]);
            }
            int columns = ShimmerVaultSystem.Neck.Width + ShimmerVaultSystem.Chamber.Width;
            Scatter<QuartzSpire_tile>(cells, columns / TilesPerSpire, SpireSpacing);
            Scatter<QuartzPendant_tile>(cells, columns / TilesPerPendant, PendantSpacing);
            Scatter<QuartzClump_tile>(cells, columns / TilesPerClump, ClumpSpacing);
            GrowShards(cells);
        }

        private static void Scatter<T>(List<Point> cells, int count, int spacing) where T : QuartzTile
        {
            var tile = ModContent.GetInstance<T>();
            var taken = new List<Point>();
            foreach (Point cell in cells)
            {
                if (taken.Count >= count)
                    return;
                if (taken.Exists(other => Math.Abs(other.X - cell.X) < spacing && Math.Abs(other.Y - cell.Y) < spacing) || OnIsland(cell.X, cell.Y))
                    continue;
                if (TryGrow(tile, cell.X, cell.Y, WorldGen.genRand.Next(tile.StyleCount)))
                    taken.Add(cell);
            }
        }

        // Ровное место на островке — для игрока
        private static bool OnIsland(int x, int y)
        {
            Rectangle island = ShimmerVaultSystem.Island;
            return !island.IsEmpty && x >= island.Left - 3 && x <= island.Right && y >= island.Top - 6;
        }

        private static bool NearFilm(int x, int y)
        {
            Rectangle film = ShimmerVaultSystem.Film;
            film.Inflate(FilmMargin, FilmMargin);
            return film.Contains(x, y);
        }

        private static bool IsDry(int x, int y)
            => Inside(x, y) && !Main.tile[x, y].HasTile && Main.tile[x, y].LiquidAmount == 0 && !NearFilm(x, y);

        // left — левый столбец, y — ряд у опоры: нижний ряд друзы или верхний, если она висит
        private static bool TryGrow(QuartzTile tile, int left, int y, int style)
        {
            int step = tile.Hangs ? 1 : -1, support = y - step;
            for (int dx = 0; dx < tile.Width; dx++)
            {
                if (!IsGround(left + dx, support))
                    return false;
                // Под висящей — ещё столько же пустоты: ход не загораживаем
                int need = tile.Hangs ? tile.Height * 2 : tile.Height;
                for (int row = 0; row < need; row++)
                {
                    if (!IsDry(left + dx, y + row * step))
                        return false;
                }
            }
            for (int dx = 0; dx < tile.Width; dx++)
            {
                Tile ground = Main.tile[left + dx, support];
                ground.Slope = SlopeType.Solid;
                for (int row = 0; row < tile.Height; row++)
                    GenTiles.SetFrame(left + dx, y + row * step, tile.Type, style * tile.Width + dx, tile.Hangs ? row : tile.Height - 1 - row);
            }
            return true;
        }

        // Скос под друзой выпрямится: из-под неё его не видно
        private static bool IsGround(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            return tile.HasUnactuatedTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]
                && tile.TileType != TileID.Bubble && !tile.IsHalfBlock;
        }

        private static void GrowShards(List<Point> cells)
        {
            var tile = ModContent.GetInstance<QuartzShard_tile>();
            List<Point> walls = cells.FindAll(cell => IsDry(cell.X, cell.Y) && SideToGrow(cell.X, cell.Y) >= 0);
            for (int i = 0; i < walls.Count / WallPerPatch; i++)
            {
                int style = WorldGen.genRand.Next(tile.StyleCount);
                foreach (Point cell in walls)
                {
                    int dx = cell.X - walls[i].X, dy = cell.Y - walls[i].Y;
                    if (dx * dx + dy * dy <= PatchRadius * PatchRadius && WorldGen.genRand.NextFloat() < PatchDensity && !OnIsland(cell.X, cell.Y))
                        TryShard(tile, cell.X, cell.Y, WorldGen.genRand.NextBool(4) ? WorldGen.genRand.Next(tile.StyleCount) : style);
                }
            }
        }

        // Первая сторона, где есть ровная опора; -1 — расти не на чем
        private static int SideToGrow(int x, int y)
            => Array.FindIndex(QuartzShard_tile.Anchors, anchor => IsRock(Main.tile[x + anchor.X, y + anchor.Y]));

        private static void TryShard(QuartzShard_tile tile, int x, int y, int style)
        {
            int side = SideToGrow(x, y);
            if (side >= 0 && IsDry(x, y))
                GenTiles.SetFrame(x, y, tile.Type, style, side);
        }

        #endregion
    }
}
