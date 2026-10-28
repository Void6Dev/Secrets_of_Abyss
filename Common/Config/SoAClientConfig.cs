using System.ComponentModel;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace SoA.Common.Config
{
    // Клиентские настройки игрока: у каждого свои, на других игроков не влияют
    public class SoAClientConfig : ModConfig
    {
        public override ConfigScope Mode => ConfigScope.ClientSide;

        public static SoAClientConfig Instance => ModContent.GetInstance<SoAClientConfig>();

        // Все толчки камеры мода идут через ScreenShake.Punch и смотрят на этот флаг
        [DefaultValue(true)]
        public bool ScreenShake { get; set; }

        // Болото у деревни на сваях: сила дымки, тумана, грейда и лучей (SwampHazeFx)
        // и живности в воздухе (SwampAmbience), в процентах
        [Header("Atmosphere")]
        [Range(0, 100)]
        [Increment(5)]
        [Slider]
        [DefaultValue(100)]
        public int SwampAtmosphere { get; set; }

        // Густой лес на заднике болота (SwampBackdrop)
        [DefaultValue(true)]
        public bool SwampBackdrop { get; set; }

        // Вязкая рябь, ряска и пузыри на болотном озере (SwampWaterSurface)
        [DefaultValue(true)]
        public bool SwampWaterSurface { get; set; }

        // Вываживание (FishingFight). Выключено — подсечка сразу отдаёт улов, как в ванилле.
        // Схватку ведёт клиент владельца поплавка, поэтому настройка клиентская
        [Header("Fishing")]
        [DefaultValue(true)]
        public bool FishingFights { get; set; }

        // Заброс с замахом и шкалой силы (FishingCastPlayer). Выключено — удочка бросает
        // сразу по клику, как в ванилле. Ввод локальный, поэтому настройка клиентская
        [DefaultValue(true)]
        public bool ChargedCasts { get; set; }

        // Инерция, плавучесть и течения в воде Прилива (TideWaterFeelPlayer, TideCurrents).
        // Меняет только движение своего персонажа: позицию игра и так шлёт от владельца
        [Header("Experimental")]
        [DefaultValue(false)]
        public bool ExperimentalWaterPhysics { get; set; }
    }
}
