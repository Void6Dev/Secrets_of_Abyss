using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SoADev.Common.Utils
{
    // Низкоуровневые операции по тайлам для генпассов. Вынесены отдельно, потому что
    // одни и те же четыре строки с проверкой границ мира нужны и деревне, и арке,
    // и озеру в джунглях: расходиться они не должны
    public static class GenTiles
    {
        // Ближе к краю мира генерировать нечего: там ванильная рамка
        public const int WorldEdgeMargin = 12;

        public static bool InBounds(int x, int y)
            => x >= WorldEdgeMargin && y >= WorldEdgeMargin
               && x < Main.maxTilesX - WorldEdgeMargin && y < Main.maxTilesY - WorldEdgeMargin;

        public static void PlaceSolid(int x, int y, ushort type)
        {
            if (!InBounds(x, y))
                return;

            Tile tile = Main.tile[x, y];
            tile.ResetToType(type);
            tile.LiquidAmount = 0;
        }

        // Клетка многотайла с кадром, проставленным руками: WorldGen.PlaceObject не годится там, где
        // под предметом нет опоры или он стоит в воде. Жидкость в клетке не трогаем
        public static void SetFrame(int x, int y, ushort type, int column, int row)
        {
            if (!InBounds(x, y))
                return;

            const int FrameStep = 18;
            Tile tile = Main.tile[x, y];
            tile.HasTile = true;
            tile.TileType = type;
            tile.Slope = SlopeType.Solid;
            tile.IsHalfBlock = false;
            tile.TileFrameX = (short)(column * FrameStep);
            tile.TileFrameY = (short)(row * FrameStep);
        }

        // Пустой тайл. Стену ставим только если попросили: у хижин она своя,
        // а под водой стена читается как грязное пятно
        public static void Clear(int x, int y, ushort wallType = 0)
        {
            if (!InBounds(x, y))
                return;

            Tile tile = Main.tile[x, y];
            tile.HasTile = false;
            tile.LiquidAmount = 0;
            if (wallType != 0)
                tile.WallType = wallType;
        }

        // Только фон, тайл не трогаем: стена не мешает ни плыть, ни идти
        public static void SetWall(int x, int y, ushort wallType)
        {
            if (!InBounds(x, y))
                return;

            Main.tile[x, y].WallType = wallType;
        }

        // Тайл под водой: и убрать породу, и залить, иначе в толще остаётся воздушный карман
        public static void Flood(int x, int y, int liquidType = LiquidID.Water)
        {
            if (!InBounds(x, y))
                return;

            Tile tile = Main.tile[x, y];
            tile.HasTile = false;
            tile.LiquidType = liquidType;
            tile.LiquidAmount = 255;
        }

        public static bool IsNaturalRock(ushort type) => type switch
        {
            TileID.Dirt or TileID.Stone or TileID.Mud or TileID.ClayBlock or TileID.Silt
                or TileID.Slush or TileID.SnowBlock or TileID.IceBlock => true,
            _ => IsSandFamily(type)
        };

        public static bool IsSandFamily(ushort type)
            => type is TileID.Sand or TileID.HardenedSand or TileID.Sandstone;

        // Чем заменить сыпучую породу в стенке: сама она упала бы при первом касании и вскрыла её.
        // Песок меняем не на камень (в песчаном берегу появлялись серые плиты), а на затвердевший:
        // он держится сам и выглядит как песок. Трава в толще не живёт
        public static ushort StableRock(ushort type) => type switch
        {
            TileID.Sand => TileID.HardenedSand,
            TileID.Ebonsand => TileID.CorruptHardenedSand,
            TileID.Crimsand => TileID.CrimsonHardenedSand,
            TileID.Pearlsand => TileID.HallowHardenedSand,
            TileID.Grass or TileID.CorruptGrass or TileID.CrimsonGrass or TileID.HallowedGrass => TileID.Dirt,
            TileID.JungleGrass or TileID.MushroomGrass => TileID.Mud,
            TileID.Silt or TileID.Slush => TileID.Stone,
            _ => type
        };

        // Чем подсыпать землю, на поверхности которой лежит surface: порода и её верхний ряд
        public static (ushort Body, ushort Top) SoilUnder(ushort surface) => surface switch
        {
            TileID.CorruptGrass or TileID.CrimsonGrass or TileID.HallowedGrass => (TileID.Dirt, surface),
            TileID.JungleGrass or TileID.Mud => (TileID.Mud, TileID.JungleGrass),
            TileID.MushroomGrass => (TileID.Mud, TileID.MushroomGrass),
            TileID.Sand or TileID.Ebonsand or TileID.Crimsand or TileID.Pearlsand => (surface, surface),
            TileID.SnowBlock or TileID.IceBlock => (TileID.SnowBlock, TileID.SnowBlock),
            _ => (TileID.Dirt, TileID.Grass)
        };

        // Порода внутри рамки, не связанная с породой на её границе, — обломок, висящий в воде: заливаем.
        // keep — клетки, которые трогать нельзя (чужая постройка)
        public static void FloodFloating(Rectangle area, Func<int, int, bool> keep)
        {
            var held = new HashSet<Point>();
            var queue = new Queue<Point>();
            void Hold(int x, int y)
            {
                if (area.Contains(x, y) && IsSolid(x, y) && held.Add(new Point(x, y)))
                    queue.Enqueue(new Point(x, y));
            }

            for (int x = area.Left; x < area.Right; x++)
            {
                Hold(x, area.Top);
                Hold(x, area.Bottom - 1);
            }
            for (int y = area.Top; y < area.Bottom; y++)
            {
                Hold(area.Left, y);
                Hold(area.Right - 1, y);
            }
            while (queue.Count > 0)
            {
                Point p = queue.Dequeue();
                Hold(p.X - 1, p.Y);
                Hold(p.X + 1, p.Y);
                Hold(p.X, p.Y - 1);
                Hold(p.X, p.Y + 1);
            }

            for (int x = area.Left; x < area.Right; x++)
            {
                for (int y = area.Top; y < area.Bottom; y++)
                {
                    if (IsSolid(x, y) && !held.Contains(new Point(x, y)) && !keep(x, y))
                        Flood(x, y);
                }
            }
        }

        // Пустота выше этой считается небом. Запас щедрый: даже большая пещера
        // под джунглями ниже, а парящий остров отсекается по облакам
        private const int MaxCaveGap = 80;

        // Верхний твёрдый тайл настоящей земли. Ищется снизу вверх намеренно:
        // поиск сверху вниз цепляет парящие острова, и столбец под островом
        // отдаёт высоту на две сотни тайлов выше соседей
        public static int FindGroundTop(int x)
        {
            if (x < WorldEdgeMargin || x >= Main.maxTilesX - WorldEdgeMargin)
                return -1;

            // Ниже линии поверхности земля сплошная; если попали в приповерхностную
            // пещеру, опускаемся до первого твёрдого тайла
            int probeY = (int)Main.worldSurface + 20;
            int limit = Math.Min(Main.maxTilesY - 200, probeY + 160);
            while (probeY < limit && !IsSolid(x, probeY))
                probeY++;

            if (!IsSolid(x, probeY))
                return -1;

            // Вверх сквозь породу и пещеры. Раньше подъём останавливался на первой
            // пустоте, и полом пещеры под джунглями считался «поверхностью» —
            // озеро с деревней уходили под землю. Теперь пустоту перешагиваем,
            // пока она не длиннее пещеры; длиннее — значит, над нами уже небо
            int topY = probeY;
            int y = probeY - 1;
            int gap = 0;
            while (y > 60 && gap <= MaxCaveGap)
            {
                if (!IsSolid(x, y))
                {
                    gap++;
                }
                else
                {
                    // Облака и солнечная плита — это остров, а не земля
                    if (IsSkyIslandBlock(Main.tile[x, y].TileType))
                        break;

                    topY = y;
                    gap = 0;
                }
                y--;
            }

            return topY;
        }

        public static bool IsSkyIslandBlock(ushort type)
            => type == TileID.Cloud || type == TileID.RainCloud || type == TileID.SnowCloud
               || type == TileID.Sunplate;

        public static bool IsSolid(int x, int y)
        {
            if (!InBounds(x, y))
                return false;

            Tile tile = Main.tile[x, y];
            return tile.HasTile && Main.tileSolid[tile.TileType];
        }

        // Y первого твёрдого тайла минус один, то есть уровень, на который можно встать
        public static int FindFloor(int x, int fromY, int scanBottom)
        {
            if (x < WorldEdgeMargin || x >= Main.maxTilesX - WorldEdgeMargin)
                return -1;

            for (int y = Math.Max(20, fromY); y < scanBottom; y++)
            {
                Tile tile = Main.tile[x, y];
                if (tile.HasTile && Main.tileSolid[tile.TileType])
                    return y - 1;
            }
            return -1;
        }
    }
}
