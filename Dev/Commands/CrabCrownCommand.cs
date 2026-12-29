using Terraria;
using Terraria.ModLoader;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Common.Commands
{
    // /soacrabcrown [секунды] — сразу к финалу «борьба за корону» (King_crab.CrownWar.cs): король сразу
    // теряет здоровье до 20% и корону. Число — через сколько секунд придёт первая большая волна.
    // В отличие от остальных команд краба работает и в мультиплеере: финал проверяют вдвоём-втроём.
    // Поэтому только dev-сборка
    public class CrabCrownCommand : ModCommand
    {
        private const int MaxSeconds = 300;

        public override CommandType Type => CommandType.World;
        public override string Command => "soacrabcrown";
        public override string Usage => "/soacrabcrown [seconds to the great wave]";
        public override string Description => "Skip to the King Crab finale: the fight for the crown";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            int seconds = 0;
            if (args.Length > 1 || (args.Length == 1 && (!int.TryParse(args[0], out seconds) || seconds < 1 || seconds > MaxSeconds)))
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
            caller.Reply(king.DebugCrownWar(seconds * 60));
        }
    }
}
