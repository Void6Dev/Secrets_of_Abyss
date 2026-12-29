using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Systems;

namespace SoADev.Common.Commands
{
    // /soalight — показать сцену «луч маяка на игроке» ещё раз: сбрасывает отметку у игрока.
    // Сцена начнётся, когда маяк снова окажется в кадре, а игрок — не вплотную к нему
    public class KeeperLightCommand : ModCommand
    {
        public override CommandType Type => CommandType.Chat;
        public override string Command => "soalight";
        public override string Description => "Replay the lighthouse first-meeting beam scene";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            KeeperGreetingSystem.ResetForTesting(caller.Player);
            caller.Reply("Lighthouse scene reset: look at the lighthouse from a distance.");
        }
    }
}
