using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Content.Items.Consumables.Keys;

namespace SoADev.Common.Commands
{
    // /soashimmer gate|grotto|key|close|lake|dress — к вратам камеры с мерцанием, к гроту с ключом, выдать ключ,
    // снова запереть врата и выдать ключ (посмотреть сцену ещё раз), на островок посреди озера,
    // убрать агатом и друзами пещеру в мире, созданном до них.
    // Только одиночная игра
    public class ShimmerVaultCommand : ModCommand
    {
        public override CommandType Type => CommandType.Chat;
        public override string Command => "soashimmer";
        public override string Usage => "/soashimmer <gate|grotto|key|close|lake|dress>";
        public override string Description => "Teleport to the Aether Gate, the aetherium grotto or the shimmer lake, get the key, lock the gate again, or give an old cave its new look (single player)";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            if (Main.netMode != NetmodeID.SinglePlayer || args.Length != 1)
            {
                caller.Reply(Main.netMode != NetmodeID.SinglePlayer ? "Single player only." : Usage);
                return;
            }

            Player player = caller.Player;
            int key = ModContent.ItemType<AetherKey>();
            switch (args[0])
            {
                case "gate" when ShimmerVaultSystem.Placed:
                    // Перед вратами, со стороны моря
                    Rectangle gate = ShimmerVaultSystem.Gate;
                    int seaward = ShimmerVaultSystem.Film.X > gate.X ? -1 : 1;
                    player.Teleport(new Vector2(gate.Center.X + seaward * 5, gate.Center.Y - 1) * 16f, TeleportationStyleID.RodOfDiscord);
                    break;
                case "grotto":
                    Chest chest = Main.chest.FirstOrDefault(c => c != null && c.item.Any(item => item?.type == key));
                    if (chest == null)
                        caller.Reply("No chest with the key in this world.");
                    else
                        player.Teleport(new Vector2(chest.x, chest.y - 1) * 16f, TeleportationStyleID.RodOfDiscord);
                    break;
                case "close" when ShimmerVaultSystem.Placed:
                    ShimmerVaultSystem.Relock();
                    goto case "key";
                case "dress" when ShimmerVaultSystem.Placed:
                    ShimmerVaultDecor.Dress();
                    caller.Reply("Shimmer cave dressed.");
                    break;
                case "lake" when ShimmerVaultSystem.Placed:
                    Rectangle island = ShimmerVaultSystem.Island;
                    Point stand = island.IsEmpty ? new Point(ShimmerVaultSystem.Chamber.Center.X, ShimmerVaultSystem.PoolTop) : new Point(island.Center.X, island.Top);
                    player.Teleport(new Vector2(stand.X, stand.Y - 3) * 16f, TeleportationStyleID.RodOfDiscord);
                    break;
                case "key":
                    player.QuickSpawnItem(new EntitySource_DebugCommand("soashimmer"), key);
                    break;
                default:
                    caller.Reply(ShimmerVaultSystem.Placed ? Usage : "No shimmer vault in this world: it needs a new one.");
                    break;
            }
        }
    }
}
