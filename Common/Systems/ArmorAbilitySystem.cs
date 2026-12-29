using System.Collections.Generic;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Common.Systems
{
    // Клавиша способности комплекта брони, одна на все комплекты мода
    public class ArmorAbilitySystem : ModSystem
    {
        public static ModKeybind Key { get; private set; }

        public override void Load() => Key = KeybindLoader.RegisterKeybind(Mod, "ArmorAbility", Keys.F);

        public override void Unload() => Key = null;

        // Клавиша, назначенная сейчас, — для подсказок. Бонус комплекта считает и сервер, а клавиш у него нет
        public static string KeyName()
        {
            if (Main.dedServ)
                return "-";
            List<string> keys = Key?.GetAssignedKeys();
            return keys is { Count: > 0 } ? keys[0] : "-";
        }
    }
}
