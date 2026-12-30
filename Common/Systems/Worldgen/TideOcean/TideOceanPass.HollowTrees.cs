using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Utils;
using SoADev.Content.Tiles.Nature;
using SoADev.Content.Walls;

namespace SoADev.Common.Systems.TideOcean
{
    // Полые деревья Чёрного леса: ламинария, одеревеневшая за века. Стоят на дне ярусов, вершины обломаны,
    // сучья торчат в толщу. Ствол пуст: понизу дерево проплывают насквозь, внутри поднимаются до вершины и
    // выбираются в дупла. Это дорога наверх и место, где не достаёт свет змея, — больше внутри ничего нет.
    //
    // Ставятся прямо в мир, после сглаживания сетки: стенки в два тайла оно бы съело
    public partial class TideOceanPass
    {
        private const int MinTrees = 2, MaxTrees = 7;
        private const int TreeColumns = 260;           // столбцов всех ярусов на одно дерево
        private const int TreeTries = 400;
        private const int TreeGap = 48;                // между стволами
        private const int TreeMinHall = 36;
        private const float TreeLowest = 0.5f, TreeHighest = 0.8f;    // высота, доля просвета
        private const int TreeMaxHeight = 78, TreeMinHeight = 26;
        private const float TreeShorten = 0.8f;        // не влезает в полный рост — пробуем пониже
        private const float TreeFootHalf = 6.6f, TreeTopHalf = 4.4f;
        private const float TreeWall = 2.1f;
        private const int TreeFlareRows = 9;
        private const float TreeFlare = 5f;            // на столько ствол расходится у земли
        private const int TreeRootDepth = 7;           // корни достают до грунта, даже если он ниже
        private const int TreeJag = 7;                 // вершина обломана, кромка рваная
        private const int TreeFromGround = 7;          // от стольких строк над дном ствол должен стоять в чистой воде
        private const int DoorTop = 9;                 // в проход понизу помещается ход 5x5 (TideOceanPass.ForestPath)
        private const float ToeRows = 3.2f;            // от коры у земли остаются пальцы корней, через них переплывают
        private const int TreeFromSites = 10;
        private const int HollowStep = 13, HollowHeight = 5, HollowRim = 3;
        private const int MinBranches = 3, MaxBranches = 5;
        private const int MinBranchLength = 9, MaxBranchLength = 19;
        private const int TreeKelpGap = 2;

        private readonly record struct HollowTree(int Gx, int Level, int GroundGy, int Height, float Lean, int Seed);

        private readonly List<HollowTree> _trees = new();

        // По дереву на ярус — заранее: в тесном лесу раковины, корни и лагеря заняли бы всё ровное место
        private void PlanHollowTrees()
        {
            for (int level = FirstLevel; level < _levels; level++)
            {
                for (int tries = 0; tries < TreeTries; tries++)
                {
                    if (!TryPickTree(level, out int gx))
                        continue;
                    _forestSites.Add(new ForestSite { Tree = true, Level = level, Gx = gx, HalfWidth = (int)TreeFootHalf, Headroom = TreeFromGround + 2 });
                    break;
                }
            }
        }

        private int PlantHollowTrees()
        {
            _trees.Clear();
            foreach (ForestSite site in _forestSites)
            {
                if (site.Tree)
                    TryGrowTree(site.Gx, site.Level);
            }

            int columns = 0;
            for (int level = FirstLevel; level < _levels; level++)
                columns += LevelEndGx(level) - LevelStartGx(level);
            int wanted = Math.Clamp(columns / TreeColumns, MinTrees, MaxTrees);

            for (int tries = 0; tries < TreeTries && _trees.Count < wanted; tries++)
            {
                int level = WorldGen.genRand.Next(FirstLevel, _levels);
                if (TryPickTree(level, out int gx) && !_trees.Exists(other => other.Level == level && Math.Abs(other.Gx - gx) < TreeGap))
                    TryGrowTree(gx, level);
            }
            Log($"полых деревьев {_trees.Count}: {string.Join("; ", _trees.ConvertAll(tree => $"{_grid.ToWorldX(tree.Gx)},{_grid.ToWorldY(tree.GroundGy)} высотой {tree.Height}"))}");
            return _trees.Count;
        }

