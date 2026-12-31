using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Common.Systems.PocketRoom;
using SoADev.Common.Systems.Telescope;
using SoADev.Content.Items.Placeables;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Common.Commands
{
    // /soavoid — призвать Пустотного скитальца; /soavoid 2 — сразу мешок (вторая фаза), /soavoid 3 —
    // выпустить из мешка: и то и другое — через порог здоровья, как в бою. /soavoid <атака> — следующей
    // будет она (sack, stars, patches, comet, cord — дорога; three, flip, burn, cannons — внутри мешка,
    // сначала сам туда затащит; ladder, pole — под конец), burn — украденное солнце; chime, ballast, slam, beasts, crumble,
    // rays — лестница, где на всех остановках эта атака, fall — сразу срыв от врат; pole2…pole7 — Полярная звезда с этой
    // части; end — сразу падение, а там решай сам; kill и spare — решено за тебя (когда он уже на коленях). /soavoid sun — солнце
    // сейчас же пролетит за стенами ближайшей развёрнутой Карманной пустоты. /soavoid sky — телескоп в
    // руки и ясная ночь хардмода без пяти секунд полночь (мир станет хардмодным!); /soavoid sky lanterns — ночь
    // фонариков, sky spared — его пощадили, sky slain — убили и в небе дыра, sky meteor — метеорит вот-вот упадёт, sky comet — промотать до ночи с кометой, sky eclipse — полдень, и начинается затмение.
    // /soavoid forget — герой его не видел, а мир не побеждал: запись снова исчезает из Boss Checklist, а он снова на небе.
    // sky делает то же с победой: иначе побеждённого в телескоп уже не поймать
    public class VoidWandererCommand : ModCommand
    {
        public override CommandType Type => CommandType.World;
        public override string Command => "soavoid";
        public override string Usage => "/soavoid [2|3|sun|sky|dash|sack|stars|patches|comet|cord|three|flip|burn|cannons|ladder|chime|ballast|slam|beasts|crumble|rays|fall|pole|pole2..pole7|end|kill|spare|forget]";
        public override string Description => "Summon the Void Wanderer; '2' jumps to the cloak phase, '3' ends it; an attack name makes it the next attack ('burn' is the stolen sun; 'chime', 'ballast', 'slam', 'beasts', 'crumble' and 'rays' are the ascent with only that attack, 'fall' is its ending, 'pole2'..'pole7' start the last dance from that part, 'end' is his fall and your choice, 'kill' and 'spare' make it for you); 'sun' sends the sun past the nearest Pocket Void room; 'sky' gives a telescope and sets a clear hardmode night just before midnight ('sky lanterns', 'sky meteor', 'sky comet' and 'sky eclipse' start that event instead, 'sky spared' and 'sky slain' show the sky after the fight); 'forget' hides the Boss Checklist entry again until the next look at the night sky";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            Player player = caller.Player;
            if (args.Length > 0 && args[0] == "sun")
            {
                PocketRoomSystem.Room nearest = null;
                float best = float.MaxValue;
                foreach (PocketRoomSystem.Room room in PocketRoomSystem.Rooms)
                {
                    float d = Vector2.Distance(room.Area.Center.ToWorldCoordinates(), player.Center);
                    if (d < best)
                    {
                        best = d;
                        nearest = room;
                    }
                }
                if (nearest == null || Main.dedServ)
                {
                    caller.Reply("No Pocket Void room is unfolded here.");
                    return;
                }
                PocketSpace.LaunchSun(nearest.Area);
                return;
            }

            if (args.Length > 0 && args[0] == "sky")
            {
                TelescopeSummon.ForceSky(args.Length > 1 ? args[1] : "");
                player.QuickSpawnItem(new EntitySource_DebugCommand("soavoid"), ModContent.ItemType<Telescope>());
                return;
            }

            if (args.Length > 0 && args[0] == "forget")
            {
                WandererEntryPlayer hero = player.GetModPlayer<WandererEntryPlayer>();
                hero.Seen = hero.Unveiled = false;
                DownedBossSystem.downedVoidWanderer = DownedBossSystem.slainVoidWanderer = false;
                return;
            }

            int type = ModContent.NPCType<VoidWanderer>();
            int index = NPC.FindFirstNPC(type);
            if (index < 0)
                // появляясь, он опускается на 88 px и встаёт вровень с игроком
                index = NPC.NewNPC(new EntitySource_DebugCommand("soavoid"), (int)player.Center.X - player.direction * 260, (int)player.Center.Y - 70, type);
            else if (args.Length == 0)
                caller.Reply("The Void Wanderer is already here.");
            if (args.Length == 0 || index >= Main.maxNPCs)
                return;

            NPC boss = Main.npc[index];
            if (args[0] is not ("2" or "3"))
            {
                if (boss.ModNPC is not VoidWanderer wanderer || !wanderer.Order(args[0]))
                    caller.Reply("No such attack here: " + args[0] + ". " + Usage);
                return;
            }
            float share = args[0] switch { "2" => 0.6f, "3" => 0.25f, _ => 1f };
            boss.life = System.Math.Min(boss.life, (int)(boss.lifeMax * share));
            boss.netUpdate = true;
        }
    }
}
