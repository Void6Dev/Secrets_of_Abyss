using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Content.NPCs.Bosses.KingCrab;

namespace SoA.Common.Commands
{
    // /soacrabtide [волна] — проверить финал боя с Королём-крабом, не сбивая ему 95% здоровья.
    // Без аргумента — здоровье короля до 5%: «Последний прилив» начнётся сам, между атаками,
    // со всей постановкой. С номером волны (1-3) — сразу к этой волне серии; 3 — король на гребне.
    // Только одиночная игра: в мультиплеере это был бы чит, доступный всем
    public class CrabTideTestCommand : ModCommand
    {
        public override CommandType Type => CommandType.Chat;
        public override string Command => "soacrabtide";
        public override string Usage => "/soacrabtide [wave 1-3]";
        public override string Description => "Bring the King Crab to his Last Tide finale, optionally straight to a wave (single player)";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            if (Main.netMode != NetmodeID.SinglePlayer)
            {
                caller.Reply("Single player only.");
                return;
            }
            int wave = 0;
            if (args.Length > 1 || (args.Length == 1 && (!int.TryParse(args[0], out wave) || wave < 1 || wave > 3)))
            {
                caller.Reply(Usage);
                return;
            }

            int index = NPC.FindFirstNPC(ModContent.NPCType<King_crab>());
            if (index < 0 || Main.npc[index].ModNPC is not King_crab king)
            {
                caller.Reply("The King Crab is not here. Summon him first.");
                return;
            }

            string result = king.DebugLastTide(wave - 1);
            caller.Reply(result);
        }
    }
}