        private bool NearTree(int gx, int level)
            => _trees.Exists(tree => tree.Level == level && Math.Abs(tree.Gx - gx) <= TreeFootHalf + TreeKelpGap);

        private bool TryPickTree(int level, out int gx)
        {
            int from = LevelStartGx(level) + RootFromEnds, to = LevelEndGx(level) - RootFromEnds;
            gx = to > from ? WorldGen.genRand.Next(from, to) : 0;
            int half = (int)(TreeFootHalf + TreeFlare) + 2;
            return to > from && !NearForestSite(gx, level, TreeFromSites)
                && !(level < BottomLevel && NearDeckGap(gx, level, half + 4))
                && !(level == 0 && Math.Abs(gx - _forestEntryGx) < EntryClear + half)
                && !(level == BottomLevel && DellMask(gx) > RootDellMask)
                && LevelFloorGyAt(gx, level) - LevelRoofGyAt(gx, level) >= TreeMinHall;
        }

        private void TryGrowTree(int gx, int level)
        {
            if (!TryMeasureTree(gx, level, out HollowTree tree))
                return;
            GrowTree(tree);
            _trees.Add(tree);
        }

        private bool TryMeasureTree(int gx, int level, out HollowTree tree)
        {
            int groundGy = GroundGyAt(gx, level), hall = groundGy - LevelRoofGyAt(gx, level);
            int height = Math.Min((int)(hall * WorldGen.genRand.NextFloat(TreeLowest, TreeHighest)), TreeMaxHeight);
            tree = new HollowTree(gx, level, groundGy, height, WorldGen.genRand.NextFloat(-0.10f, 0.10f), WorldGen.genRand.Next(10000));
            while (tree.Height >= TreeMinHeight && !HasRoom(tree))
                tree = tree with { Height = (int)(tree.Height * TreeShorten) };
            return tree.Height >= TreeMinHeight;
        }

        private bool HasRoom(HollowTree tree)
        {
            for (int row = TreeFromGround; row <= tree.Height + 3; row++)
            {
                (float center, float half) = TrunkAt(tree, row);
                int gy = tree.GroundGy - 1 - row;
                for (int gx = (int)(center - half) - 2; gx <= center + half + 2; gx++)
                {
                    Tile tile = Main.tile[_grid.ToWorldX(gx), _grid.ToWorldY(gy)];
                    if (tile.HasTile || tile.LiquidAmount < 200)
                        return false;
                }
            }
            return true;
        }

        // Середина и полутолщина ствола в строке row над грунтом
        private static (float Center, float Half) TrunkAt(HollowTree tree, int row)
        {
            float t = row / (float)tree.Height;
            float bend = TideNoise.Signed(row * 0.045f, ChColumn + 171 + tree.Seed % 97, 2) * 4f * Math.Min(1f, row / 14f);
            float flare = row < TreeFlareRows ? TreeFlare * MathF.Pow(1f - row / (float)TreeFlareRows, 2f) : 0f;
            float knots = TideNoise.Signed(row * 0.21f, ChColumn + 173 + tree.Seed % 89, 2) * 0.9f;
            return (tree.Gx + tree.Lean * row + bend, TideNoise.Lerp(TreeFootHalf, TreeTopHalf, t) + flare + knots);
        }

        private void GrowTree(HollowTree tree)
        {
            ushort wood = (ushort)ModContent.TileType<Kelpwood_tile>(), wall = (ushort)ModContent.WallType<Kelpwood_wall>();
            for (int row = 0; row <= tree.Height; row++)
            {
                (float center, float half) = TrunkAt(tree, row);
                int gy = tree.GroundGy - 1 - row;
                for (int gx = (int)MathF.Floor(center - half); gx <= MathF.Ceiling(center + half); gx++)
                {
                    float off = Math.Abs(gx - center);
                    if (off > half || row > tree.Height - TideNoise.Fbm(gx * 0.5f, ChColumn + 177 + tree.Seed % 83, 2) * TreeJag)
                        continue;
                    // Расходится у земли только кора: полость остаётся ровной
                    bool bark = off > Math.Min(half, TreeFootHalf + 0.5f) - TreeWall;
                    int x = _grid.ToWorldX(gx), y = _grid.ToWorldY(gy);
                    bool toe = off > TreeFootHalf && row < ToeRows * (1f - (off - TreeFootHalf) / (TreeFlare + 1f));
                    if (bark && (toe || !IsDoor(tree, row, gx < center ? -1 : 1)))
                        GenTiles.PlaceSolid(x, y, wood);
                    else if (!Main.tile[x, y].HasTile)
                        GenTiles.Flood(x, y);
                    if (off < half - 1f)
                        GenTiles.SetWall(x, y, wall);
                    if (row == 0 && toe)
                        SinkRoot(x, y + 1, wood);
                }
            }
            RimHollows(tree, wood);
            GrowBranches(tree, wood);
        }

