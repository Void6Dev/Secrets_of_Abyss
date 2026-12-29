using Terraria.Localization;

namespace SoADev.Common.UI
{
    // Доступ к подписям интерфейса инструмента построек. Ключи лежат в
    // Localization/*.hjson под Mods.SoADev.StructureTool, многострочные значения
    // приходят одной строкой с переводами строк.
    public static class ToolText
    {
        private const string Prefix = "Mods.SoADev.StructureTool.";

        public static string Get(string key) => Language.GetTextValue(Prefix + key);

        public static string Get(string key, params object[] args)
            => Language.GetTextValue(Prefix + key, args);

        public static string[] Lines(string key) => Get(key).Split('\n');

        public static string[] Lines(string key, params object[] args) => Get(key, args).Split('\n');
    }
}
