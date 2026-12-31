using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;

namespace SoADev.Content.NPCs.Bosses
{
    // Узоры Полярной звезды: где какая звезда в каждый тик. Всё считается из времени и зерна, поэтому на всех машинах
    // небо одно и то же и по сети не ходит ни одного снаряда. Об игре здесь ничего: файл собирает и проверочный стенд,
    // который ищет, есть ли где пройти.
    // Время — доли песни (168 в минуту), с сильной доли. Семь частей (сами узоры — PoleDance.Parts.cs):
    //   спирали   — с полюса сходят рукава, два навстречу друг другу;
    //   стрелки   — созвездия на бусинах границы, потом граница раскрывается: вылетел с одного края — влетел с другого.
    //               Две стрелки сходятся, и из смыкающейся доли уйти можно только так;
    //   отражение — цветы и венки, а по ту сторону полюса у игрока второе сердце: беречь надо оба;
    //   стоп-кадр — всё, что летит, шагает: рывок в долю — и стоит до следующей;
    //   он сам    — созвездие скитальца во весь круг проходит насквозь и переступает через игрока;
    //   теснота   — круг сжимается, звёзды мечутся от стенки к стенке, по кругу ползёт одна стрелка;
    //   отмотка   — галактика раскручивается, замирает, и ночь идёт назад: каждая звезда возвращается своим же путём.
    // Координаты — от полюса, px.
    internal sealed partial class PoleDance
    {
        internal const float Beat = 3600f / 168f;       // тиков в доле
        internal const float Edge = 526f, Tight = 330f; // граница, она же в тесноте
        internal const float Core = 30f;                // сам полюс жжётся
        internal const float HitSmall = 8f, HitBig = 11f, HitBeam = 6f, HitJoint = 13f;
        internal const float Length = 208f;             // долей
        private const float Bites = 0.6f;               // тусклее этого звезда ещё или уже не ранит

        // С какой доли идёт часть; последнее число — конец
        internal enum Part { Spirals, Hands, Mirror, Steps, Giant, Tight, Rewind }
        internal const int Parts = 7;
        private static readonly float[] Starts = { 0f, 16f, 48f, 80f, 112f, 144f, 176f, Length };
        private const float Lead = 2f, Trail = 11f;     // за столько долей до начала и после конца части её звёзды уже и ещё живы

        private enum Kind : byte { Out, In, Line, Galaxy, Through, Step, Row, Burst, Bounce }

        internal struct Shot
        {
            internal float Born, Life, Angle, Speed, Curve, Hue;
            internal float To;          // Line — куда бежит, Bounce — на сколько отскакивает: радианы на границе; Row — куда ползёт ряд
            internal Vector2 From;      // Row, Burst
            internal byte Size;
            internal byte Form;
        }

        // Стена: отрезок, которого нельзя коснуться
        internal readonly record struct Beam(Vector2 A, Vector2 B, float Power);

        private readonly List<Shot>[] _shots = new List<Shot>[Parts];
        internal readonly float Long;                   // тиков
        internal readonly int Way;
        private readonly float _turn;
        private readonly bool _hard;
        private List<Shot> _into;

        internal PoleDance(int seed, float ticks, bool hard)
        {
            Long = ticks;
            Way = seed % 2 == 0 ? 1 : -1;
            _hard = hard;
            _turn = seed * 0.618034f % 1f * MathHelper.TwoPi;
            _galaxy = (Starts[(int)Part.Rewind] + 0.5f) * Beat;
            _stop = ticks - StopBefore * Beat;
            _back = ticks - BackBefore * Beat;
            _end = ticks - BackEnd * Beat;
            for (int p = 0; p < Parts; p++)
            {
                _into = _shots[p] = new List<Shot>();
                switch ((Part)p)
                {
                    case Part.Spirals: Spirals(); break;
                    case Part.Hands: Constellations(); break;
                    case Part.Mirror: Flowers(); break;
                    case Part.Steps: Steps(); break;
                    case Part.Giant: Footfalls(); break;
                    case Part.Tight: Bouncers(); break;
                    default: Galaxy(); break;
                }
            }
        }

