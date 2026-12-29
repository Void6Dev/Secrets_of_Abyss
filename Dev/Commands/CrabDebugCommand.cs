using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Common.Commands
{
    // /soacrab — полировка боя с Королём-крабом: вызвать атаку, выставить здоровье и темп,
    // заморозить короля в клипе. Хитбоксы — в настройках разработки (SoADevConfig.ShowBossHitboxes).
    // Только одиночная игра: в мультиплеере это был бы чит, доступный всем
    public class CrabDebugCommand : ModCommand
    {
        public override CommandType Type => CommandType.Chat;
        public override string Command => "soacrab";
        public override string Usage => "/soacrab arena | attack <name> | hp <0-1> | tempo <x|off> | pose <clip|off> | rig <on|off|save|reset>";
        public override string Description => "King Crab debug: force an attack, set health or tempo, freeze in a clip (single player)";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            if (Main.netMode != NetmodeID.SinglePlayer)
            {
                caller.Reply("Single player only.");
                return;
            }
            if (args.Length == 1 && args[0].Equals("arena", System.StringComparison.OrdinalIgnoreCase))
            {
                caller.Reply(King_crab.DebugArena(caller.Player));
                return;
            }

            int index = NPC.FindFirstNPC(ModContent.NPCType<King_crab>());
            if (index < 0 || Main.npc[index].ModNPC is not King_crab king)
            {
                caller.Reply("The King Crab is not here. Summon him first.");
                return;
            }
            if (args.Length != 2)
            {
                caller.Reply(Usage);
                caller.Reply("Attacks: " + King_crab.DebugAttackNames);
                return;
            }

            caller.Reply(args[0].ToLowerInvariant() switch
            {
                "attack" => king.DebugForceAttack(args[1]),
                "hp" => king.DebugSetHealth(args[1]),
                "tempo" => king.DebugSetTempo(args[1]),
                "pose" => king.DebugPose(args[1]),
                "rig" => king.DebugRig(args[1]),
                _ => Usage,
            });
        }
    }
}
