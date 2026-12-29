using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;

namespace SoADev.Common.Commands
{
    // /soaskull — в комнату с проклятым черепом, к двери. Только одиночная игра
    public class SkullRoomCommand : ModCommand
    {
        private const int FromWall = 4;

        public override CommandType Type => CommandType.Chat;
        public override string Command => "soaskull";
        public override string Usage => "/soaskull";
        public override string Description => "Teleport to the cursed skull room in the dungeon (single player)";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            Rectangle room = SkullRoomSystem.Room;
            if (Main.netMode != NetmodeID.SinglePlayer || room == Rectangle.Empty)
            {
                caller.Reply(room == Rectangle.Empty ? "No skull room in this world: it needs a new one." : "Single player only.");
                return;
            }
            caller.Player.Teleport(new Vector2(room.X + FromWall, room.Bottom - 3) * 16f, TeleportationStyleID.RodOfDiscord);
        }
    }
}
