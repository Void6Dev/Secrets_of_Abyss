using Terraria.ModLoader.Config;

namespace SoADev.Common.Config
{
    // Краски окна настроек, одни на все конфиги мода: тёмное окно, цветные плашки, золотой ползунок.
    // Иконка предмета и описание плашки — в Localization (Label с тегом [i:...], Tooltip)
    public class ConfigWindowAttribute : BackgroundColorAttribute
    {
        public ConfigWindowAttribute() : base(49, 32, 36, 216) { }
    }

    public class ConfigPanelAttribute : BackgroundColorAttribute
    {
        public ConfigPanelAttribute() : base(192, 54, 64, 192) { }
    }

    public class ConfigSliderAttribute : SliderColorAttribute
    {
        public ConfigSliderAttribute() : base(224, 165, 56, 128) { }
    }
}
