using System;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;

namespace SoADev.Common.Commands
{
    // /soamoment <beast|bell|panic|hush|jump|swampjump> — запустить редкий момент сейчас,
    // не дожидаясь очереди. beast — охота чудовища, в счёт двух встреч не идёт. Если здесь моменту
    // не место (не та зона, нет воды), скажет об этом
    public class AmbientMomentCommand : ModCommand
    {
        public override CommandType Type => CommandType.Chat;
        public override string Command => "soamoment";
        public override string Usage => "/soamoment beast|bell|panic|hush|jump|swampjump";
        public override string Description => "Start an ambient moment now";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            string name = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            bool ok = name switch
            {
                "jump" => TideFishSchools.TryJumpTide(),
                "swampjump" => TideFishSchools.TryJumpSwamp(),
                _ => Enum.TryParse(name, true, out AmbientMoments.Moment moment) && moment != AmbientMoments.Moment.None
                    && AmbientMoments.Start(moment, caller.Player),
            };
            caller.Reply(ok ? $"Moment '{name}' started." : $"Moment '{name}' can't happen here. {Usage}");
        }
    }
}
