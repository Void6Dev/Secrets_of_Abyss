using System.Linq;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Systems;

namespace SoADev.Common.Commands
{
    // /soafinds — сколько закопанных находок в мире и где; /soafinds go — перенести к ближайшей
    public class BuriedFindsCommand : ModCommand
    {
        public override CommandType Type => CommandType.Chat;
        public override string Command => "soafinds";
        public override string Usage => "/soafinds [go]";
        public override string Description => "List buried finds or jump next to the nearest one";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            if (args.Length > 0 && args[0] == "go")
            {
                if (!BuriedFindSystem.TryFindNearest(caller.Player.Center, out BuriedFind find, out _))
                {
                    caller.Reply("No buried finds in this world.");
                    return;
                }
                caller.Player.Teleport(find.Surface - new Microsoft.Xna.Framework.Vector2(20 * 16, 80));
                caller.Reply($"{find.Ground} find: 20 tiles to the right.");
                return;
            }
            foreach (var group in BuriedFindSystem.All.GroupBy(f => f.Ground))
                caller.Reply($"{group.Key}: {string.Join(", ", group.Select(f => $"{f.X},{f.Y}"))}");
            caller.Reply($"Total: {BuriedFindSystem.All.Count}");
        }
    }
}
