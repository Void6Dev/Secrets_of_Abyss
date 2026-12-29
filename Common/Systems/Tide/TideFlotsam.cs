using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Biomes;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Systems.Tide
{
    // Что море оставляет на Ничьём берегу: к каждому рассвету на песке у воды появляется
    // несколько находок (Flotsam_tile), после дождливой ночи больше. Потолок не даёт завалить
    // пляж, если его никто не обходит. Работает и в старых мирах. Всё на сервере
    public class TideFlotsam : ModSystem
    {
        private const int StartFinds = 8;
        private const int CalmMin = 3, CalmMax = 5, StormExtra = 4;
        private const int MaxOnBeach = 14;
        private const int StripTiles = 110;             // дальше от воды море не достаёт
        private const int MinGap = 4;                   // находки не липнут друг к другу
        private const int ScanUp = 50, ScanDown = 30, ScanInland = 260;
        private const int AwakeSightTiles = 64;         // на глазах у того, кто не спит, ничего не появляется

        private static bool _wasDay, _stormy;

        public override void OnWorldLoad()
        {
            _wasDay = Main.dayTime;
            _stormy = false;
        }

        public override void PostWorldGen() => Wash(StartFinds);

        public override void PostUpdateWorld()
        {
            if (!Main.dayTime && Main.raining || TideStorm.Active)
                _stormy = true;

            if (Main.dayTime && !_wasDay)
            {
                Wash(Main.rand.Next(CalmMin, CalmMax + 1) + (_stormy ? StormExtra : 0));
                _stormy = false;
            }
            _wasDay = Main.dayTime;
        }

        // Выложить до count находок; возвращает, сколько легло
        internal static int Wash(int count)
        {
            if (!NobodysShoreWorldData.HasBounds)
                return 0;

            List<(int X, int Y)> sand = DrySand(out List<int> taken);
            count = Math.Min(count, MaxOnBeach - taken.Count);
            int type = ModContent.TileType<Flotsam_tile>(), placed = 0;

            for (int attempt = 0; attempt < 120 && placed < count && sand.Count > 0; attempt++)
            {
                // Ближе к воде — гуще
                (int x, int y) = sand[(int)(sand.Count * MathF.Pow(Main.rand.NextFloat(), 1.6f))];
                if (taken.Exists(other => Math.Abs(other - x) < MinGap) || Watched(x, y))
                    continue;
                if (!WorldGen.PlaceObject(x, y - 1, type, true, Main.rand.Next(Flotsam_tile.StyleCount)))
                    continue;

                taken.Add(x);
                placed++;
                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendTileSquare(-1, x, y - 1);
            }
            return placed;
        }

        // Открытый сухой песок от кромки воды вглубь суши, по порядку; taken — столбцы, где находка уже лежит
        internal static List<(int X, int Y)> DrySand(out List<int> taken)
        {
            var sand = new List<(int, int)>();
            taken = new List<int>();
            int tidesand = ModContent.TileType<Tidesand_tile>(), flotsam = ModContent.TileType<Flotsam_tile>();
            int first = -1;

            for (int offset = 0; offset < NobodysShoreWorldData.ZoneWidth[0] + ScanInland; offset++)
            {
                int x = NobodysShoreWorldData.EdgeX + NobodysShoreWorldData.InlandDir * offset;
                if (!WorldGen.InWorld(x, NobodysShoreWorldData.WaterTopY, 60) || first >= 0 && offset - first > StripTiles)
                    continue;

                for (int y = NobodysShoreWorldData.WaterTopY - ScanUp; y < NobodysShoreWorldData.WaterTopY + ScanDown; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.LiquidAmount > 0)
                        break;
                    if (tile.HasTile && tile.TileType == flotsam)
                        taken.Add(x);
                    if (!tile.HasUnactuatedTile || !Main.tileSolid[tile.TileType])
                        continue;

                    if (tile.TileType == tidesand && !tile.IsHalfBlock && tile.Slope == SlopeType.Solid)
                    {
                        if (first < 0)
                            first = offset;
                        if (!Main.tile[x, y - 1].HasTile && Main.tile[x, y - 1].WallType == WallID.None)
                            sand.Add((x, y));
                    }
                    break;
                }
            }
            return sand;
        }

        private static bool Watched(int x, int y)
        {
            if (WorldGen.gen)
                return false;
            foreach (Player player in Main.ActivePlayers)
            {
                if (!player.sleeping.isSleeping && Math.Abs(player.Center.X / 16f - x) < AwakeSightTiles && Math.Abs(player.Center.Y / 16f - y) < AwakeSightTiles)
                    return true;
            }
            return false;
        }
    }
}
