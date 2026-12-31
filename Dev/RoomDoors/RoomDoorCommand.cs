using System;
using System.IO;
using System.Linq;
using SoADev.Common.Utils;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Dev.RoomDoors
{
    // /soadoor — дверь с новой комнатой в сумку; /soadoor <постройка> — внутри будет эта постройка (.str из мода или
    // из папки жезла построек); /soadoor list — какие есть
    public class RoomDoorCommand : ModCommand
    {
        public override CommandType Type => CommandType.Chat;
        public override string Command => "soadoor";
        public override string Usage => "/soadoor [structure | list]";
        public override string Description => "Gives a door with a room behind it, outside of the world map; structure = a .str to use as the interior (single player)";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            if (Main.netMode != NetmodeID.SinglePlayer)
            {
                caller.Reply("Single player only.");
                return;
            }

            string interior = string.Join(' ', args);
            if (interior == "list" || !RoomInterior.Exists(interior))
            {
                caller.Reply("Structures: " + string.Join(", ", Structures()));
                return;
            }

            var item = new Item(ModContent.ItemType<RoomDoor>());
            ((RoomDoor)item.ModItem).LeadTo(Guid.Empty, interior);
            caller.Player.QuickSpawnItem(new EntitySource_Misc("RoomDoorCommand"), item);
        }

        private string[] Structures()
        {
            var names = Mod.GetFileNames().Where(file => file.StartsWith(StructureIO.ModFolder) && file.EndsWith(StructureIO.Extension));
            if (Directory.Exists(StructureIO.ExportDirectory))
                names = names.Concat(Directory.GetFiles(StructureIO.ExportDirectory, "*" + StructureIO.Extension));
            return names.Select(Path.GetFileNameWithoutExtension).Distinct().Order().ToArray();
        }
    }
}
