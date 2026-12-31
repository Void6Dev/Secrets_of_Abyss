using System;
using Microsoft.Xna.Framework;
using SoADev.Common.Utils;
using SoADev.Content.Tiles;
using SoADev.Content.Tiles.Furniture.Sets;
using SoADev.Content.Walls;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Dev.RoomDoors
{
    // Что внутри новой комнаты. Имя — постройка .str (из мода или из папки жезла построек), пустое — зал ниже.
    // Если в постройке стоит RoomDoor_tile, выход будет там, иначе дверь сама найдёт место на полу
    internal static class RoomInterior
    {
        private const int Air = 4;                      // пустоты вокруг постройки
        private const int HallWidth = 62, HallHeight = 27, Side = 2, Ceiling = 3, Ground = 4;

        private static Mod Mod => ModContent.GetInstance<SoADev>();

        public static bool Exists(string name) => name == "" || StructureIO.TryGetSize(Mod, name, out _, out _);

        public static Point SizeOf(string name)
            => name != "" && StructureIO.TryGetSize(Mod, name, out int width, out int height)
                ? new Point(width + Air * 2, height + Air * 2)
                : new Point(HallWidth, HallHeight);

        public static void Build(string name, Rectangle area)
        {
            if (name == "" || !StructureIO.Place(Mod, name, area.X + Air, area.Y + Air))
                BuildHall(area);
        }

        // ---------- Зал ----------

        private static void BuildHall(Rectangle area)
        {
            ushort brick = (ushort)ModContent.TileType<TidestoneBrick_tile>();
            ushort stone = (ushort)ModContent.WallType<TidestonePlaced_wall>(), planks = (ushort)ModContent.WallType<KelpwoodPlaced_wall>();
            int floor = HallHeight - Ground;
            for (int x = 0; x < area.Width; x++)
            {
                for (int y = 0; y < area.Height; y++)
                {
                    Tile tile = Main.tile[area.X + x, area.Y + y];
                    tile.WallType = y > floor - 7 || x % 12 is 0 or 1 ? planks : stone;
                    if (x < Side || x >= area.Width - Side || y < Ceiling || y >= floor)
                        tile.ResetToType(brick);
                }
            }
            for (int x = 34; x < 52; x++)
                Main.tile[area.X + x, area.Y + 13].ResetToType((ushort)Furniture(FurnitureKind.Platform));
            WorldGen.RangeFrame(area.X, area.Y, area.Right, area.Bottom);

            int ground = area.Y + floor - 1, balcony = area.Y + 12;
            RoomDoor_tile.Put(area.X + 5, ground - RoomDoor_tile.Height + 1);
            foreach (int x in new[] { 13, 31, 49 })
                Place(FurnitureKind.Chandelier, area.X + x, area.Y + Ceiling);
            foreach (int x in new[] { 10, 28, 57 })
                Place(FurnitureKind.Lamp, area.X + x, ground);
            Place(FurnitureKind.Bookcase, area.X + 14, ground);
            Place(FurnitureKind.Chair, area.X + 18, ground);
            Place(FurnitureKind.Table, area.X + 20, ground);
            Place(FurnitureKind.Candle, area.X + 20, ground - 2);
            Place(FurnitureKind.Sofa, area.X + 25, ground);
            Place(FurnitureKind.Clock, area.X + 33, ground);
            Place(FurnitureKind.WorkBench, area.X + 38, ground);
            Place(FurnitureKind.Piano, area.X + 44, ground);
            Place(FurnitureKind.Bed, area.X + 52, ground);
            Place(FurnitureKind.Bookcase, area.X + 37, balcony);
            Place(FurnitureKind.Bookcase, area.X + 41, balcony);
            Place(FurnitureKind.Dresser, area.X + 45, balcony);
            WorldGen.PlaceChest(area.X + 49, balcony, (ushort)Furniture(FurnitureKind.Chest));
        }

        private static int Furniture(FurnitureKind kind) => ModContent.Find<ModTile>($"SoADev/Tidestone{kind}_tile").Type;

        private static void Place(FurnitureKind kind, int x, int y) => WorldGen.PlaceObject(x, y, Furniture(kind), mute: true);

        // ---------- Дверь наружу ----------

        // fresh — комната только что построена: дверь из постройки ещё ничья и станет выходом. Позже чужие двери не трогаем
        public static Point16 EnsureExit(Rectangle area, Guid room, bool fresh)
        {
            Point16 door = FindDoor(area, room, fresh) ?? MakeDoor(area);
            RoomDoorEntity.At(door).Room = room;
            return door;
        }

        private static Point16? FindDoor(Rectangle area, Guid room, bool any)
        {
            int type = ModContent.TileType<RoomDoor_tile>();
            for (int x = area.X; x < area.Right; x++)
            {
                for (int y = area.Y; y < area.Bottom; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (!tile.HasTile || tile.TileType != type || tile.TileFrameX != 0 || tile.TileFrameY != 0)
                        continue;
                    var at = new Point16(x, y);
                    if (any || RoomDoorEntity.Find(at)?.Room == room)
                        return at;
                }
            }
            return null;
        }

        private static Point16 MakeDoor(Rectangle area)
        {
            Point? best = null;
            float bestScore = float.MaxValue;
            for (int x = area.X + 1; x < area.Right - RoomDoor_tile.Width; x++)
            {
                for (int y = area.Y + 1; y < area.Bottom - RoomDoor_tile.Height - 1; y++)
                {
                    if (!Fits(x, y, out bool indoors))
                        continue;
                    float score = Math.Abs(x - area.Center.X) + (indoors ? 0f : area.Width);
                    if (score < bestScore)
                        (best, bestScore) = (new Point(x, y), score);
                }
            }

            Point at = best ?? Ledge(area);
            RoomDoor_tile.Put(at.X, at.Y);
            return new Point16(at.X, at.Y);
        }

        private static bool Fits(int left, int top, out bool indoors)
        {
            indoors = true;
            for (int x = left; x < left + RoomDoor_tile.Width; x++)
            {
                for (int y = top; y < top + RoomDoor_tile.Height; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.HasTile || tile.LiquidAmount > 0)
                        return false;
                    indoors &= tile.WallType != WallID.None;
                }
                Tile ground = Main.tile[x, top + RoomDoor_tile.Height];
                if (!WorldGen.SolidTile(ground) || ground.IsHalfBlock || ground.Slope != SlopeType.Solid)
                    return false;
            }
            return true;
        }

        // Ровного пола нет нигде: уступ у нижнего края
        private static Point Ledge(Rectangle area)
        {
            int left = area.Center.X - 1, top = area.Bottom - RoomDoor_tile.Height - 1;
            for (int x = left - 1; x <= left + RoomDoor_tile.Width; x++)
                Main.tile[x, area.Bottom - 1].ResetToType((ushort)ModContent.TileType<TidestoneBrick_tile>());
            return new Point(left, top);
        }
    }
}
