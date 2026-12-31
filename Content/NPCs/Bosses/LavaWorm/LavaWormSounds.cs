using Terraria.Audio;

namespace SoADev.Content.NPCs.Bosses
{
    // Звуки Шлакоеда: камень снаружи, лава внутри. Собраны из заготовок sfxgen
    // (~/Programs/sfxgen/out/bosses_v1, sounds.py — рецепт каждого). Крик — замедленный пчелиный рой (slag_v2, вариант ground)
    internal static class LavaWormSounds
    {
        private const string Path = "SoADev/Assets/Sounds/LavaWorm/";

        // ---------- ЛАВА ----------
        public static readonly SoundStyle Rumble = new(Path + "Rumble") { MaxInstances = 2 };              // идёт под лавой
        public static readonly SoundStyle Boil = new(Path + "Boil") { MaxInstances = 2 };                  // сейчас вынырнет
        public static readonly SoundStyle Breach = new(Path + "Breach") { Volume = 0.65f, PitchVariance = 0.08f, MaxInstances = 3 };
        public static readonly SoundStyle Sink = new(Path + "Sink") { PitchVariance = 0.08f, MaxInstances = 2 };
        public static readonly SoundStyle Spit = new(Path + "Spit") { PitchVariance = 0.08f, MaxInstances = 3 };
        public static readonly SoundStyle Splat = new(Path + "Splat") { Volume = 0.75f, PitchVariance = 0.15f, MaxInstances = 4 };

        // ---------- ГОЛОС И КРЮЧЬЯ ----------
        // Набухает: вершина через 0,7–0,8 с, поэтому звать его надо раньше движения. Два сразу — чтобы второй крик не обрывал первый
        public static readonly SoundStyle Roar = new(Path + "Roar", 3) { Volume = 0.85f, PitchVariance = 0.05f, MaxInstances = 2 };
        public static readonly SoundStyle Inhale = new(Path + "Inhale") { PitchVariance = 0.05f, MaxInstances = 1 };
        public static readonly SoundStyle Lunge = new(Path + "Lunge") { PitchVariance = 0.05f, MaxInstances = 2 };
        public static readonly SoundStyle Grab = new(Path + "Grab") { MaxInstances = 2 };
        public static readonly SoundStyle GroundHit = new(Path + "GroundHit") { PitchVariance = 0.08f, MaxInstances = 2 };

        // ---------- КАМЕНЬ ----------
        public static readonly SoundStyle Crack = new(Path + "Crack") { PitchVariance = 0.1f, MaxInstances = 4 };
        public static readonly SoundStyle Hit = new(Path + "Hit", 3) { Volume = 0.8f, PitchVariance = 0.12f, MaxInstances = 4 };
        public static readonly SoundStyle HitBare = new(Path + "HitBare", 3) { Volume = 0.8f, PitchVariance = 0.12f, MaxInstances = 4 };
        public static readonly SoundStyle Death = new(Path + "Death") { Volume = 0.85f, MaxInstances = 1 };
    }
}