        private void Add(Kind form, float born, float life, float angle, float speed, float curve, float hue, int size, float to = 0f, Vector2 from = default)
            => _into.Add(new Shot { Form = (byte)form, Born = born, Life = life, Angle = angle, Speed = speed, Curve = curve, Hue = hue, Size = (byte)size, To = to, From = from });

        // ---------- Время ----------

        internal static float StartOf(Part part) => Starts[(int)part] * Beat;

        // Звёзды части p сейчас могут быть на небе
        internal bool Live(int p, float s) => s >= (Starts[p] - Lead) * Beat && s <= (Starts[p + 1] + Trail) * Beat;

        internal ReadOnlySpan<Shot> Shots(int p) => CollectionsMarshal.AsSpan(_shots[p]);

        private static float Ramp(float t, float from, float to) => MathHelper.Clamp((t - from) / (to - from), 0f, 1f);
        private static float Ease(float t) => t * t * (3f - 2f * t);

        // Стоп-кадр: рывок в первую треть доли, дальше стоит
        private const float Leap = 0.34f;

        private static float Stepped(float s)
        {
            float u = s / Beat, n = MathF.Floor(u);
            return (n + Ease(MathF.Min(1f, (u - n) / Leap))) * Beat;
        }

        private static bool Stepping(float s) => s >= StartOf(Part.Steps) && s < StartOf(Part.Giant);

        // Стоп-кадр держит и небо: оно тоже поворачивается рывками
        internal static float SkyClock(float s) => Stepping(s) ? Stepped(s) : s;
        internal static float Frozen(float s) => Stepping(s) ? 0.55f * Hint(s) : 0f;

        // Всё стоит: 0 — ещё шагает, 1 — замерло и ждёт доли; и миг, когда следующий шаг уже сделан
        internal static float Hint(float s) => Ramp(s / Beat % 1f, Leap, Leap + 0.15f);
        internal static float NextStep(float s) => (MathF.Floor(s / Beat) + 1f + Leap) * Beat;

        // ---------- Граница ----------

        internal static float EdgeAt(float s)
        {
            float b = s / Beat, tight = Starts[(int)Part.Tight], free = Starts[(int)Part.Rewind];
            return MathHelper.Lerp(Edge, Tight, Ease(Ramp(b, tight, tight + 4f)) * (1f - Ease(Ramp(b, free - 4f, free))));
        }

        // Граница раскрыта: наружу — значит внутрь с другой стороны. Доля раскрытия; пускает только раскрытая целиком
        internal static float Opened(float s) => Ramp(s / Beat, PortalFrom - 1f, PortalFrom) * (1f - Ramp(s / Beat, PortalTo, PortalTo + 1f));
        internal static bool Portal(float s) => Opened(s) >= 1f;

        // Второе сердце, 0..1; ранят его, когда оно проявилось целиком
        internal static float Mirrored(float s) => Ramp(s / Beat, MirrorFrom - 2f, MirrorFrom) * (1f - Ramp(s / Beat, MirrorTo, MirrorTo + 0.5f));

        // Эта звезда сейчас стоит и ждёт доли: видно, куда она шагнёт
        internal static bool Steps(in Shot shot) => (Kind)shot.Form is Kind.Step or Kind.Row;

        // ---------- Где звезда ----------

