using System.ComponentModel;
using Terraria.ModLoader;
using Terraria.ModLoader.Config;

namespace SoADev.Common.Config
{
    // Клиентские настройки игрока: у каждого свои, на других игроков не влияют
    // Своей настройки у задников нет: их, как ванильные, убирает «Фон: выкл.» в настройках видео (Main.BackgroundEnabled)
    [ConfigWindow]
    public class SoAClientConfig : ModConfig
    {
        public override ConfigScope Mode => ConfigScope.ClientSide;

        public static SoAClientConfig Instance => ModContent.GetInstance<SoAClientConfig>();

        // Все толчки камеры мода идут через ScreenShake.Punch и смотрят на этот флаг
        [Header("Graphics")]
        [ConfigPanel]
        [DefaultValue(true)]
        public bool ScreenShake { get; set; }

        // Кадрирование и толчки зума в бою с боссом (CameraFocusFx)
        [ConfigPanel]
        [DefaultValue(true)]
        public bool CinematicCamera { get; set; }

        // Шторм по фазам боя: небо, дождь, молнии (KingCrabStorm). Только картинка
        [ConfigPanel]
        [DefaultValue(true)]
        public bool BossWeather { get; set; }

        // Эффекты на весь экран. В бою: мир колышется за стенкой воздушного купола, кадр удара, вспышка
        // и цветокоррекция в сцене смерти (FinaleScreenFx), волна-преломление рёва и тяжёлых ударов
        // (RoarShockwaveFx), капли на экране после стены прилива.
        // Вне боя: волна рога (HornWaveFx), утопленник (DrownedScreenFx), охота чудовища (DeepBeastScreenFx),
        // круг вязкого времени Перчатки азарта (GloveTimeFx)
        [ConfigPanel]
        [DefaultValue(true)]
        public bool BossScreenEffects { get; set; }

        // Сила вспышек в бою с боссом, в процентах: молнии шторма, вспышка последнего удара,
        // крупные вспышки ударов и переходов фаз. 0 — вспышек нет (светочувствительность)
        [Range(0, 100)]
        [Increment(10)]
        [Slider]
        [ConfigSlider]
        [ConfigPanel]
        [DefaultValue(100)]
        public int FlashIntensity { get; set; }

        // Насколько плывёт экран под Вивидой (DrunkScreenFx), в процентах. 0 — картинка ровная,
        // бонусы зелья остаются: многих от такой качки мутит
        [Range(0, 100)]
        [Increment(10)]
        [Slider]
        [ConfigSlider]
        [ConfigPanel]
        [DefaultValue(100)]
        public int DrunkScreen { get; set; }

        // Множитель яркости вспышек 0..1 для кода эффектов
        public static float FlashScale => Terraria.Main.dedServ ? 0f : Instance.FlashIntensity / 100f;
        // Полноэкранные эффекты (искажение волной рёва, кадр удара, цветокоррекция) разрешены
        public static bool ScreenFx => !Terraria.Main.dedServ && Instance.BossScreenEffects;

        // Своё окно разговора со Смотрительницей маяка (KeeperDialogue): рамка, портрет,
        // текст по буквам с тиканьем часов. Выключено — ванильное окно, как у всех жителей
        [Header("Interface")]
        [ConfigPanel]
        [DefaultValue(true)]
        public bool KeeperDialogue { get; set; }

        // Болото у деревни на сваях: сила дымки, тумана, грейда и лучей (SwampHazeFx)
        // и живности в воздухе (SwampAmbience), в процентах
        [Header("Atmosphere")]
        [Range(0, 100)]
        [Increment(5)]
        [Slider]
        [ConfigSlider]
        [ConfigPanel]
        [DefaultValue(100)]
        public int SwampAtmosphere { get; set; }

        // Вязкая рябь, ряска и пузыри на болотном озере (SwampWaterSurface)
        [ConfigPanel]
        [DefaultValue(true)]
        public bool SwampWaterSurface { get; set; }

        // Живность и редкие моменты: стаи рыб и прыгуны (TideFishSchools), садовые угри (GardenEels), чудовище в толще (DeepBeast),
        // колокол, затишье в болоте и прочее (AmbientMoments)
        [ConfigPanel]
        [DefaultValue(true)]
        public bool AmbientLife { get; set; }

        // Вываживание (FishingFight). Выключено — подсечка сразу отдаёт улов, как в ванилле.
        // Схватку ведёт клиент владельца поплавка, поэтому настройка клиентская
        [Header("Fishing")]
        [ConfigPanel]
        [DefaultValue(true)]
        public bool FishingFights { get; set; }

        // Заброс с замахом и шкалой силы (FishingCastPlayer). Выключено — удочка бросает
        // сразу по клику, как в ванилле. Ввод локальный, поэтому настройка клиентская
        [ConfigPanel]
        [DefaultValue(true)]
        public bool ChargedCasts { get; set; }

        // Пропуск таймера возрождения прыжком, когда рядом нет угрозы (RespawnSkipPlayer,
        // бэкпорт 1.4.5.7). Возрождение решает клиент, поэтому настройка клиентская
        [Header("QualityOfLife")]
        [ConfigPanel]
        [DefaultValue(true)]
        public bool RespawnSkip { get; set; }

        // Запись бестиария обычного врага открывается целиком после первого убийства (BestiaryQuickUnlock).
        // Меняет только то, что показывает свой бестиарий: счётчик убийств мира не трогаем
        [ConfigPanel]
        [DefaultValue(true)]
        public bool BestiaryOneKill { get; set; }

        // Инерция, плавучесть и течения в воде Ничьего берега (TideWaterFeelPlayer, TideCurrents).
        // Меняет только движение своего персонажа: позицию игра и так шлёт от владельца
        [Header("Experimental")]
        [ConfigPanel]
        [DefaultValue(false)]
        public bool ExperimentalWaterPhysics { get; set; }
    }
}
