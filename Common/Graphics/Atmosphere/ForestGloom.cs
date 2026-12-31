using Microsoft.Xna.Framework;
using SoADev.Content.Biomes;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Темнота Чёрного леса одним числом: 0 — какой он нарисован, 100 — видно только то, на что падает настоящий свет.
    // Гаснет ничей свет: тление дальнего леса и ткани лозы, отсвет камня у воды, вся Большая вода, тело змея.
    // Лампы, плоды, ракушки, планктон и глаза светят как раньше
    public static class ForestGloom
    {
        public const int DefaultPercent = 0;
        private const float EdgeFade = 0.12f;       // доля леса по глубине: от порта темнеет не сразу

        public static int Percent { get; set; } = DefaultPercent;

        // Сколько ничейного света осталось, 0..1
        public static float Light => 1f - Percent / 100f;

        // То же для точки мира: порт свой свет не теряет
        public static float LightAt(int tileX, int tileY)
        {
            if (Percent == 0 || !NobodysShoreWorldData.BelowPort(tileX, tileY))
                return 1f;
            float inside = (NobodysShoreWorldData.DepthLevelAt(tileX, tileY) - 1f) / EdgeFade;
            return MathHelper.Lerp(1f, Light, MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp(inside, 0f, 1f)));
        }
    }
}
