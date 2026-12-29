using System;

namespace SoADev.Common.Utils
{
    // Кривые плавности: t 0..1 → 0..1. In — медленный старт, Out — медленный финиш.
    // Все кривые анимаций — здесь; свои SmoothStep/Ease в файлах не заводим.
    // CircOut/CircIn на краях бесконечно круты: старт CircOut — рывок, для рук лучше CubicOut
    public static class SoAEasing
    {
        public static float QuadIn(float t) => t * t;
        public static float QuadOut(float t) => 1f - (1f - t) * (1f - t);
        public static float CubicIn(float t) => t * t * t;
        public static float CubicOut(float t) => 1f - (1f - t) * (1f - t) * (1f - t);
        // Медленно с обоих концов: скорость 0 на входе и на выходе — фазы стыкуются без рывка
        public static float SmoothStep(float t) => t * t * (3f - 2f * t);
        public static float CircIn(float t) => 1f - (float)Math.Sqrt(1f - t * t);
        public static float CircOut(float t) => (float)Math.Sqrt(1f - (t - 1f) * (t - 1f));

        // Проскакивает за 1 и возвращается: «выпрыгивание» предмета
        public static float BackOut(float t, float overshoot = 1.7f)
        {
            float u = t - 1f;
            return 1f + u * u * ((overshoot + 1f) * u + overshoot);
        }
    }
}
