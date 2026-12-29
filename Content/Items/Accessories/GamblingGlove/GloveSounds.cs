using Terraria.Audio;

namespace SoADev.Content.Items.Accessories
{
    // Все звуки Перчатки азарта в одном месте: громкость и подмена правятся здесь.
    // Сырые дубли и нарезка — ~/Programs/sfxgen/out/glove_el1 (вне репозитория)
    public static class GloveSounds
    {
        private const string Folder = "SoADev/Assets/Sounds/Glove/";

        // Ставка
        public static readonly SoundStyle Open = new(Folder + "GloveOpen") { Volume = 0.8f };
        public static readonly SoundStyle Deal = new(Folder + "GloveDeal") { Volume = 0.45f };
        public static readonly SoundStyle Lock = new(Folder + "GloveLock") { Volume = 0.6f };
        public static readonly SoundStyle Tick = new(Folder + "GloveTick", 1, 3) { Volume = 0.5f, PitchVariance = 0.08f, MaxInstances = 4 };
        public static readonly SoundStyle Chip = new(Folder + "GloveChip") { Volume = 0.75f };
        public static readonly SoundStyle Fold = new(Folder + "GloveFold") { Volume = 0.55f };

        // Шарик
        public static readonly SoundStyle Roll = new(Folder + "GloveRoll") { Volume = 0.6f, IsLooped = true };
        public static readonly SoundStyle Deflect = new(Folder + "GloveDeflect") { Volume = 0.6f, MaxInstances = 3 };
        public static readonly SoundStyle Hop = new(Folder + "GloveHop", 1, 2) { Volume = 0.8f, MaxInstances = 2 };
        public static readonly SoundStyle Settle = new(Folder + "GloveSettle") { Volume = 0.7f };

        // Исход
        public static readonly SoundStyle Jackpot = new(Folder + "GloveJackpot") { Volume = 0.85f };
        public static readonly SoundStyle Win = new(Folder + "GloveWin") { Volume = 0.85f };
        public static readonly SoundStyle Miss = new(Folder + "GloveMiss") { Volume = 0.7f };
        public static readonly SoundStyle Crack = new(Folder + "GloveCrack") { Volume = 0.75f };
        public static readonly SoundStyle Shatter = new(Folder + "GloveShatter") { Volume = 0.85f };
        public static readonly SoundStyle Resume = new(Folder + "GloveResume") { Volume = 0.6f };

        // После ставки
        public static readonly SoundStyle CritCard = new(Folder + "GloveCritCard") { Volume = 0.5f, PitchVariance = 0.2f, MaxInstances = 2 };
        public static readonly SoundStyle Creak = new(Folder + "GloveCreak") { Volume = 0.6f };
        public static readonly SoundStyle Yank = new(Folder + "GloveYank") { Volume = 0.7f };
        public static readonly SoundStyle Ready = new(Folder + "GloveReady") { Volume = 0.6f };
    }
}
