using System.Collections.Generic;
using Terraria.ModLoader;

namespace SoADev.Common.Utils
{
    // Клавиша в подсказке предмета: %KEY% в строке меняется на ту, что назначена сейчас, а не ту, что по умолчанию
    public static class KeyTooltip
    {
        private const string Token = "%KEY%";

        public static void Fill(List<TooltipLine> tooltips, ModKeybind key)
        {
            List<string> keys = key?.GetAssignedKeys();
            string name = keys is { Count: > 0 } ? keys[0] : "-";
            foreach (TooltipLine line in tooltips)
                line.Text = line.Text.Replace(Token, name);
        }
    }
}
