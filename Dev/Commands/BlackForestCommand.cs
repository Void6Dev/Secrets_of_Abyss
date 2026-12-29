using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems.BlackForest;

namespace SoADev.Common.Commands
{
    // /soaforest — места Чёрного леса: список; lair — к зеву логова; bell N, camp N — к колоколу и лагерю.
    // Только одиночная игра
    public class BlackForestCommand : ModCommand
    {
        public override CommandType Type => CommandType.Chat;
        public override string Command => "soaforest";
        public override string Usage => "/soaforest [lair | bell <N> | camp <N>]";
        public override string Description => "Black Forest places: list and teleport (single player)";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            if (Main.netMode != NetmodeID.SinglePlayer)
            {
                caller.Reply("Single player only.");
                return;
            }
            if (!BlackForestSystem.HasLair)
            {
                caller.Reply("No lair: this world was generated before it.");
                return;
            }

            int number = args.Length > 1 && int.TryParse(args[1], out int parsed) ? parsed : 1;
            switch (args.Length > 0 ? args[0] : "list")
            {
                case "list":
                    caller.Reply($"Lair: x {BlackForestSystem.LairLeft}..{BlackForestSystem.LairRight}, mouth at {(int)(BlackForestSystem.MouthX / 16f)}");
                    caller.Reply($"Bells with air: {BlackForestSystem.Bells.Count}, camps: {BlackForestSystem.Camps.Count}");
                    break;
                case "lair":
                    BlackForestSystem.LairSpan(BlackForestSystem.MouthX, out float roof, out float floor);
                    Go(caller.Player, new Vector2(BlackForestSystem.MouthX, (roof + floor) * 0.5f));
                    break;
                case "bell" when number >= 1 && number <= BlackForestSystem.Bells.Count:
                    Go(caller.Player, BlackForestSystem.Bells[number - 1].Bottom() * 16f + new Vector2(0f, 64f));
                    break;
                case "camp" when number >= 1 && number <= BlackForestSystem.Camps.Count:
                    Go(caller.Player, BlackForestSystem.Camps[number - 1].ToVector2() * 16f - new Vector2(0f, 128f));
                    break;
                default:
                    caller.Reply(Usage);
                    break;
            }
        }

        private static void Go(Player player, Vector2 center)
            => player.Teleport(center - player.Size * 0.5f, TeleportationStyleID.RodOfDiscord);
    }
}
