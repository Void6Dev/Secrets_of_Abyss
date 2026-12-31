using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SoADev.Dev.RoomDoors
{
    // Предмет двери. Снятая дверь помнит свою комнату: поставишь в другом месте — внутри всё, что было
    public class RoomDoor : ModItem
    {
        public Guid Room { get; private set; }          // пусто — комнаты ещё нет, она появится у поставленной двери
        public string Interior { get; private set; } = "";

        public void LeadTo(Guid room, string interior)
        {
            Room = room;
            Interior = interior;
        }

        public override void SetDefaults()
        {
            Item.DefaultToPlaceableTile(ModContent.TileType<RoomDoor_tile>());
            Item.width = 24;
            Item.height = 32;
            Item.maxStack = 1;
            Item.rare = ItemRarityID.Red;
        }

        public override void SaveData(TagCompound tag)
        {
            if (Room != Guid.Empty)
                tag["room"] = Room.ToByteArray();
            if (Interior != "")
                tag["interior"] = Interior;
        }

        public override void LoadData(TagCompound tag)
            => LeadTo(tag.ContainsKey("room") ? new Guid(tag.GetByteArray("room")) : Guid.Empty, tag.GetString("interior"));
    }
}
