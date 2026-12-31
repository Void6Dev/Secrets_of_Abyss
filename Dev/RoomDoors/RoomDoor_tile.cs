using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace SoADev.Dev.RoomDoors
{
    // Дверь с комнатой внутри, 3x4 тайла. Куда ведёт — помнит RoomDoorEntity. Та же дверь стоит и в самой комнате:
    // там она ведёт наружу и не ломается, чтобы герой не остался без выхода. Створка открывается сдвигом кадра
    public class RoomDoor_tile : ModTile
    {
        public const int Width = 3, Height = 4, LeafFrames = 4;
        private const int Cell = 18;

        public override void SetStaticDefaults()
        {
            Main.tileFrameImportant[Type] = true;
            Main.tileNoAttach[Type] = true;
            Main.tileLavaDeath[Type] = false;
            TileID.Sets.DisableSmartCursor[Type] = true;
            TileID.Sets.HasOutlines[Type] = false;
            TileID.Sets.AvoidedByMeteorLanding[Type] = true;
            TileID.Sets.PreventsTileRemovalIfOnTopOfIt[Type] = true;
            TileID.Sets.PreventsTileReplaceIfOnTopOfIt[Type] = true;
            DustType = DustID.WoodFurniture;

            TileObjectData.newTile.CopyFrom(TileObjectData.Style3x4);
            TileObjectData.newTile.CoordinateHeights = [16, 16, 16, 16];
            TileObjectData.newTile.LavaDeath = false;
            TileObjectData.newTile.HookPostPlaceMyPlayer = new PlacementHook(RoomDoorEntity.PlaceFromHand, -1, 0, true);
            TileObjectData.addTile(Type);
            AddMapEntry(new Color(120, 82, 48), CreateMapEntryName());
        }

        public static Point16 TopLeft(int i, int j)
        {
            Tile tile = Main.tile[i, j];
            return new Point16(i - tile.TileFrameX / Cell % Width, j - tile.TileFrameY / Cell % Height);
        }

        public static Rectangle WorldArea(Point16 door) => new(door.X * 16, door.Y * 16, Width * 16, Height * 16);

        // Где стоят ноги того, кто вышел из двери
        public static Vector2 Threshold(Point16 door) => WorldArea(door).Bottom();

        // Поставить без проверок опоры: так встаёт дверь внутри комнаты
        public static void Put(int left, int top)
        {
            for (int x = 0; x < Width; x++)
            {
                for (int y = 0; y < Height; y++)
                {
                    Tile tile = Main.tile[left + x, top + y];
                    tile.ResetToType((ushort)ModContent.TileType<RoomDoor_tile>());
                    tile.TileFrameX = (short)(x * Cell);
                    tile.TileFrameY = (short)(y * Cell);
                }
            }
        }

        public override bool RightClick(int i, int j)
        {
            DoorRooms.Use(RoomDoorEntity.At(TopLeft(i, j)));
            return true;
        }

        public override void MouseOver(int i, int j)
        {
            Player player = Main.LocalPlayer;
            player.noThrow = 2;
            player.cursorItemIconEnabled = true;
            player.cursorItemIconID = ModContent.ItemType<RoomDoor>();
        }

        public override void AnimateIndividualTile(int type, int i, int j, ref int frameXOffset, ref int frameYOffset)
            => frameXOffset = DoorPassage.LeafFrame(TopLeft(i, j)) * Width * Cell;

        private static bool LeadsOutside(int i, int j)
            => RoomDoorEntity.Find(TopLeft(i, j)) is { } door && DoorRooms.IsExit(door);

        public override bool CanKillTile(int i, int j, ref bool blockDamaged) => !LeadsOutside(i, j);
        public override bool CanExplode(int i, int j) => !LeadsOutside(i, j);

        // Оружие и другие моды рушат блоки напрямую, не спрашивая CanKillTile
        public override void KillTile(int i, int j, ref bool fail, ref bool effectOnly, ref bool noItem)
        {
            if (LeadsOutside(i, j))
                fail = effectOnly = noItem = true;
        }

        public override IEnumerable<Item> GetItemDrops(int i, int j)
        {
            var item = new Item(ModContent.ItemType<RoomDoor>());
            if (RoomDoorEntity.Find(TopLeft(i, j)) is { } door && item.ModItem is RoomDoor dropped)
                dropped.LeadTo(door.Room, door.Interior);
            yield return item;
        }

        public override void KillMultiTile(int i, int j, int frameX, int frameY)
            => ModContent.GetInstance<RoomDoorEntity>().Kill(i, j);
    }
}
