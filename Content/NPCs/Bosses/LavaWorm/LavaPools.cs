using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SoADev.Content.NPCs.Bosses
{
    // Места в лавовом озере, откуда червь может вынырнуть: глубоко, широко и открыто сверху
    internal static class LavaPools
    {
        private const int LookUpTiles = 18, LookDownTiles = 24;
        private const int MinDepth = 7;
        private const int HalfWidth = 2;            // тело шириной пять блоков
        private const int OpenAbove = 13;
        private const byte FullEnough = 100;
        private const int ShoreHeight = 16;

        private static bool Solid(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            return tile.HasUnactuatedTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];
        }

        private static bool Lava(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            return tile.LiquidAmount > 0 && tile.LiquidType == LiquidID.Lava && !Solid(x, y);
        }

        internal static bool LavaAt(Vector2 at)
        {
            Point tile = at.ToTileCoordinates();
            return WorldGen.InWorld(tile.X, tile.Y, 10) && Lava(tile.X, tile.Y);
        }

        // Ближайшее к середине промежутка место по сторону side (-1 — слева) в minTiles..maxTiles от точки
        internal static bool TryFindSpot(Vector2 around, int side, int minTiles, int maxTiles, out Vector2 surface)
        {
            Point at = around.ToTileCoordinates();
            int middle = (minTiles + maxTiles) / 2;
            for (int i = 0; i <= maxTiles - minTiles; i++)
            {
                int away = middle + (i % 2 == 0 ? i / 2 : -(i + 1) / 2);
                if (away >= minTiles && away <= maxTiles && TrySurface(at.X + side * away, at.Y, out surface))
                    return true;
            }
            surface = default;
            return false;
        }

        internal static bool TrySurface(int x, int nearY, out Vector2 surface)
        {
            surface = default;
            for (int y = nearY - LookUpTiles; y <= nearY + LookDownTiles; y++)
            {
                if (!WorldGen.InWorld(x, y, 40))
                    return false;
                if (!Lava(x, y))
                    continue;
                if (Lava(x, y - 1) || !Fits(x, y))
                    return false;
                float top = Main.tile[x, y].LiquidAmount < FullEnough ? 16f : 16f * (1f - Main.tile[x, y].LiquidAmount / 255f);
                surface = new Vector2(x * 16f + 8f, y * 16f + top);
                return true;
            }
            return false;
        }

        private static bool Fits(int x, int y)
        {
            for (int i = -HalfWidth; i <= HalfWidth; i++)
                if (!Lava(x + i, y + 1) || !Lava(x + i, y + MinDepth / 2))
                    return false;
            for (int d = 1; d <= MinDepth; d++)
                if (!Lava(x, y + d))
                    return false;
            for (int up = 1; up <= OpenAbove; up++)
                for (int i = -1; i <= 1; i++)
                    if (Solid(x + i, y - up))
                        return false;
            return true;
        }

        // Ширина зеркала лавы вокруг точки, в блоках
        internal static int WidthAt(Vector2 surface, int enough)
        {
            Point at = surface.ToTileCoordinates();
            int width = 1;
            for (int side = -1; side <= 1; side += 2)
                for (int x = at.X + side; WorldGen.InWorld(x, at.Y + 1, 40) && Lava(x, at.Y + 1) && width < enough; x += side)
                    width++;
            return width;
        }

        // Ближайшая к точке твёрдая площадка над лавой: сперва в сторону side, потом в другую
        internal static bool TryFindShore(Vector2 from, float lavaY, int side, int maxTiles, out Vector2 feet)
        {
            foreach (int way in new[] { side, -side })
                for (int away = 0; away <= maxTiles; away++)
                {
                    int x = (int)(from.X / 16f) + way * away;
                    if (!TryFloor(x, lavaY, out int floor) || !TryFloor(x - 1, lavaY, out int left) || !TryFloor(x + 1, lavaY, out int right)
                        || Math.Abs(left - floor) > 1 || Math.Abs(right - floor) > 1)
                        continue;
                    feet = new Vector2(x * 16f + 8f, floor * 16f);
                    return true;
                }
            feet = default;
            return false;
        }

        private static bool TryFloor(int x, float lavaY, out int floor)
        {
            int lava = (int)(lavaY / 16f);
            for (floor = lava - ShoreHeight; floor <= lava; floor++)
                if (!WorldGen.InWorld(x, floor, 10))
                    return false;
                else if (Solid(x, floor))
                    return !Solid(x, floor - 1) && !Solid(x, floor - 2) && !Solid(x, floor - 3);
            return false;
        }

        internal static bool TryFindGround(Vector2 from, float within, out float ground)
        {
            int x = (int)(from.X / 16f), top = (int)(from.Y / 16f);
            for (int y = top; y <= (int)((from.Y + within) / 16f); y++)
            {
                if (!WorldGen.InWorld(x, y, 10))
                    break;
                if (!Solid(x, y) && !(Main.tile[x, y].HasUnactuatedTile && Main.tileSolidTop[Main.tile[x, y].TileType]))
                    continue;
                ground = y * 16f;
                return true;
            }
            ground = 0f;
            return false;
        }
    }
}
