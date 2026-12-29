using System;
using System.Reflection;
using System.Threading;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Dev
{
    // Версия для людей и версия автора — один и тот же мод под разными именами: вместе они дважды
    // меняют игру и дважды строят берег. Поэтому остаётся та, которую включили последней, а сборка
    // в игре тоже включает мод. Собрали SoA при работающей этой версии — выключаемся на выгрузке,
    // до новой загрузки. Собрали эту при работающей SoA — выключаем SoA и начинаем загрузку заново
    public class TwinGuard : ILoadable
    {
        private const string PlayersMod = "SoA";
        private const int LoadModsMenu = 10002; // Interface.loadModsID: экран, с которого tModLoader грузит моды
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private string _ownName;

        public void Load(Mod mod)
        {
            _ownName = mod.Name;
            if (!ModLoader.HasMod(PlayersMod))
                return;

            if (RestartWithoutPlayersMod())
                throw new OperationCanceledException($"{PlayersMod} is disabled, loading again with {mod.Name} only.");

            throw new Exception($"{mod.Name} and {PlayersMod} are the same mod and can't run together. Disable {PlayersMod} in the mod list, then enable {mod.Name} again.");
        }

        // Сюда попадаем, только если загрузились одни: значит, SoA включили уже после нас
        public void Unload()
        {
            if (IsEnabled(PlayersMod) == true)
                Disable(_ownName);
        }

        // Идём путём кнопки «Отмена» на экране загрузки: tModLoader сам всё выгружает и не показывает ошибку,
        // а после этого открываем экран загрузки ещё раз. На сервере такого экрана нет
        private static bool RestartWithoutPlayersMod()
        {
            if (Main.dedServ)
                return false;

            object loadScreen = typeof(ModLoader).Assembly.GetType("Terraria.ModLoader.UI.Interface")?.GetField("loadMods", Any)?.GetValue(null);
            var cancel = loadScreen?.GetType().GetField("_cts", Any)?.GetValue(loadScreen) as CancellationTokenSource;
            FieldInfo afterLoad = typeof(ModLoader).GetField("OnSuccessfulLoad", Any);
            if (cancel == null || afterLoad == null || !Disable(PlayersMod))
                return false;

            Action loadAgain = () => Main.QueueMainThreadAction(() => Main.menuMode = LoadModsMenu);
            afterLoad.SetValue(null, loadAgain);
            cancel.Cancel();
            return true;
        }

        private static bool Disable(string modName)
        {
            typeof(ModLoader).GetMethod("DisableMod", Any)?.Invoke(null, new object[] { modName });
            return IsEnabled(modName) == false;
        }

        // null — в этой версии tModLoader такого метода нет
        private static bool? IsEnabled(string modName)
            => typeof(ModLoader).GetMethod("IsEnabled", Any)?.Invoke(null, new object[] { modName }) as bool?;
    }
}