        // Где звезда в тик s и насколько горит; false — её ещё или уже нет
        internal bool Place(in Shot shot, float s, out Vector2 at, out float power)
        {
            at = Vector2.Zero;
            power = 0f;
            var form = (Kind)shot.Form;
            float age = (form switch { Kind.Galaxy => Night(s), Kind.Step => Stepped(s), _ => s }) - shot.Born;
            if (age < 0f || age >= shot.Life || form == Kind.Galaxy && s > _back && shot.Born < _stop - RewindBack * Beat)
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
                case Kind.Through:
                {
                    // Ушла за край — и летит дальше, но уже с другого края
                    float radius = shot.Speed * age;
                    at = On(shot.Angle + shot.Curve * age) * (radius < Edge ? radius : radius - 2f * Edge);
                    power = MathF.Min(1f, (shot.Life - age) / 16f);
                    return true;
                }
                case Kind.Row:
                {
                    float u = age / Beat, n = MathF.Floor(u), leap = Ease(MathF.Min(1f, (u - n) / Leap));
                    bool slide = (int)n % 2 == 0;
                    float slides = MathF.Floor((n + 1f) / 2f) + (slide ? leap : 0f), falls = MathF.Floor(n / 2f) + (slide ? 0f : leap);
                    at = shot.From + new Vector2(shot.To * slides, RowGap * falls);
                    power = MathF.Min(Rim(at, Edge), MathF.Min(u / 0.9f, (shot.Life - age) / Beat));
                    return power > 0f;
                }
                case Kind.Burst:
                    at = shot.From + On(shot.Angle) * (shot.Speed * age);
                    power = MathF.Min(Rim(at, EdgeAt(s)), MathF.Min(age / Beat, (shot.Life - age) / 14f));
                    return power > 0f;
                case Kind.Bounce:
                {
                    float hop = 2f * Tight * MathF.Abs(MathF.Sin(shot.To / 2f)) / shot.Speed, u = MathF.Max(0f, age - BounceWait) / hop, n = MathF.Floor(u);
                    at = Vector2.Lerp(On(shot.Angle + n * shot.To), On(shot.Angle + (n + 1f) * shot.To), u - n) * (Tight - 10f);
                    power = MathF.Min(MathF.Min(1f, age / BounceWait), (shot.Life - age) / 20f);
                    return true;
                }
                default:
                {
                    float radius = shot.Speed * age;
                    at = On(shot.Angle + shot.Curve * age) * radius;
                    power = MathF.Min(1f, (EdgeAt(s) - radius) / 16f);
                    return power > 0f;
                }
            }
        }

        private static float Rim(Vector2 at, float edge) => MathHelper.Clamp((edge - at.Length()) / 16f, 0f, 1f);

        private static Vector2 On(float angle) => new(MathF.Cos(angle), MathF.Sin(angle));

        // Расстояние до ближайшего, что ранит, за вычетом его размера: меньше нуля — задело
        internal float Clearance(float s, Vector2 point)
        {
            float best = point.Length() - Core;
            for (int p = 0; p < Parts; p++)
            {
                if (!Live(p, s))
                    continue;
                foreach (ref readonly Shot shot in Shots(p))
                {
                    if (Place(shot, s, out Vector2 at, out float power) && power >= Bites)
                        best = MathF.Min(best, Vector2.Distance(at, point) - (shot.Size > 3 ? HitBig : HitSmall));
                }
            }
            Span<Beam> beams = stackalloc Beam[MostBeams];
            foreach (ref readonly Beam beam in beams[..Beams(s, beams)])
            {
                if (beam.Power >= Bites)
                    best = MathF.Min(best, FromLine(point, beam.A, beam.B) - HitBeam);
            }
            Span<Vector2> joints = stackalloc Vector2[VoidWanderer.StarCount];
            foreach (Vector2 joint in joints[..Giant(s, joints, out _, out _)])
                best = MathF.Min(best, Vector2.Distance(joint, point) - HitJoint);
            return best;
        }

        private static float FromLine(Vector2 point, Vector2 a, Vector2 b)
        {
            Vector2 way = b - a;
            float along = MathHelper.Clamp(Vector2.Dot(point - a, way) / MathF.Max(1f, way.LengthSquared()), 0f, 1f);
            return Vector2.Distance(point, a + way * along);
        }
    }
}
