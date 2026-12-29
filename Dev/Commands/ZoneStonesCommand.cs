using SoADev.Common.Systems.TideOcean;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Common.Commands
{
    // /soastones — разложить породы зон в уже созданном мире, чтобы посмотреть без новой генерации
    public class ZoneStonesCommand : ModCommand
    {
        public override CommandType Type => CommandType.Chat;
        public override string Command => "soastones";
        public override string Usage => "/soastones";
        public override string Description => "Re-lay zone stones of Nobody's Shore in this world (single player, permanent once saved)";

        public override void Action(CommandCaller caller, string input, string[] args)
            => caller.Reply(Main.netMode != NetmodeID.SinglePlayer ? "Single player only." : $"Tiles replaced: {ZoneStonePass.Apply()}");
    }
}
