using System.ComponentModel;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;
using SoADev.Common.Graphics.Atmosphere;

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

        // Темнота Чёрного леса, %. Тянуть её удобнее в самой игре: /soaforest dark (ForestGloomSlider)
        [Range(0, 100)]
        [Slider]
        [ConfigSlider]
        [ConfigPanel]
        [DefaultValue(ForestGloom.DefaultPercent)]
        public int ForestDarkness { get; set; }

        public override void OnChanged() => ForestGloom.Percent = ForestDarkness;
    }
}
