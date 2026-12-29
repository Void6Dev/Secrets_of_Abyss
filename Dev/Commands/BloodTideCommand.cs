using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;

namespace SoADev.Common.Commands
{
    // /soablood — ночь кровавой луны с глазом прямо сейчас, мимо условий и броска;
    // /soablood elder — ещё и староста из ближайшей воды
    public class BloodTideCommand : ModCommand
    {
        public override CommandType Type => CommandType.Chat;
        public override string Command => "soablood";
        public override string Usage => "/soablood [elder]";
        public override string Description => "Start an enhanced Blood Moon; 'elder' also raises the Drowned Elder from nearby water (single player)";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            if (Main.netMode != NetmodeID.SinglePlayer)
            {
                caller.Reply("Single player only.");
                return;
            }
            BloodTideSystem.ForceNight();
            bool elder = args.Length > 0 && args[0].ToLowerInvariant() == "elder";
            caller.Reply(!elder ? "Blood Moon started."
                : BloodTideSystem.ForceElder(caller.Player) ? "The Elder is rising." : "No open water with a shore nearby.");
        }
    }
}
