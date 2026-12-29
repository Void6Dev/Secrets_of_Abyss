using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SoADev.Common.Systems.TideOcean
{
    // Что осталось от прежней суши на месте моря и пляжа. Биом шире ванильного океана, и под воду
    // уходит кусок леса или джунглей. Живое дерево перенос сетки в мир намеренно не трогает
    // (TideGrid.Blit): крона дерева с суши нависает над пляжем целой. Но деревья, росшие там,
    // где теперь море, тоже оставались — ствол в сотню тайлов посреди воды. Здесь они убираются
    // целиком, а выше сетки снимается и всё прочее: макушки холмов и обычных деревьев
    public partial class TideOceanPass
    {
        private const int TreeScanInland = 200;     // настолько за линию берега тянется сросшаяся рощица
        private const int TreeScanHeight = 300;     // выше этого над водой живых деревьев не бывает
        private const int TreeGroundWindow = 12;    // полуширина окна для высоты земли: под самим стволом её не видно
        private const int TreeTrunkGap = 3;         // пустых столбцов внутри одного ствола
        private const int AboveGridScanHeight = 200;
        private const byte TreeAtSea = 1, TreeInland = 2;

        private void ClearDrownedLand()
        {
            int treeTiles = ClearSeaTrees();
            int aboveTiles = ClearAboveGrid();
            Log($"старая суша над морем: живых деревьев снято {treeTiles} клеток, выше сетки {aboveTiles}");
        }

        // Дерево убирается, если его ствол стоит в море или на пляже, вместе со всеми, чьи кроны
        // с ним срослись: разрезанная пополам крона хуже, чем просека у пляжа
        private int ClearSeaTrees()
        {
            int width = _shoreGx + TreeScanInland + 1;
            int top = Math.Max(20, _waterTopY - TreeScanHeight);
            int[] ground = TreeGroundLine(width);
            int height = 0;
            foreach (int y in ground)
                height = Math.Max(height, y - top);
            if (height <= 0)
                return 0;

            bool IsTree(int gx, int y)
            {
                int x = _grid.ToWorldX(gx);
                return x >= 12 && x < Main.maxTilesX - 12 && y < ground[gx] && TideGrid.IsLivingTree(Main.tile[x, y]);
            }

            var owner = new byte[width * height];
            var trunks = new List<(int From, int To, bool AtSea)>();
            for (int gx = 0; gx < width; gx++)
            {
                if (!IsTree(gx, ground[gx] - 1))
                    continue;

                int last = gx;
                for (int next = gx + 1; next < width && next <= last + TreeTrunkGap; next++)
                    if (IsTree(next, ground[next] - 1))
                        last = next;
                trunks.Add((gx, last, (gx + last) / 2 <= _shoreGx));
                gx = last;
            }

            // Морские стволы заливаются первыми и забирают всё, с чем связаны над землёй
            foreach (bool atSea in new[] { true, false })
                foreach (var trunk in trunks)
                    if (trunk.AtSea == atSea)
                        for (int gx = trunk.From; gx <= trunk.To; gx++)
                            Claim(gx, ground[gx] - 1, atSea ? TreeAtSea : TreeInland);

            void Claim(int fromGx, int fromY, byte side)
            {
                var stack = new Stack<Point>();
                stack.Push(new Point(fromGx, fromY));
                while (stack.Count > 0)
                {
                    Point cell = stack.Pop();
                    if (cell.X < 0 || cell.X >= width || cell.Y < top || cell.Y >= top + height)
                        continue;
                    int index = (cell.Y - top) * width + cell.X;
                    if (owner[index] != 0 || !IsTree(cell.X, cell.Y))
                        continue;

                    owner[index] = side;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                            stack.Push(new Point(cell.X + dx, cell.Y + dy));
                }
            }

            // Клок листвы, висящий отдельно, уходит с ближайшим стволом
            byte LooseSide(int fromGx)
            {
                byte best = fromGx <= _shoreGx ? TreeAtSea : TreeInland;
                int bestDistance = int.MaxValue;
                foreach (var trunk in trunks)
                {
                    int middle = (trunk.From + trunk.To) / 2;
                    if (Math.Abs(middle - fromGx) >= bestDistance)
                        continue;
                    bestDistance = Math.Abs(middle - fromGx);
                    best = Math.Max(owner[(ground[trunk.From] - 1 - top) * width + trunk.From], (byte)1);
                }
                return best;
            }

            int removed = 0;
            for (int gx = 0; gx < width; gx++)
            {
                for (int y = top; y < ground[gx]; y++)
                {
                    if (!IsTree(gx, y))
                        continue;

                    byte side = owner[(y - top) * width + gx];
                    if (side == 0)
                        side = LooseSide(gx);
                    if (side == TreeInland)
                        continue;

                    int x = _grid.ToWorldX(gx);
                    EraseCell(x, y);
                    ClearRestingObjects(x, y - 1);
                    ClearHangingVines(x, y + 1);
                    removed++;
                }

                // Комель и корни сидели в старой земле, а на её месте теперь небо над водой
                for (int y = ground[gx]; gx <= _shoreGx && y < _waterTopY; y++)
                {
                    int x = _grid.ToWorldX(gx);
                    if (x < 12 || x >= Main.maxTilesX - 12 || !TideGrid.IsLivingTree(Main.tile[x, y]))
                        continue;
                    EraseCell(x, y);
                    removed++;
                }
            }
            return removed;
        }

        // Высота земли в столбце. Под стволом поиск проваливается в его полую середину, поэтому
        // ниже середины соседних высот земля не опускается
        private int[] TreeGroundLine(int width)
        {
            var raw = new int[width + TreeGroundWindow];
            for (int gx = 0; gx < raw.Length; gx++)
            {
                int x = _grid.ToWorldX(gx);
                int y = x < 12 || x >= Main.maxTilesX - 12 ? -1 : FindSurface(x, _topY);
                raw[gx] = y < 0 ? _waterTopY : y;
            }

            var line = new int[width];
            var window = new List<int>(TreeGroundWindow * 2 + 1);
            for (int gx = 0; gx < width; gx++)
            {
                window.Clear();
                for (int k = Math.Max(0, gx - TreeGroundWindow); k < Math.Min(raw.Length, gx + TreeGroundWindow + 1); k++)
                    window.Add(raw[k]);
                window.Sort();
                line[gx] = Math.Min(raw[gx], window[window.Count / 2]);
            }
            return line;
        }

        // Сетка начинается в SurfaceHeadroom тайлах над водой. Холм или дерево выше неё перенос
        // не стирал, и их верхушки висели бы в небе. Снимается только то, что растёт из верхнего
        // ряда сетки: парящие острова с ним не связаны
        private int ClearAboveGrid()
        {
            int top = Math.Max(30, _topY - AboveGridScanHeight);
            var stack = new Stack<Point>();
            for (int gx = 0; gx <= _shoreGx; gx++)
                stack.Push(new Point(gx, _topY - 1));

            int removed = 0;
            while (stack.Count > 0)
            {
                Point cell = stack.Pop();
                int x = _grid.ToWorldX(cell.X);
                if (cell.X < 0 || cell.X > _shoreGx || cell.Y < top || cell.Y >= _topY || x < 12 || x >= Main.maxTilesX - 12)
                    continue;

                Tile tile = Main.tile[x, cell.Y];
                if (!tile.HasTile && tile.WallType == WallID.None || TideGrid.IsLivingTree(tile)
                    || tile.TileType is TileID.Cloud or TileID.RainCloud or TileID.SnowCloud or TileID.Sunplate)
                    continue;

                EraseCell(x, cell.Y);
                removed++;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        stack.Push(new Point(cell.X + dx, cell.Y + dy));
            }
            return removed;
        }

        private static void EraseCell(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            tile.HasTile = false;
            tile.Slope = SlopeType.Solid;
            tile.IsHalfBlock = false;
            tile.WallType = WallID.None;
            tile.LiquidAmount = 0;
        }

        // Гнёзда и прочее, что стояло на кроне
        private static void ClearRestingObjects(int x, int y)
        {
            while (y > 20 && Main.tile[x, y].HasTile && !Main.tileSolid[Main.tile[x, y].TileType])
                EraseCell(x, y--);
        }

        private static void ClearHangingVines(int x, int y)
        {
            while (y < Main.maxTilesY - 20 && Main.tile[x, y].HasTile && TileID.Sets.IsVine[Main.tile[x, y].TileType])
                EraseCell(x, y++);
        }
    }
}
