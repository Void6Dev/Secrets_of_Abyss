using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace SoADev.Content.NPCs.Bosses
{
    // Узоры Полярной звезды: где какая звезда в каждый тик. Всё считается из времени и зерна, поэтому на всех машинах
    // небо одно и то же и по сети не ходит ни одного снаряда. Об игре здесь ничего: файл собирает и проверочный стенд,
    // который ищет, есть ли где пройти.
    // Время — доли песни (168 в минуту), с сильной доли. Четыре части:
    //   спирали   — с полюса сходят рукава, два навстречу друг другу;
    //   созвездия — между бусинами границы чертится звёздчатый многоугольник, потом по его линиям бегут звёзды;
    //   цветы     — кольца-цветы раскрываются с полюса, навстречу им с границы сходятся венки;
    //   отмотка   — галактика раскручивается, замирает, и ночь идёт назад: каждая звезда возвращается своим же путём.
    // Координаты — от полюса, px.
    internal sealed class PoleDance
    {
        internal const float Beat = 3600f / 168f;       // тиков в доле
        internal const float Edge = 526f;
        internal const float Core = 30f;                // сам полюс жжётся
        internal const float HitSmall = 8f, HitBig = 11f;

        private const float FiguresFrom = 12f, FlowersFrom = 28f, GalaxyFrom = 44f;     // доли
        internal const float Least = 54f;               // короче, долей, танец не бывает
        private const float FigureEvery = 4f, FigureDraw = 2f, FigureRun = 3.6f, FigureSpin = 0.0016f;
        private const float StopBefore = 7f, StopLong = 1.5f, BackBefore = 4.5f, BackEnd = 1f;      // долей до конца

        private enum Kind : byte { Out, In, Line, Galaxy }

        internal struct Shot
        {
            internal float Born, Life, Angle, Speed, Curve, Hue;
            internal float To;          // Line: куда бежит, радианы на границе
            internal byte Size;
            internal byte Form;
        }

        // Фигура второй части: вершины на границе, линии через Step
        internal readonly record struct Figure(float From, int Points, int Step, float Angle, float Spin);

        internal readonly List<Shot> Shots = new();
        internal readonly Figure[] Figures = new Figure[4];
        internal readonly float Long;                   // тиков
        internal readonly int Way;

        private readonly float _galaxy, _stop, _back, _end, _peak;

        internal PoleDance(int seed, float ticks, bool hard)
        {
            Long = ticks;
            Way = seed % 2 == 0 ? 1 : -1;
            float turn = seed * 0.618034f % 1f * MathHelper.TwoPi;
            _galaxy = GalaxyFrom * Beat;
            _stop = ticks - StopBefore * Beat;
            _back = ticks - BackBefore * Beat;
            _end = ticks - BackEnd * Beat;
            _peak = _stop + StopLong * Beat / 2f;
            Spirals(turn, hard ? 8 : 7);
            Constellations(turn);
            Flowers(turn, hard ? 50 : 45, hard ? 22 : 18);
            Galaxy(turn, hard ? 8 : 7);
        }

        private void Add(Kind form, float born, float life, float angle, float speed, float curve, float hue, int size, float to = 0f)
            => Shots.Add(new Shot { Form = (byte)form, Born = born, Life = life, Angle = angle, Speed = speed, Curve = curve, Hue = hue, Size = (byte)size, To = to });

        private void Spirals(float turn, int arms)
        {
            const float speed = 3.1f;
            for (int e = 0; e < FiguresFrom * 2f - 1f; e++)
            {
                int way = e % 2 == 0 ? Way : -Way;
                float angle = turn + way * (e * 0.13f + 0.5f * MathF.Sin(e * 0.3f));
                for (int i = 0; i < arms; i++)
                    Add(Kind.Out, e * Beat / 2f, Edge / speed, angle + i * MathHelper.TwoPi / arms, speed, way * 0.0032f, e % 2 == 0 ? 0.25f : 0.5f, e % 4 < 2 ? 3 : 2);
            }
        }

        private void Constellations(float turn)
        {
            ReadOnlySpan<byte> points = [5, 7, 8, 9], steps = [2, 3, 3, 4];
            for (int f = 0; f < Figures.Length; f++)
            {
                int way = f % 2 == 0 ? Way : -Way;
                var figure = Figures[f] = new Figure((FiguresFrom + f * FigureEvery) * Beat, points[f], steps[f], turn + f * 1.1f, way * FigureSpin);
                float share = MathHelper.TwoPi / figure.Points, line = 2f * Edge * MathF.Sin(share * figure.Step / 2f);
                const float gap = 44f;
                int train = (int)(line * 0.6f / gap);
                float run = FigureRun * Beat;
                for (int i = 0; i < figure.Points; i++)
                    for (int k = 0; k < train; k++)
                        Add(Kind.Line, figure.From + FigureDraw * Beat + k * gap / line * run, run, figure.Angle + i * share, 1f / run, figure.Spin, 0.25f + f * 0.08f,
                            k == 0 ? 4 : 2, figure.Angle + (i + figure.Step) * share);
            }
        }

        private void Flowers(float turn, int count, int wreath)
        {
            const int petals = 5;
            for (int f = 0; f < 7; f++)
            {
                int way = f % 2 == 0 ? Way : -Way;
                float born = (FlowersFrom + f * 2f) * Beat, angle = turn + f * MathHelper.Pi / petals;
                for (int i = 0; i < count; i++)
                {
                    float at = i * MathHelper.TwoPi / count, petal = MathF.Cos(petals * at), speed = 2.9f * (1f + 0.26f * petal);
                    Add(Kind.Out, born, Edge / speed, angle + at, speed, way * 0.0016f, 0.5f - 0.17f * petal, petal > 0.9f ? 4 : 2);
                }
            }
            for (int f = 0; f < 3; f++)
            {
                const float speed = 2.5f;
                int way = f % 2 == 0 ? -Way : Way;
                for (int i = 0; i < wreath; i++)
                    Add(Kind.In, WreathAt(f), (Edge - 60f) / speed, turn + (i + f * 0.5f) * MathHelper.TwoPi / wreath, speed, way * 0.0028f, 0.25f, 3);
            }
        }

        private static float WreathAt(int f) => (FlowersFrom + 3f + f * 4f) * Beat;

        private void Galaxy(float turn, int arms)
        {
            const float speed = 4.2f, every = Beat / 2f;
            for (int e = 0; _galaxy + e * every < _stop; e++)
            {
                float t = e * every, angle = turn + Way * (t * 0.017f + 0.6f * MathF.Sin(t * 0.045f));
                for (int i = 0; i < arms; i++)
                    Add(Kind.Galaxy, _galaxy + t, Edge / speed, angle + i * MathHelper.TwoPi / arms, speed, Way * 0.002f, 0.25f + 0.25f * MathF.Abs(MathF.Sin(t * 0.03f)), e % 3 == 0 ? 4 : 2);
            }
        }

        // Время галактики: идёт, останавливается и возвращается к началу
        private float Night(float s)
        {
            if (s <= _stop)
                return s;
            float slow = MathF.Min(s - _stop, StopLong * Beat);
            float at = _stop + slow - slow * slow / (2f * StopLong * Beat), back = Back(s);
            return MathHelper.Lerp(at, _galaxy - 2f, back * back);
        }

        // Отмотано, 0..1
        internal float Back(float s) => MathHelper.Clamp((s - _back) / (_end - _back), 0f, 1f);

        // Ночь стоит, 0..1
        internal float Still(float s) => MathHelper.Clamp((s - _stop) / (StopLong * Beat), 0f, 1f) * (1f - MathHelper.Clamp((s - _back) / Beat, 0f, 1f));

        internal float StopAt => _stop;
        internal float BackAt => _back;
        internal float EndAt => _end;

        // Сколько венок уже копит свет на границе, 0..1
        internal float Wreath(float s)
        {
            for (int f = 0; f < 3; f++)
            {
                float t = (s - WreathAt(f)) / Beat + 1f;
                if (t is > 0f and < 1.4f)
                    return t < 1f ? t : 1f - (t - 1f) / 0.4f;
            }
            return 0f;
        }

        // Линии фигуры: сколько вычерчено и насколько ярко
        internal static void Lines(in Figure figure, float s, out float drawn, out float power)
        {
            float t = (s - figure.From) / Beat;
            drawn = MathHelper.Clamp(t / (FigureDraw - 0.4f), 0f, 1f);
            power = t is <= 0f or >= FigureDraw + FigureRun + 1f ? 0f : 1f - MathHelper.Clamp((t - FigureDraw - FigureRun * 0.7f) / 1.5f, 0f, 1f);
        }

        // Где звезда в тик s и насколько горит; false — её ещё или уже нет
        internal bool Place(in Shot shot, float s, out Vector2 at, out float power)
        {
            at = Vector2.Zero;
            power = 0f;
            var form = (Kind)shot.Form;
            float age = (form == Kind.Galaxy ? Night(s) : s) - shot.Born;
            if (age < 0f || age >= shot.Life)
                return false;
            switch (form)
            {
                case Kind.Line:
                {
                    float spin = shot.Curve * (s - shot.Born), way = age / shot.Life;
                    Vector2 from = On(shot.Angle + spin), to = On(shot.To + spin);
                    at = Vector2.Lerp(from, to, way) * Edge;
                    power = MathF.Min(1f, MathF.Min(way, 1f - way) * 14f);
                    return true;
                }
                case Kind.In:
                    at = On(shot.Angle + shot.Curve * age) * (Edge - shot.Speed * age);
                    power = MathF.Min(1f, MathF.Min(age / 8f, (shot.Life - age) / 16f));
                    return true;
                default:
                {
                    float radius = shot.Speed * age;
                    at = On(shot.Angle + shot.Curve * age) * radius;
                    power = MathF.Min(1f, (Edge - radius) / 16f);
                    return true;
                }
            }
        }

        private static Vector2 On(float angle) => new(MathF.Cos(angle), MathF.Sin(angle));

        // Расстояние до ближайшей звезды, за вычетом её размера: меньше нуля — задела
        internal float Clearance(float s, Vector2 point)
        {
            float best = point.Length() - Core;
            foreach (ref readonly Shot shot in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Shots))
            {
                if (Place(shot, s, out Vector2 at, out float power) && power >= 0.6f)
                    best = MathF.Min(best, Vector2.Distance(at, point) - (shot.Size > 3 ? HitBig : HitSmall));
            }
            return best;
        }
    }
}
