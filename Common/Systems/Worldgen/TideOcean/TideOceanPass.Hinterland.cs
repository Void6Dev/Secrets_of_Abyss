using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Utils;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Systems.TideOcean
{
    // Стык пляжа с сушей, когда суша ниже моря. Пляж не может опуститься ниже зеркала
    // воды (BlendBeachIntoLand держит бортик), а ванильная суша у джунглей бывает на
    // десятки тайлов ниже океана — и на краю биома вставала отвесная стена. Здесь от
    // кромки пляжа в сторону суши насыпается пологий склон той же породы, что у соседей,
    // пока он не встретит настоящую поверхность. Если суша выше пляжа, ничего не делаем:
    // подъём к ней уже сделан внутри биома
    public partial class TideOceanPass
    {
        private const int HinterlandMaxReach = 260;          // дальше насыпь не тянем
        private const float HinterlandSearchSlope = 0.3f;    // средний спуск насыпи, тайлов на столбец
        private const int HinterlandSandReach = 18;          // столбцов, где насыпь ещё песок пляжа
        private const float HinterlandWave = 3f;             // волна поверхности, тайлов
        private const int HinterlandWallDepth = 6;           // ниже стольких тайлов от верха — задник
        private const int HinterlandRockDepth = 5;           // ниже — вкрапления камня, как в ванильной земле
        private const int HinterlandTreeGapMin = 6;
        private const int HinterlandTreeGapMax = 13;
        private const int HinterlandMaterialSpan = 8;        // столбцов суши, по которым выбирается порода

        private void RaiseHinterland()
        {
            int shoreX = _grid.ToWorldX(_shoreGx);
            int startY = LandSurfaceY(shoreX, _topY);
            if (startY < 0)
                return;

            int scanFrom = Math.Max(30, startY - 40);
            var landY = new int[HinterlandMaxReach + HinterlandMaterialSpan + 1];
            int meet = -1;
            int reach = 0;

            for (int k = 1; k <= HinterlandMaxReach; k++)
            {
                int x = shoreX + k * _dir;
                if (x < 20 || x >= Main.maxTilesX - 20)
                    break;

                int y = LandSurfaceY(x, scanFrom);
                if (y < 0)
                    break;

                landY[k] = y;
                reach = k;

                // Суша поднялась до линии спуска — тут насыпь и кончается
                if (y <= startY + k * HinterlandSearchSlope + 1)
                {
                    meet = k;
                    break;
                }

                // Постройку (дом, сундук) не засыпаем: насыпь кончается перед ней
                if (HasBuiltTile(x, scanFrom, y))
                {
                    meet = k;
                    break;
                }
            }

            if (meet == -1)
                meet = reach;
            if (meet <= 2)
                return;

            int endY = landY[meet];
            (ushort body, ushort top) = PickLandMaterial(shoreX, meet, scanFrom);
            ushort tidesandType = (ushort)ModContent.TileType<Tidesand_tile>();

            int filled = 0, minTop = int.MaxValue, maxBottom = 0;
            var tops = new int[meet];
            for (int k = 1; k < meet; k++)
            {
                int x = shoreX + k * _dir;
                float t = k / (float)meet;
                float wave = TideNoise.Signed(x * 0.035f, ChDetail + 211, 3) * HinterlandWave * MathF.Sin(MathF.PI * t);
                int surface = (int)MathF.Round(TideNoise.Lerp(startY, endY, TideNoise.SmoothStep(0f, 1f, t)) + wave);
                tops[k] = surface;
                if (landY[k] <= surface)
                    continue;

                ClearGrowth(x, Math.Max(20, surface - 40), landY[k]);

                // У пляжа насыпь ещё песчаная, дальше пятнами переходит в землю суши
                float sandShare = 1f - TideNoise.SmoothStep(0f, HinterlandSandReach, k);
                for (int y = surface; y < landY[k]; y++)
                {
                    bool sand = TideNoise.Fbm(x * 0.09f, y * 0.09f, ChDetail + 223, 2) < sandShare;
                    int depth = y - surface;
                    ushort type = sand ? tidesandType : (depth == 0 ? top : body);
                    if (!sand && body == TileID.Dirt && depth >= HinterlandRockDepth
                        && TideNoise.Fbm(x * 0.07f, y * 0.07f, ChDetail + 229, 3) > 0.68f)
                        type = TileID.Stone;

                    // Сплошное не трогаем: ствол живого дерева остаётся стоять в насыпи
                    Tile tile = Main.tile[x, y];
                    if (tile.HasTile && Main.tileSolid[tile.TileType])
                        continue;
                    tile.ResetToType(type);
                    tile.LiquidAmount = 0;
                    if (!sand && depth >= HinterlandWallDepth && tile.WallType == WallID.None)
                        tile.WallType = body == TileID.Mud ? WallID.MudUnsafe : body == TileID.Dirt ? WallID.DirtUnsafe : WallID.None;
                }

                // Старая трава оказалась под насыпью — без воздуха она не живёт
                Tile buried = Main.tile[x, landY[k]];
                if (buried.TileType is TileID.Grass or TileID.CorruptGrass or TileID.CrimsonGrass or TileID.HallowedGrass)
                    buried.TileType = TileID.Dirt;
                else if (buried.TileType is TileID.JungleGrass or TileID.MushroomGrass)
                    buried.TileType = TileID.Mud;

                filled++;
                minTop = Math.Min(minTop, surface);
                maxBottom = Math.Max(maxBottom, landY[k]);
            }

            if (filled == 0)
                return;

            int fromX = Math.Min(shoreX, shoreX + meet * _dir);
            int toX = Math.Max(shoreX, shoreX + meet * _dir);
            SmoothHinterlandSurface(shoreX, meet, tops, landY);
            DressHinterland(shoreX, meet, tops, landY);
            WorldGen.RangeFrame(fromX - 2, minTop - 45, toX + 2, maxBottom + 2);

            Log($"насыпь к суше: {filled} столбцов от x={shoreX} (пляж y={startY}) до суши на y={endY}, "
                + $"порода {body}/{top}");
        }

        // Верх суши: тот же поиск земли, что и для свода биома (FindSurface)
        private static int LandSurfaceY(int x, int fromY) => FindSurface(x, fromY);

        // Над поверхностью в столбце стоит то, что поставил не рельеф: сундук, дверь, мебель,
        // платформа. Всё прочее несплошное (деревья, трава, брёвна, кучки камней) — декор,
        // его насыпь убирает
        private static bool HasBuiltTile(int x, int fromY, int toY)
        {
            for (int y = fromY; y < toY; y++)
            {
                Tile tile = Main.tile[x, y];
                if (tile.HasTile && IsBuilt(tile.TileType))
                    return true;
            }
            return false;
        }

        private static bool IsBuilt(ushort type)
            => Main.tileContainer[type] || Main.tileSolidTop[type] || Main.tileTable[type]
               || Array.IndexOf(TileID.Sets.RoomNeeds.CountsAsChair, (int)type) >= 0
               || Array.IndexOf(TileID.Sets.RoomNeeds.CountsAsDoor, (int)type) >= 0
               || Array.IndexOf(TileID.Sets.RoomNeeds.CountsAsTorch, (int)type) >= 0;

        private static bool IsGrowth(ushort type) => !Main.tileSolid[type] && !IsBuilt(type);

        // Деревья, трава и цветы под насыпью убираются целиком: дерево по пояс в земле
        // с кроной над склоном выглядит хуже голого склона. Вырубка идёт по связной
        // области того же типа, поэтому уходят и ветки, и корни, и крона
        private static void ClearGrowth(int x, int fromY, int toY)
        {
            for (int y = fromY; y < toY; y++)
            {
                Tile tile = Main.tile[x, y];
                if (tile.HasTile && IsGrowth(tile.TileType))
                    RemoveConnected(x, y, tile.TileType);
            }
        }

        private static void RemoveConnected(int x, int y, ushort type)
        {
            var stack = new Stack<Point>();
            stack.Push(new Point(x, y));
            int budget = 600;
            while (stack.Count > 0 && budget-- > 0)
            {
                Point p = stack.Pop();
                if (p.X < 20 || p.X >= Main.maxTilesX - 20 || p.Y < 20 || p.Y >= Main.maxTilesY - 20)
                    continue;

                Tile tile = Main.tile[p.X, p.Y];
                if (!tile.HasTile || tile.TileType != type)
                    continue;

                tile.HasTile = false;
                stack.Push(new Point(p.X + 1, p.Y));
                stack.Push(new Point(p.X - 1, p.Y));
                stack.Push(new Point(p.X, p.Y + 1));
                stack.Push(new Point(p.X, p.Y - 1));
            }
        }

        // Порода насыпи — та, что лежит на поверхности суши сразу за местом встречи:
        // у леса земля с травой, у джунглей грязь, у пустыни песок
        private (ushort Body, ushort Top) PickLandMaterial(int shoreX, int meet, int scanFrom)
        {
            var counts = new Dictionary<ushort, int>();
            for (int k = meet; k < meet + HinterlandMaterialSpan; k++)
            {
                int x = shoreX + k * _dir;
                if (x < 20 || x >= Main.maxTilesX - 20)
                    break;

                int y = LandSurfaceY(x, scanFrom);
                if (y < 0)
                    continue;

                ushort type = Main.tile[x, y].TileType;
                counts[type] = counts.GetValueOrDefault(type) + 1;
            }

            ushort surface = TileID.Grass;
            int best = 0;
            foreach ((ushort type, int count) in counts)
            {
                if (count > best)
                {
                    best = count;
                    surface = type;
                }
            }

            return surface switch
            {
                TileID.CorruptGrass or TileID.CrimsonGrass or TileID.HallowedGrass => (TileID.Dirt, surface),
                TileID.JungleGrass or TileID.Mud => (TileID.Mud, TileID.JungleGrass),
                TileID.MushroomGrass => (TileID.Mud, TileID.MushroomGrass),
                TileID.Sand or TileID.Ebonsand or TileID.Crimsand or TileID.Pearlsand => (surface, surface),
                TileID.SnowBlock or TileID.IceBlock => (TileID.SnowBlock, TileID.SnowBlock),
                _ => (TileID.Dirt, TileID.Grass)
            };
        }

        // Ступеньки склона скашиваются, как это делает ванильный проход Smooth World
        private void SmoothHinterlandSurface(int shoreX, int meet, int[] tops, int[] landY)
        {
            for (int k = 1; k <= meet; k++)
            {
                int x = shoreX + k * _dir;
                int y = k < meet && landY[k] > tops[k] ? tops[k] : landY[k];
                Tile.SmoothSlope(x, y, applyToNeighbors: false);
            }
        }

        // Трава, цветы и редкие деревья на новом склоне — иначе он читается голой заплаткой
        private void DressHinterland(int shoreX, int meet, int[] tops, int[] landY)
        {
            int nextTree = WorldGen.genRand.Next(HinterlandSandReach, HinterlandSandReach + HinterlandTreeGapMax);
            for (int k = 1; k < meet; k++)
            {
                if (landY[k] <= tops[k])
                    continue;

                int x = shoreX + k * _dir;
                int y = tops[k];
                Tile ground = Main.tile[x, y];
                if (!ground.HasTile || ground.Slope != SlopeType.Solid || ground.IsHalfBlock)
                    continue;

                if (k >= nextTree && WorldGen.GrowTree(x, y))
                {
                    nextTree = k + WorldGen.genRand.Next(HinterlandTreeGapMin, HinterlandTreeGapMax + 1);
                    continue;
                }

                ushort plant = ground.TileType switch
                {
                    TileID.Grass => TileID.Plants,
                    TileID.CorruptGrass => TileID.CorruptPlants,
                    TileID.CrimsonGrass => TileID.CrimsonPlants,
                    TileID.HallowedGrass => TileID.HallowedPlants,
                    TileID.JungleGrass => TileID.JunglePlants,
                    TileID.MushroomGrass => TileID.MushroomPlants,
                    _ => (ushort)0
                };
                if (plant != 0 && !Main.tile[x, y - 1].HasTile && WorldGen.genRand.NextBool(3, 5))
                    WorldGen.PlaceTile(x, y - 1, plant, mute: true);
            }
        }
    }
}
