using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems.Verses;

namespace SoADev.Common.Commands
{
    // /soaverse — куплеты Чёрного леса: список; go N — перенестись (N = 0 — алтарь); root N — к корню; wake N — разбудить;
    // sing — спеть; reset — всё заново. Только одиночная игра
    public class VerseTestCommand : ModCommand
    {
        public override CommandType Type => CommandType.Chat;
        public override string Command => "soaverse";
        public override string Usage => "/soaverse [go <0-4> | root <1-5> | wake <1-4> | sing | reset]";
        public override string Description => "Black Forest verses: list, teleport, wake, sing, reset (single player)";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            if (Main.netMode != NetmodeID.SinglePlayer)
            {
                caller.Reply("Single player only.");
                return;
            }
            if (!VerseSystem.Placed)
            {
                caller.Reply("No verse shells: this world was generated before them.");
                return;
            }

            int number = args.Length > 1 && int.TryParse(args[1], out int parsed) ? parsed : -1;
            switch (args.Length > 0 ? args[0] : "list")
            {
                case "list":
                    for (int i = 0; i < VerseSystem.Shells.Count; i++)
                        caller.Reply($"{i + 1}. {VerseSystem.Shells[i].Trial} {VerseSystem.Shells[i].Origin} awake: {VerseSystem.IsAwake(i)}");
                    caller.Reply($"Sung: {VerseSystem.Sung}");
                    break;
                case "go" when number >= 0 && number <= VerseSystem.Shells.Count:
                    Vector2 target = number == 0 ? VerseSystem.AltarCenter : VerseSystem.Shells[number - 1].Center;
                    caller.Player.Teleport(target - new Vector2(0f, 90f), TeleportationStyleID.RodOfDiscord);
                    break;
                case "root" when number >= 1 && number <= VerseSystem.Roots.Count:
                    caller.Player.Teleport(VerseSystem.RootCenter(number - 1) - new Vector2(0f, 90f), TeleportationStyleID.RodOfDiscord);
                    break;
                case "wake" when number >= 1 && number <= VerseSystem.Shells.Count:
                    VerseSystem.Awaken(number - 1);
                    break;
                case "sing":
                    VerseSystem.Sing();
                    break;
                case "reset":
                    VerseSystem.ResetForTesting();
                    break;
                default:
                    caller.Reply(Usage);
                    break;
            }
        }
    }
}
