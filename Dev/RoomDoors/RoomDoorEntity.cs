using System;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.ObjectData;

namespace SoADev.Dev.RoomDoors
{
    // Какая комната за дверью. У двери внутри комнаты это сама комната — по этому и видно, что она ведёт наружу
    public class RoomDoorEntity : ModTileEntity
    {
        public Guid Room { get; set; } = Guid.NewGuid();
        public string Interior { get; set; } = "";

        public static RoomDoorEntity Find(Point16 topLeft)
            => ByPosition.TryGetValue(topLeft, out TileEntity entity) ? entity as RoomDoorEntity : null;

        // Дверь, поставленная в обход рук (жезлом построек, скриптом), получает новую комнату при первом касании
        public static RoomDoorEntity At(Point16 topLeft)
        {
            if (Find(topLeft) == null)
                ModContent.GetInstance<RoomDoorEntity>().Place(topLeft.X, topLeft.Y);
            return Find(topLeft);
        }

        public static int PlaceFromHand(int i, int j, int type, int style, int direction, int alternate)
        {
            RoomDoorEntity door = At(TileObjectData.TopLeft(i, j));
            if (Main.LocalPlayer.HeldItem.ModItem is RoomDoor item)
            {
                door.Interior = item.Interior;
                if (item.Room != Guid.Empty)
                    door.Room = item.Room;
            }
            return door.ID;
        }

        public override bool IsTileValidForEntity(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            return tile.HasTile && tile.TileType == ModContent.TileType<RoomDoor_tile>() && tile.TileFrameX == 0 && tile.TileFrameY == 0;
        }

        public override void SaveData(TagCompound tag)
        {
            tag["room"] = Room.ToByteArray();
            tag["interior"] = Interior;
        }

        public override void LoadData(TagCompound tag)
        {
            Room = new Guid(tag.GetByteArray("room"));
            Interior = tag.GetString("interior");
        }
    }
}
