using System;
using Terraria.ModLoader;

namespace SoADev.Dev
{
    // Версия для людей и версия автора — один и тот же мод под разными именами: вместе они дважды
    // меняют игру и дважды строят берег. Не грузимся, пока вторую не выключат
    public class TwinGuard : ILoadable
    {
        private const string PlayersMod = "SoA";

        public void Load(Mod mod)
        {
            if (ModLoader.HasMod(PlayersMod))
                throw new Exception($"{mod.Name} and {PlayersMod} are the same mod and can't run together. Disable {PlayersMod} in the mod list, then enable {mod.Name} again.");
        }

        public void Unload()
        {
        }
    }
}
