using System.ComponentModel;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace SoADev.Common.Config
{
    // Клиентские настройки разработки: сюда попадает всё, что нужно только автору
    // и не должно влиять на игру у других.
    [ConfigWindow]
    public class SoADevConfig : ModConfig
    {
        public override ConfigScope Mode => ConfigScope.ClientSide;

        public static SoADevConfig Instance => ModContent.GetInstance<SoADevConfig>();

        [ConfigPanel]
        [DefaultValue(false)]
        public bool EnableDevMenu { get; set; }

        // Хитбоксы босса и его снарядов поверх мира: «что видишь — то и ранит» иначе не проверить
        [ConfigPanel]
        [DefaultValue(false)]
        public bool ShowBossHitboxes { get; set; }
    }
}
