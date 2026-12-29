using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Content.NPCs.Bosses;
using SoADev.Content.NPCs.Critters;

namespace SoADev.Common.Commands
{
    // /soaworm — лавовый червь у ближайшей лавы; /soaworm lake — на средний остров его озера;
    // /soaworm half — сразу половина здоровья; /soaworm bait — Жареный червяк в шести блоках перед игроком.
    // Только одиночная игра
    public class LavaWormCommand : ModCommand
    {
        public override CommandType Type => CommandType.Chat;
        public override string Command => "soaworm";
        public override string Usage => "/soaworm [lake|half|bait]";
        public override string Description => "Summon the lava worm, or teleport to its lake (single player)";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            if (Main.netMode != NetmodeID.SinglePlayer)
            {
                caller.Reply("Single player only.");
                return;
            }
            string mode = args.Length > 0 ? args[0] : "";
            if (mode == "lake")
            {
                Rectangle lair = LavaLairSystem.Lair;
                if (lair == Rectangle.Empty)
                    caller.Reply("No lava lake in this world: it needs a new one.");
                else
                    caller.Player.Teleport(new Vector2(lair.Center.X, lair.Y - 4) * 16f, TeleportationStyleID.RodOfDiscord);
                return;
            }
            if (mode == "half")
            {
                foreach (NPC npc in Main.ActiveNPCs)
                    if (npc.type == ModContent.NPCType<LavaWorm>())
                        npc.life = npc.lifeMax / 2;
                return;
            }
            if (mode == "bait")
            {
                Vector2 at = caller.Player.Bottom + new Vector2(caller.Player.direction * 96f, 0f);
                NPC.NewNPC(caller.Player.GetSource_FromThis(), (int)at.X, (int)at.Y, ModContent.NPCType<FriedWormNPC>());
                return;
            }
            if (!LavaLairSystem.TryRise(caller.Player, anyWidth: true))
                caller.Reply("No deep open lava 9-20 tiles from you.");
        }
    }
}
