using Microsoft.Xna.Framework;
using Terraria;
using Terraria.IO;
using Terraria.ModLoader;
using Terraria.ObjectData;
using Terraria.WorldBuilding;
using SoADev.Common.Utils;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Systems.TideOcean
{
    // Посадка кораллов: какой вид вырастет в точке дна
    public static class ReefDecor
    {
        private const float FanShare = 0.16f;
        private const float PipeShare = 0.22f;
        private const float BrainShare = 0.20f;
        private static readonly int[] LargeShifts = { 0, 1, -1, 2, -2, 3, -3 };

        // groundY — клетка воды сразу над дном
        public static void PlaceCoral(int x, int groundY)
        {
            float roll = WorldGen.genRand.NextFloat();
            int large = roll < FanShare ? ModContent.TileType<FanCoral_tile>()
                : roll < FanShare + PipeShare ? ModContent.TileType<PipeCoral_tile>()
                : roll < FanShare + PipeShare + BrainShare ? ModContent.TileType<BrainCoral_tile>()
                : -1;

            // Крупному нужна ровная полка в два-три тайла, а дно бугристое: ищем её рядом.
            // Не нашлась — растёт обычный теневой
            if (large != -1)
                foreach (int shift in LargeShifts)
                    if (WorldGen.PlaceObject(x + shift, groundY, large, true, WorldGen.genRand.Next(2)))
                        return;

            WorldGen.PlaceObject(x, groundY, ModContent.TileType<ShadowCoral_tile>(), true, WorldGen.genRand.Next(3));
        }
    }

    // Галеон, устье камеры с мерцанием и арка правят дно уже после посадки: срезают часть коралла
    // или грунт под ним и под ламинарией. Сами такие остатки не исчезнут, пока их не тронут, поэтому
    // убираем их в конце
    public class ReefCleanupPass : GenPass
    {
        public ReefCleanupPass(string name, float loadWeight) : base(name, loadWeight)
        {
        }

        protected override void ApplyPass(GenerationProgress progress, GameConfiguration configuration)
        {
            int removed = 0;
            for (int x = 10; x < Main.maxTilesX - 10; x++)
                for (int y = 10; y < Main.maxTilesY - 10; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (!tile.HasTile || ModContent.GetModTile(tile.TileType) is not CoralTile || IsWhole(x, y))
                        continue;

                    tile.HasTile = false;
                    removed++;
                }

            int kelp = Tidekelp_tile.ClearUprooted(new Rectangle(10, 10, Main.maxTilesX - 20, Main.maxTilesY - 20));
            SoALog.Info("Reef", $"убрано обрезанных клеток коралла: {removed}, ламинарии без грунта: {kelp}");
        }

        private static bool IsWhole(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            TileObjectData data = TileObjectData.GetTileData(tile);
            int cellX = tile.TileFrameX / 18 % data.Width;
            int cellY = tile.TileFrameY / 18;
            int left = x - cellX, top = y - cellY;
            int styleX = tile.TileFrameX - cellX * 18;

            for (int dx = 0; dx < data.Width; dx++)
            {
                for (int dy = 0; dy < data.Height; dy++)
                {
                    Tile cell = Main.tile[left + dx, top + dy];
                    if (!cell.HasTile || cell.TileType != tile.TileType
                        || cell.TileFrameX != styleX + dx * 18 || cell.TileFrameY != dy * 18)
                        return false;
                }

                if (!WorldGen.SolidTile(left + dx, top + data.Height))
                    return false;
            }
            return true;
        }
    }
}
