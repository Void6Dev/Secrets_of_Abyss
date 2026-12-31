using System;
using Microsoft.Xna.Framework;

namespace SoADev.Content.NPCs.Bosses
{
    // Позы атак. Обычный ход кадров (шаг, мешок) ведёт NextFrame; атака на время забирает тело себе и
    // сама говорит, какой кадр сейчас, — по тому же Timer, по которому бьёт. Поэтому рука, бросившая звезду,
    // и сама звезда не расходятся ни на тик и ни на одной машине.
    // Поз немного, держатся неровно: замах дольше, удар — мигом.
    public partial class VoidWanderer
    {
        private const int GulpFirst = 24;       // 2: глотнул — присел
        private const int SpitFirst = 26;       // 2: сжался — выплюнул
        private const int ThrowFirst = 28;      // 3: рука в мешке — замах — бросок
        private const int StabFirst = 31;       // 3: занёс посох — всадил в мешок — вытаскивает
        private const int BowFirst = 34;        // 3: поклон со шляпой — низкий старт — торможение
        private const int UntieFirst = 37;      // 6: за узел — потянул — натянул — раскрутил — держит — дёрнул
        private const int DiveFirst = 43;       // 2: рывок вниз
        private const int LeapFirst = 45;       // 2: рывок вверх
        private const int HeaveFirst = 47;      // 2: ухватился над головой — рванул вниз
        private const int PuppetFirst = 49;     // 4: обе руки вверху — упала ближняя — дальняя — обе
        private const int PlantFirst = 53;      // 3: присел — посох в небо — держит
        private const int ClimbFirst = 56;      // 6: лезет; перекладина за три кадра
        private const int HangFirst = 62;       // 4: занёс посох — ударил; рука в мешке — вышвырнул
        private const int BraceFirst = 66;      // 2: нацелил посох — присел пружиной
        private const int LaunchFrame = 68;     // сорвался стрелой
        private const int SkidFirst = 69;       // 2: тормозит посохом — поправил шляпу

        // Кадр позы атаки; -1 — телом распоряжается обычный ход
        private int ActFrame() => State switch
        {
            EState.Walk when InCloak && _turnCalled && _turnIn <= BreachGrab => HeaveFirst,       // ухватился за мешок: сейчас рванёт (.Breach.cs)
            EState.Dash => DashAct,
            EState.Sack => SackAct,
            EState.Stars => StarsAct,
            EState.Patches => PatchesAct,
            EState.Comet => CometAct,
            EState.Cord => CordAct,
            EState.Three => ThreeAct,
            EState.Flip => FlipAct,
            EState.Sun => SunAct,
            EState.Cannons => CannonsAct,
            EState.Pole => PoleAct,
            EState.Ladder => LadderAct,
            EState.End => EndAct,
            EState.Plea => PleaAct,
            EState.Slain => SlainAct,
            EState.Spared => SparedAct,
            _ => -1,
        };

        // Кадры подряд от first, каждый держится своё число тиков; последний — до конца. t < 0 — ещё рано
        private static int Clip(float t, int first, ReadOnlySpan<byte> holds)
        {
            if (t < 0f)
                return -1;
            for (int i = 0; i < holds.Length; i++)
            {
                if (t < holds[i])
                    return first + i;
                t -= holds[i];
            }
            return first + holds.Length - 1;
        }

        // Бежит: ноги частят, пока скорость велика. t — тики бега
        private static int RunFrame(float t) => RunFirst + (int)(t < 12f ? t / 3f : 4f + (t - 12f) / 4f) % RunFrames;

        // Летит в любую сторону: вниз и вверх — свои позы, вбок бежит
        private static int FlyFrame(Vector2 way, float t)
            => Steep(way) ? (way.Y > 0f ? DiveFirst : LeapFirst) + 1 : RunFrame(t);

        private static bool Steep(Vector2 way) => MathF.Abs(way.Y) > MathF.Abs(way.X) * 0.9f;
    }
}
