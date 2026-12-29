using Terraria.Audio;

namespace SoADev.Content.NPCs.Bosses
{
    // Свои звуки Пустотного скитальца: только пушки и лучи, остальное — ванильные. Собраны из заготовок sfxgen и синтеза
    // (~/Programs/sfxgen/out/bosses_v1, sounds.py — рецепт каждого).
    // Тон и громкость под конкретное место задаются через `with` у вызова
    internal static class WandererSounds
    {
        private const string Path = "SoADev/Assets/Sounds/Wanderer/";

        public static readonly SoundStyle CannonLock = new(Path + "CannonLock") { PitchVariance = 0.06f, MaxInstances = 4 };
        public static readonly SoundStyle CannonShot = new(Path + "CannonShot") { Volume = 0.8f, PitchVariance = 0.1f, MaxInstances = 4 };
        public static readonly SoundStyle CannonBlast = new(Path + "CannonBlast") { Volume = 0.7f, PitchVariance = 0.12f, MaxInstances = 5 };
        // Солнце копит (Hum) и бьёт лучами (SunBeams)
        public static readonly SoundStyle Hum = new(Path + "Hum") { MaxInstances = 2 };
        public static readonly SoundStyle SunBeams = new(Path + "SunBeams") { MaxInstances = 2 };
    }
}
