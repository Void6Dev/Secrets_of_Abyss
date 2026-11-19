using Terraria.Audio;
using Terraria.ID;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    // Свой набор звуков короля и свиты (~/Programs/sfxgen, Stable Audio Open; правки — tools/fx.py).
    // Вместо одного ванильного взрыва и рыка на все случаи — свой звук на каждый тип события.
    // Тон и громкость под конкретное место задаются через `with` у вызова
    public static class CrabSounds
    {
        private const string Path = "SoA/Assets/Sounds/KingCrab/";

        // Рёв морского чудища — вступление, фазы, ярость, финал. Голос короля: tools/roar.py king + tools/gameify.py shape
        // (короткий, тон падает к хвосту); KingBark — тот же голос, укороченный до рыка
        public static readonly SoundStyle KingRoar = new(Path + "KingRoar") { PitchVariance = 0.05f, MaxInstances = 1 };
        // Короткий рык-приказ: свита, прилив, разгон
        public static readonly SoundStyle KingBark = new(Path + "KingBark") { Volume = 0.9f, PitchVariance = 0.1f, MaxInstances = 1 };
        // Влажный вдох перед рёвом и приливом, вздохи
        public static readonly SoundStyle KingInhale = new(Path + "KingInhale") { Volume = 0.7f, PitchVariance = 0.05f, MaxInstances = 1 };
        // Тяжёлый удар в песок — все приземления и удары клешнёй
        public static readonly SoundStyle KingSlam = new(Path + "KingSlam") { PitchVariance = 0.1f, MaxInstances = 3 };
        public static readonly SoundStyle KingClawSnap = new(Path + "KingClawSnap") { Volume = 0.8f, PitchVariance = 0.1f, MaxInstances = 2 };
        public static readonly SoundStyle KingClawSwing = new(Path + "KingClawSwing") { Volume = 0.8f, PitchVariance = 0.1f, MaxInstances = 2 };
        // Попадание по панцирю: два случайных варианта (ElevenLabs, обрезана только тишина по краям)
        public static readonly SoundStyle KingHit = new(Path + "ShellHit", 2) { Volume = 0.5f, PitchVariance = 0.15f, MaxInstances = 3 };
        public static readonly SoundStyle KingWaveRush = new(Path + "KingWaveRush") { PitchVariance = 0.05f, MaxInstances = 2 };
        public static readonly SoundStyle KingBurrow = new(Path + "KingBurrow") { Volume = 0.8f, PitchVariance = 0.1f, MaxInstances = 2 };

        public static readonly SoundStyle KnightBlock = new(Path + "KnightBlock") { Volume = 0.7f, PitchVariance = 0.1f, MaxInstances = 2 };
        public static readonly SoundStyle KnightWarCry = new(Path + "KnightWarCry") { Volume = 0.55f, PitchVariance = 0.05f, MaxInstances = 1 };

        // ---------- ПОДЗЕМНЫЙ ЯЗЫК КОРОЛЯ: КАЖДЫЙ ТИП ВОЗДЕЙСТВИЯ — СВОЙ ЗВУК ----------
        // Ход под песком — низкий скрежет, размазанный по времени
        public static readonly SoundStyle UndergroundGrind = new(Path + "KingBurrow") { Volume = 0.5f, Pitch = -0.6f, PitchVariance = 0.15f, MaxInstances = 2 };
        // Вспучивание: глухой толчок снизу
        public static readonly SoundStyle GroundHeave = SoundID.WormDigQuiet with { Pitch = -0.25f, Volume = 0.75f, PitchVariance = 0.1f, MaxInstances = 2 };
        // Трещина идёт по блокам: сухой короткий треск
        public static readonly SoundStyle GroundCrack = SoundID.Dig with { Pitch = -0.45f, Volume = 0.55f, PitchVariance = 0.2f, MaxInstances = 2 };
        // Разрыв грунта: глубокий удар и рокот камней
        public static readonly SoundStyle GroundRupture = SoundID.DD2_OgreGroundPound with { Pitch = -0.2f, Volume = 1f, MaxInstances = 2 };
        // Панцирь выходит следом за грунтом: хитиновый удар
        public static readonly SoundStyle ShellEmerge = new(Path + "ShellHit", 2) { Pitch = -0.5f, Volume = 0.8f, PitchVariance = 0.08f, MaxInstances = 2 };

        // ---------- ПРЕДСТАВЛЕНИЕ ----------
        // Низкий удар под имя на экране. Пока собран из уже утверждённых звуков: музыкальный
        // акцент хорошо бы подобрать на слух и заменить здесь одной строкой
        public static readonly SoundStyle TitleHit = new(Path + "KingSlam") { Pitch = -0.7f, Volume = 0.85f, MaxInstances = 1 };
        public static readonly SoundStyle TitleShine = SoundID.Item29 with { Pitch = -0.35f, Volume = 0.5f, MaxInstances = 1 };

        // ---------- ПЛАВНИК-КЛЕШНЯ ----------
        public static readonly SoundStyle FinRip = new(Path + "KingClawSwing") { Pitch = -0.35f, Volume = 0.9f, MaxInstances = 3 };
        public static readonly SoundStyle FinGrind = SoundID.DD2_MonkStaffGroundMiss with { Pitch = -0.5f, Volume = 0.55f, PitchVariance = 0.15f, MaxInstances = 3 };
        public static readonly SoundStyle FinSnap = new(Path + "KingClawSnap") { Pitch = 0.2f, Volume = 0.75f, MaxInstances = 3 };

        // ---------- ПАЛАДИН: МЕТАЛЛ И ЗЕМЛЯ ----------
        public static readonly SoundStyle KnightStep = SoundID.Dig with { Pitch = 0.35f, Volume = 0.3f, PitchVariance = 0.25f, MaxInstances = 2 };
        public static readonly SoundStyle KnightDrag = SoundID.DD2_MonkStaffGroundImpact with { Pitch = -0.1f, Volume = 0.45f, PitchVariance = 0.1f, MaxInstances = 2 };
        public static readonly SoundStyle KnightRush = SoundID.DD2_MonkStaffSwing with { Pitch = -0.4f, Volume = 0.8f, MaxInstances = 2 };
        public static readonly SoundStyle KnightWallHit = SoundID.DD2_OgreGroundPound with { Pitch = 0.45f, Volume = 0.8f, MaxInstances = 2 };

        // ---------- МАГ: ВОДА ----------
        public static readonly SoundStyle MageCharge = SoundID.DD2_DarkMageCastHeal with { Pitch = 0.2f, Volume = 0.6f, MaxInstances = 2 };
        public static readonly SoundStyle MageBreak = SoundID.DD2_WitherBeastCrystalImpact with { Pitch = 0.25f, Volume = 0.8f, MaxInstances = 2 };
        public static readonly SoundStyle GeyserWarn = SoundID.SplashWeak with { Pitch = -0.4f, Volume = 0.55f, MaxInstances = 2 };
        public static readonly SoundStyle GeyserBurst = SoundID.Item96 with { Pitch = -0.3f, Volume = 0.9f, MaxInstances = 3 };
        public static readonly SoundStyle GeyserFall = SoundID.Splash with { Pitch = 0.15f, Volume = 0.5f, MaxInstances = 2 };

        public static readonly SoundStyle MageVolley = new(Path + "MageVolley") { Volume = 0.7f, PitchVariance = 0.1f, MaxInstances = 2 };
        public static readonly SoundStyle BubblePop = new(Path + "BubblePop") { Volume = 0.5f, PitchVariance = 0.2f, MaxInstances = 4 };
    }
}