        private void SinkRoot(int x, int y, ushort wood)
        {
            for (int depth = 0; depth < TreeRootDepth && !WorldGen.SolidTile(x, y + depth); depth++)
                GenTiles.PlaceSolid(x, y + depth, wood);
        }

        // Понизу проход насквозь, выше — дупла то с одной стороны, то с другой
        private static bool IsDoor(HollowTree tree, int row, int side)
        {
            if (row < DoorTop)
                return true;
            int at = row - DoorTop - HollowStep / 2;
            if (at < 0 || row > tree.Height - TreeJag - 2)
                return false;
            int number = at / HollowStep;
            return at % HollowStep < HollowHeight && (number + tree.Seed) % 2 == (side > 0 ? 0 : 1);
        }

        // Под каждым дуплом снаружи губа: на неё встают
        private void RimHollows(HollowTree tree, ushort wood)
        {
            for (int row = DoorTop + 1; row < tree.Height; row++)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    if (IsDoor(tree, row - 1, side) || !IsDoor(tree, row, side))
                        continue;
                    (float center, float half) = TrunkAt(tree, row - 1);
                    for (int step = 0; step < HollowRim; step++)
                        GrowWood((int)MathF.Round(center + side * (half + step)), tree.GroundGy - row, wood);
                }
            }
        }

        private void GrowBranches(HollowTree tree, ushort wood)
        {
            int count = WorldGen.genRand.Next(MinBranches, MaxBranches + 1), side = WorldGen.genRand.NextBool() ? 1 : -1;
            for (int i = 0; i < count; i++, side = -side)
            {
                int row = (int)(tree.Height * TideNoise.Lerp(0.42f, 0.88f, (i + WorldGen.genRand.NextFloat(0.7f)) / count));
                (float center, float half) = TrunkAt(tree, row);
                float angle = WorldGen.genRand.NextFloat(0.25f, 0.85f);
                int length = (int)(WorldGen.genRand.Next(MinBranchLength, MaxBranchLength + 1) * TideNoise.Lerp(1f, 0.6f, row / (float)tree.Height));
                GrowBranch(center + side * (half - 1f), tree.GroundGy - 1 - row, side, angle, length, 2.6f, wood);
            }
        }

        // Сук утончается, загибается вверх и на середине раздваивается
        private void GrowBranch(float gx, float gy, int side, float angle, int length, float girth, ushort wood)
        {
            for (int step = 0; step < length; step++)
            {
                float t = step / (float)length, thick = Math.Max(1f, girth * (1f - t));
                for (float d = 0f; d < thick; d++)
                    GrowWood((int)MathF.Round(gx), (int)MathF.Round(gy + d), wood);
                if (girth > 2f && step == length / 2)
                    GrowBranch(gx, gy, side, angle - 0.75f, length / 2, 1.4f, wood);
                angle += WorldGen.genRand.NextFloat(-0.10f, 0.16f);
                gx += side * MathF.Cos(angle);
                gy -= MathF.Sin(angle);
            }
        }

        // Дерево растёт только в чистую воду: чужого не задевает
        private void GrowWood(int gx, int gy, ushort wood)
        {
            int x = _grid.ToWorldX(gx), y = _grid.ToWorldY(gy);
            if (GenTiles.InBounds(x, y) && !Main.tile[x, y].HasTile && Main.tile[x, y].LiquidAmount > 200)
                GenTiles.PlaceSolid(x, y, wood);
        }
    }
}
