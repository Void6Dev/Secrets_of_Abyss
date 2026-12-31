using System;
using Microsoft.Xna.Framework;

namespace SoADev.Content.NPCs.Enemies
{
    // Раскадровка замаха. Хвост работает как кнут: корень идёт первым, жало отстаёт на две позы, перелетает цель,
    // оседает и натягивается назад, как тетива. Поз мало, выдержки неровные: медленно сжался, быстро хлестнул, долго тянет.
    // Длина замаха — сумма выдержек, отдельной константы у неё нет
    internal partial class Stingray
    {
        // Лист 206x140 на кадр, пиксели 2x2, головой влево. Исходник — Docs/art_refs/stingray/Stingray.aseprite,
        // генератор — ~/.cache/soa-art/stingray (build.py). Точки ниже сняты с той же модели (code.py)
        private const int FrameCount = 19;
        private const int SwimFrames = 6;
        private const int GatherFrame = 6;       // сжался: хвост вниз, нос вверх
        private const int WhipLowFrame = 7;      // корень пошёл вверх, жало ещё внизу
        private const int WhipHighFrame = 8;     // хвост столбом, кончик заломлен назад
        private const int OverFrame = 9;         // перелёт: жало клюёт перед головой
        private const int AimFrame = 10;         // осадка
        private const int TenseFrame = 11;       // петля отходит назад
        private const int CockFrame = 12;        // взведён до упора
        private const int CockShakeFrame = 13;   // дрожь натянутого хвоста
        private const int StrikeFrame = 14;      // срыв: хвост вытянут в струну
        private const int HoldFrame = 15;
        private const int ReboundFrame = 16;     // кончик вскинуло отдачей
        private const int FallFrame = 17;        // корень уже лёг, кончик догоняет
        private const int SettleFrame = 18;
        private const int FrameWidth = 206;

        private static readonly Vector2 BodyOrigin = new(82f, 86f);
        private static readonly Vector2 SwimMiddle = new(117f, 80f);
        private static readonly Vector2 StrikeTip = new(2f, 71f);
        private static readonly Vector2 HoldTip = new(23f, 65f);
        private const float StrikeDip = 0.15f;   // вытянутое жало смотрит чуть ниже головы, рад

        // Хвост от корня к жалу на кадрах 6–14: семь точек и остриё
        private static readonly Vector2[][] Tail =
        [
            [new(107, 81), new(119, 81), new(130, 84), new(140, 89), new(149, 95), new(158, 100), new(169, 102), new(190, 102)], // gather
            [new(108, 79), new(115, 70), new(123, 61), new(134, 54), new(146, 50), new(159, 50), new(169, 54), new(188, 63)], // whip1
            [new(107, 78), new(108, 68), new(105, 58), new(104, 49), new(106, 38), new(113, 29), new(125, 22), new(145, 14)], // whip2
            [new(107, 76), new(107, 65), new(98, 59), new(85, 57), new(71, 60), new(59, 67), new(49, 77), new(35, 93)], // over
            [new(107, 77), new(108, 67), new(104, 58), new(97, 51), new(86, 49), new(73, 50), new(61, 55), new(43, 65)], // aim
            [new(107, 79), new(113, 69), new(114, 58), new(111, 49), new(102, 43), new(89, 42), new(76, 45), new(56, 53)], // tense
            [new(106, 82), new(117, 73), new(122, 61), new(123, 50), new(117, 41), new(106, 36), new(91, 38), new(71, 45)], // cock
            [new(106, 82), new(118, 74), new(124, 63), new(126, 51), new(120, 42), new(108, 39), new(93, 42), new(74, 50)], // cock2
            [new(110, 79), new(105, 68), new(91, 63), new(74, 62), new(57, 63), new(40, 65), new(23, 68), new(2, 71)], // strike
        ];

        private readonly record struct Beat(int Frame, int Ticks);

        private static readonly Beat[] ShotWindupClip =
        [
            new(GatherFrame, 9), new(WhipLowFrame, 3), new(WhipHighFrame, 3), new(OverFrame, 5), new(AimFrame, 7),
            new(TenseFrame, 8), new(CockFrame, 9), new(CockShakeFrame, 3), new(CockFrame, 3), new(CockShakeFrame, 2)
        ];

        private static readonly Beat[] StingWindupClip =
        [
            new(GatherFrame, 7), new(WhipLowFrame, 2), new(WhipHighFrame, 3), new(OverFrame, 4), new(TenseFrame, 6),
            new(CockFrame, 5), new(CockShakeFrame, 3)
        ];

        private static readonly Beat[] StingClip = [new(StrikeFrame, StrikeTicks), new(HoldFrame, 12), new(ReboundFrame, 4)];

        // Дальше последней позы клипа — обычное плавание
        private static readonly Beat[] AfterShotClip =
            [new(StrikeFrame, 3), new(HoldFrame, 6), new(ReboundFrame, 5), new(FallFrame, 6), new(SettleFrame, 6)];
        private static readonly Beat[] AfterStingClip = [new(FallFrame, 6), new(SettleFrame, 7)];

        private static readonly int ShotWindupTicks = Length(ShotWindupClip);
        private static readonly int StingWindupTicks = Length(StingWindupClip);
        private static readonly int StingTicks = Length(StingClip);
        private const int StrikeTicks = 4;

        private static int Length(Beat[] clip)
        {
            int ticks = 0;
            foreach (Beat beat in clip)
                ticks += beat.Ticks;
            return ticks;
        }

        // Кадр клипа на такте elapsed; held — сколько тиков он уже стоит. -1 — клип кончился
        private static int FrameAt(Beat[] clip, int elapsed, out int held)
        {
            held = Math.Max(elapsed, 0);
            foreach (Beat beat in clip)
            {
                if (held < beat.Ticks)
                    return beat.Frame;
                held -= beat.Ticks;
            }
            return -1;
        }

        // Точка хвоста на кадре: along 0 — корень, 1 — остриё
        private static Vector2 TailPoint(int frame, float along)
        {
            Vector2[] tail = Tail[Math.Clamp(frame - GatherFrame, 0, Tail.Length - 1)];
            float place = MathHelper.Clamp(along, 0f, 1f) * (tail.Length - 1);
            int i = Math.Min((int)place, tail.Length - 2);
            return Vector2.Lerp(tail[i], tail[i + 1], place - i);
        }
    }
}
