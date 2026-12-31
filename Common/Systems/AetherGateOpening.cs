using System;
using Microsoft.Xna.Framework;
using SoADev.Common.Utils;

namespace SoADev.Common.Systems
{
    // Сцена открытия Врат Эфира: время и ход створ. Тайлы по нему снимает ShimmerVaultSystem (сервер или
    // одиночная игра), рисует и озвучивает AetherGateView (каждый клиент у себя).
    //
    // Ключ летит в скважину, жемчужина проворачивается, от неё по инкрустации расходится свет; жемчужина
    // рассыпается, врата лопаются поперёк, верхняя створа уходит в свод, нижняя — в пол
    public static class AetherGateOpening
    {
        // Тики от ПКМ с ключом
        public const int Seat = 38, Turn = 46, Charge = 62, Burst = 114, Part = 128, Slide = 142, Slam = 188;

        // Сдвиг, при котором створа ушла в камень целиком, арт-px (1 = 2x2 px мира): половина врат и излом стыка
        public const float FullShift = 31f;
        private const float JerkShift = 2f;
        private const int JerkTicks = 5;
        private const int TilePx = 16;
        private const int ArtPx = 2;

        // Насколько разошлась каждая створа к этому тику, арт-px. Рывок, пауза, потом ход с разгоном
        public static float ShiftAt(int age)
        {
            if (age < Part)
                return 0f;
            float jerk = JerkShift * MathHelper.Clamp((age - Part + 1) / (float)JerkTicks, 0f, 1f);
            float slide = MathHelper.Clamp((age - Slide) / (float)(Slam - Slide), 0f, 1f);
            return jerk + (FullShift - JerkShift) * SoAEasing.QuadIn(slide);
        }

        // Ушли ли обе створы из этого ряда тайлов. rows — высота врат в тайлах
        public static bool RowFree(int row, int rows, int age)
        {
            if (age >= Slam)
                return true;
            float middle = rows * TilePx / 2f;
            float fromMiddle = Math.Abs((row + 0.5f) * TilePx - middle) + TilePx / 2f;
            return ShiftAt(age) * ArtPx >= fromMiddle;
        }
    }
}
