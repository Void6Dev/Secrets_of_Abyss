using Terraria;
using SoADev.Content.Biomes;

namespace SoADev.Common.Systems.Fishing
{
    // Ступень рыбалки по ходу мира: с ней рыба сильнее в схватке и учит новые манёвры.
    // 0 — начало, 1 — снята первая печать, 2 — Стена Плоти, 3 — Плантера, 4 — Лунный лорд.
    // В мире без Ничьего берега первую ступень открывает сам Король-краб
    public static class FishingStage
    {
        public const int Start = 0;
        public const int FirstSeal = 1;
        public const int Hardmode = 2;
        public const int Plantera = 3;
        public const int MoonLord = 4;
        public const int Max = MoonLord;

        public static int Current
        {
            get
            {
                if (NPC.downedMoonlord)
                    return MoonLord;
                if (NPC.downedPlantBoss)
                    return Plantera;
                if (Main.hardMode)
                    return Hardmode;
                return FirstSealDone ? FirstSeal : Start;
            }
        }

        private static bool FirstSealDone => NobodysShoreWorldData.SealSites.Count > 0
            ? TideSealSystem.IsOpened(1)
            : DownedBossSystem.downedKingCrab;
    }
}
