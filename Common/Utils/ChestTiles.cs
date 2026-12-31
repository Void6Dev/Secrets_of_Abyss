using Terraria;

namespace SoADev.Common.Utils
{
    public static class ChestTiles
    {
        private const int Cell = 18;

        // Другой сундук 2x2 на том же месте; x, y — левый верхний тайл. Запись в Main.chest не трогает:
        // годится и до её создания, и после
        public static void Retype(int x, int y, int tileType)
        {
            for (int dx = 0; dx < 2; dx++)
            {
                for (int dy = 0; dy < 2; dy++)
                {
                    Tile tile = Main.tile[x + dx, y + dy];
                    tile.HasTile = true;
                    tile.TileType = (ushort)tileType;
                    tile.TileFrameX = (short)(dx * Cell);
                    tile.TileFrameY = (short)(dy * Cell);
                }
            }
        }
    }
}
