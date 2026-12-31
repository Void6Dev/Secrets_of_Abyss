using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace SoADev.Content.NPCs.Bosses
{
    // Семь частей Полярной звезды по порядку (о них — PoleDance.cs). Доли — от начала танца
    internal sealed partial class PoleDance
    {
        // ---------- Что слышно ----------

        // Проходы великана: с какой доли, сколько долей на шаг, куда идёт.
        private static readonly (float From, float Step, int Way)[] Passes = { (112.5f, 3f, 1), (130f, 2f, -1) };

        internal enum Mark { Open, Close, Wall, Strike, Mirror, Bloom, Step, Foot, Shrink, Galaxy }

        // По долям: здесь же, рядом с самими узорами, чтобы звук не разошёлся с ними
        internal static (float Beat, Mark Mark)[] Marks => _marks ??= MakeMarks();
        private static (float, Mark)[] _marks;

        private static (float, Mark)[] MakeMarks()
        {
            var marks = new List<(float, Mark)>
            {
                (PortalFrom - 1f, Mark.Open), (PortalTo, Mark.Close),
                (HandsFrom - 2f, Mark.Wall), (HandsFrom, Mark.Strike), (SweepFrom - 2f, Mark.Wall), (SweepFrom, Mark.Strike),
                (MirrorFrom - 2f, Mark.Mirror), (Starts[(int)Part.Tight], Mark.Shrink), (Starts[(int)Part.Rewind] + 0.5f, Mark.Galaxy),
            };
            for (int f = 0; f < FlowerCount; f++)
                marks.Add((Starts[(int)Part.Mirror] + 1f + f * 2f, Mark.Bloom));
            for (float b = Starts[(int)Part.Steps]; b < Starts[(int)Part.Giant]; b++)
                marks.Add((b, Mark.Step));
            foreach ((float from, float step, _) in Passes)
            {
                for (int n = 0; FootAt(n) <= Edge; n++)
                {
                    if (FootAt(n) >= -Edge)
                        marks.Add((from + n * step, Mark.Foot));
                }
            }
            return marks.ToArray();
        }

        // ---------- 1. Спирали ----------

        private void Spirals()
        {
            const float speed = 3.1f;
            int arms = _hard ? 8 : 7, last = (int)(Starts[(int)Part.Hands] * 2f) - 1;
            for (int e = 0; e < last; e++)
            {
                int way = e % 2 == 0 ? Way : -Way;
                float angle = _turn + way * (e * 0.13f + 0.5f * MathF.Sin(e * 0.3f));
                for (int i = 0; i < arms; i++)
                    Add(Kind.Out, e * Beat / 2f, Edge / speed, angle + i * MathHelper.TwoPi / arms, speed, way * 0.0032f, e % 2 == 0 ? 0.25f : 0.5f, e % 4 < 2 ? 3 : 2);
            }
        }

        // ---------- 2. Созвездия, потом стрелки ----------

        private const float FiguresFrom = 16f, FigureEvery = 4f, FigureDraw = 2f, FigureRun = 3.6f, FigureSpin = 0.0016f;
        private const float PortalFrom = 28f, PortalTo = 47.4f;
        internal const float HandsFrom = 32f, HandsTo = 47f;
        private const float HandsMeet = 3f;             // от «друг против друга» до встречи, долей; между встречами — вдвое больше

        // Фигура: вершины на границе, линии через Step
        internal readonly record struct Figure(float From, int Points, int Step, float Angle, float Spin);

        internal readonly Figure[] Figures = new Figure[3];

        private void Constellations()
        {
            ReadOnlySpan<byte> points = [5, 7, 9], steps = [2, 3, 4];
            for (int f = 0; f < Figures.Length; f++)
            {
                int way = f % 2 == 0 ? Way : -Way;
                var figure = Figures[f] = new Figure((FiguresFrom + f * FigureEvery) * Beat, points[f], steps[f], _turn + f * 1.1f, way * FigureSpin);
                float share = MathHelper.TwoPi / figure.Points, line = 2f * Edge * MathF.Sin(share * figure.Step / 2f);
                const float gap = 44f;
                int train = (int)(line * 0.6f / gap);
                float run = FigureRun * Beat;
                for (int i = 0; i < figure.Points; i++)
                    for (int k = 0; k < train; k++)
                        Add(Kind.Line, figure.From + FigureDraw * Beat + k * gap / line * run, run, figure.Angle + i * share, 1f / run, figure.Spin, 0.25f + f * 0.08f,
                            k == 0 ? 4 : 2, figure.Angle + (i + figure.Step) * share);
            }
            // Кольца сквозь раскрытую границу: первое показывает, что она пускает, остальные мешают стоять у края
            const float speed = 4.4f;
            for (int f = 0; f < 5; f++)
            {
                int count = (f == 0 ? 20 : _hard ? 13 : 11) + f % 2, way = f % 2 == 0 ? Way : -Way;
                for (int i = 0; i < count; i++)
                    Add(Kind.Through, (PortalFrom - 1f + f * 4f) * Beat, (2f * Edge - 50f) / speed, _turn + f * 0.7f + i * MathHelper.TwoPi / count, speed, way * 0.0012f, 0.12f, f == 0 ? 4 : 3);
            }
        }

        // Линии фигуры: сколько вычерчено и насколько ярко
        internal static void Lines(in Figure figure, float s, out float drawn, out float power)
        {
            float t = (s - figure.From) / Beat;
            drawn = MathHelper.Clamp(t / (FigureDraw - 0.4f), 0f, 1f);
            power = t is <= 0f or >= FigureDraw + FigureRun + 1f ? 0f : 1f - MathHelper.Clamp((t - FigureDraw - FigureRun * 0.7f) / 1.5f, 0f, 1f);
        }

        internal const int MostBeams = 18;

        // Стены в тик s; сколько их
        internal int Beams(float s, Span<Beam> into)
        {
            float b = s / Beat;
            int count = 0;
            if (b > HandsFrom - 2f && b < HandsTo + 0.4f)
            {
                // Идут навстречу; встретились — расходятся дальше, и смыкается уже другая доля
                float power = Ramp(b, HandsFrom - 2f, HandsFrom - 0.2f) * 0.5f + (b >= HandsFrom ? 0.5f : 0f);
                power *= 1f - Ramp(b, HandsTo, HandsTo + 0.4f);
                float turned = MathHelper.PiOver2 * MathF.Max(0f, b - HandsFrom) / HandsMeet;
                into[count++] = new Beam(On(_turn + turned) * Core, On(_turn + turned) * Edge, power);
                into[count++] = new Beam(On(_turn + MathHelper.Pi - turned) * Core, On(_turn + MathHelper.Pi - turned) * Edge, power);
            }
            else if (b > SweepFrom - 2f && b < SweepTo + 0.5f)
            {
                float power = Ramp(b, SweepFrom - 2f, SweepFrom - 0.2f) * 0.5f + (b >= SweepFrom ? 0.5f : 0f), angle = _turn + Way * SweepSpeed * MathF.Max(0f, s - SweepFrom * Beat);
                into[count++] = new Beam(On(angle) * Core, On(angle) * EdgeAt(s), power * (1f - Ramp(b, SweepTo, SweepTo + 0.5f)));
            }

            Span<Vector2> joints = stackalloc Vector2[VoidWanderer.StarCount];
            if (Giant(s, joints, out int frame, out bool inside) == 0 || !inside)
                return count;
            for (int link = 0; link < VoidWanderer.LinkCount && count < into.Length; link++)
            {
                if (VoidWanderer.LinkIn(frame, link, out VoidWanderer.Star from, out VoidWanderer.Star to) && Clip(joints[(int)from], joints[(int)to], out Vector2 a, out Vector2 z))
                    into[count++] = new Beam(a, z, 1f);
            }
            return count;
        }

        // Что от отрезка внутри круга
        private static bool Clip(Vector2 a, Vector2 b, out Vector2 from, out Vector2 to)
        {
            from = a;
            to = b;
            Vector2 way = b - a;
            float far = way.LengthSquared(), half = Vector2.Dot(a, way), rest = half * half - far * (a.LengthSquared() - Edge * Edge);
            if (far < 1f || rest <= 0f)
                return false;
            rest = MathF.Sqrt(rest);
            float t0 = MathF.Max(0f, (-half - rest) / far), t1 = MathF.Min(1f, (-half + rest) / far);
            if (t0 >= t1)
                return false;
            from = a + way * t0;
            to = a + way * t1;
            return true;
        }

        // ---------- 3. Отражение ----------

        private const float MirrorFrom = 52f, MirrorTo = 78.5f;
        private const int FlowerCount = 14, WreathCount = 5;

        private void Flowers()
        {
            // Число звёзд нечётное: напротив звезды — просвет, и второму сердцу приходится уже
            const int petals = 5;
            int count = _hard ? 27 : 23, wreath = _hard ? 13 : 11;
            for (int f = 0; f < FlowerCount; f++)
            {
                int way = f % 2 == 0 ? Way : -Way;
                float born = (Starts[(int)Part.Mirror] + 1f + f * 2f) * Beat, angle = _turn + f * MathHelper.Pi / petals;
                for (int i = 0; i < count; i++)
                {
                    float at = i * MathHelper.TwoPi / count, petal = MathF.Cos(petals * at), speed = 2.9f * (1f + 0.26f * petal);
                    Add(Kind.Out, born, Edge / speed, angle + at, speed, way * 0.0016f, 0.5f - 0.17f * petal, petal > 0.9f ? 4 : 2);
                }
            }
            for (int f = 0; f < WreathCount; f++)
            {
                const float speed = 2.5f;
                int way = f % 2 == 0 ? -Way : Way;
                for (int i = 0; i < wreath; i++)
                    Add(Kind.In, WreathAt(f), (Edge - 60f) / speed, _turn + (i + f * 0.5f) * MathHelper.TwoPi / wreath, speed, way * 0.0028f, 0.25f, 3);
            }
        }

        private static float WreathAt(int f) => (Starts[(int)Part.Mirror] + 8f + f * 4f) * Beat;

        // Сколько венок уже копит свет на границе, 0..1
        internal static float Wreath(float s)
        {
            for (int f = 0; f < WreathCount; f++)
            {
                float t = (s - WreathAt(f)) / Beat + 1f;
                if (t is > 0f and < 1.4f)
                    return t < 1f ? t : 1f - (t - 1f) / 0.4f;
            }
            return 0f;
        }

        // ---------- 4. Стоп-кадр ----------

        private const float RowsFrom = 98f, RowsTo = 112f;
        private const float RowGap = 64f, RowEvery = 84f;   // между рядами и между звёздами ряда, px

        private void Steps()
        {
            // Кольца, каждую долю на шаг дальше; каждое следующее повёрнуто, и просвет уходит вбок
            const float step = 58f;
            int count = _hard ? 21 : 18;
            for (int f = 0; f < 11; f++)
            {
                int way = f / 4 % 2 == 0 ? Way : -Way;
                for (int i = 0; i < count; i++)
                    Add(Kind.Step, (Starts[(int)Part.Steps] + f) * Beat, Edge / step * Beat, _turn + (i + f * 0.5f) * MathHelper.TwoPi / count, step / Beat, way * 0.0011f, f % 2 == 0 ? 0.3f : 0.55f, f % 2 == 0 ? 3 : 2);
            }
            // Ряды: в одну долю ползут вбок, соседние навстречу, в другую все падают на ряд ниже
            const float slide = RowEvery / 2f;
            const int falls = 8;
            for (int row = 0; row < 25; row++)
            {
                int way = row % 2 == 0 ? Way : -Way;
                for (int i = -11; i <= 11; i++)
                    Add(Kind.Row, RowsFrom * Beat, (RowsTo - RowsFrom) * Beat, 0f, 0f, 0f, row % 2 == 0 ? 0.3f : 0.55f, 3, way * slide,
                        new Vector2((i + (row % 2) * 0.5f) * RowEvery + 12f, (row - falls - 8) * RowGap + 16f));
            }
        }

        // ---------- 5. Он сам ----------

        private const float GiantSize = 8f, GiantLow = -88f;   // px в арт-пикселе; на сколько поднят
        private const float GiantStride = 34f * GiantSize;      // шаг: на столько уходит назад опорная ступня в листе

        private const float GiantFar = Edge + 47f * GiantSize;     // посох ещё за краем

        // Созвездие шагает: сколько точек (0 — его нет), какой это кадр (по нему видно, какие есть линии) и задевает ли круг.
        // Между кадрами листа ноги идут плавно, опорная ступня стоит на месте
        internal int Giant(float s, Span<Vector2> into, out int frame, out bool inside)
        {
            frame = 0;
            inside = false;
            foreach ((float from, float step, int side) in Passes)
            {
                float steps = (s / Beat - from) / step, x = steps * GiantStride - GiantFar;
                if (steps < 0f || x > Edge + 14f * GiantSize)
                    continue;
                float phase = 2f + steps * 4f;
                frame = (int)phase % VoidWanderer.SkyWalkFrames;
                int next = (frame + 1) % VoidWanderer.SkyWalkFrames;
                int way = side * Way;
                for (int i = 0; i < VoidWanderer.StarCount; i++)
                {
                    Vector2 art = Vector2.Lerp(VoidWanderer.StarAt(frame, i), VoidWanderer.StarAt(next, i), phase - MathF.Floor(phase)) - VoidWanderer.SkyAnchor;
                    into[i] = new Vector2((x + art.X * GiantSize) * way, art.Y * GiantSize + GiantLow);
                    inside |= into[i].LengthSquared() < Edge * Edge;
                }
                return VoidWanderer.StarCount;
            }
            return 0;
        }

        // Где встаёт n-я ступня прохода
        private static float FootAt(int n) => n * GiantStride - GiantFar + (103f - VoidWanderer.SkyAnchor.X) * GiantSize;

        // Каждая ступня, встав, поднимает кольцо звёзд
        private void Footfalls()
        {
            const float speed = 2.5f;
            int count = _hard ? 13 : 11;
            for (int p = 0; p < Passes.Length; p++)
            {
                (float from, float step, int side) = Passes[p];
                for (int n = 0; ; n++)
                {
                    float x = FootAt(n);
                    if (x > Edge)
                        break;
                    var foot = new Vector2(x * side * Way, (122f - VoidWanderer.SkyAnchor.Y) * GiantSize + GiantLow);
                    if (foot.Length() > Edge)
                        continue;
                    for (int i = 0; i < count; i++)
                        Add(Kind.Burst, (from + n * step) * Beat, 1000f / speed, _turn + n + i * MathHelper.TwoPi / count, speed, 0f, 0.62f, 3, 0f, foot);
                }
            }
            // Пока его нет — венок с границы
            for (int f = 0; f < 3; f++)
            {
                const float slow = 2.7f;
                int wreath = _hard ? 19 : 16;
                float born = f == 0 ? 127f : f == 1 ? 140.5f : 142.5f;
                for (int i = 0; i < wreath; i++)
                    Add(Kind.In, born * Beat, (Edge - 60f) / slow, _turn + (i + f * 0.5f) * MathHelper.TwoPi / wreath, slow, (f % 2 == 0 ? Way : -Way) * 0.0024f, 0.4f, 3);
            }
        }

        // ---------- 6. Теснота ----------

        private const float BounceWait = 1.5f * Beat;   // копит свет на границе, прежде чем сорваться
        private const float SweepFrom = 156f, SweepTo = 171.5f, SweepSpeed = 0.0105f;

        private void Bouncers()
        {
            float from = Starts[(int)Part.Tight] + 3f, till = Starts[(int)Part.Rewind] - 4f;
            int count = _hard ? 15 : 13;
            for (int i = 0; i < count; i++)
            {
                // Отскакивает каждый раз на один и тот же угол: за три круга рисует звезду
                float born = from + i * 1.5f, hop = (i % 2 == 0 ? 1f : -1f) * (1.75f + 0.95f * ((i * 0.381966f + 0.2f) % 1f));
                Add(Kind.Bounce, born * Beat, (till - born) * Beat, _turn + i * 2.399963f, 3.3f + 0.7f * (i * 0.618034f % 1f), 0f, 0.1f + i * 0.06f, 4, hop);
            }
        }

        // ---------- 7. Отмотка ----------

        private const float StopBefore = 7f, StopLong = 1.5f, BackBefore = 4.5f, BackEnd = 1f;      // долей до конца
        private readonly float _galaxy, _stop, _back, _end;

        private void Galaxy()
        {
            const float speed = 4.2f, every = Beat / 2f;
            for (int e = 0; _galaxy + e * every < _stop; e++)
            {
                float t = e * every, angle = _turn + Way * (t * 0.017f + 0.6f * MathF.Sin(t * 0.045f));
                int arms = (_hard ? 6 : 5) + (int)MathF.Min(3f, e / 12);      // рукавов всё больше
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
            return MathHelper.Lerp(at, _stop - RewindBack * Beat, back * back);
        }

        private const float RewindBack = 9f;            // на столько долей отматывает; кто родился раньше, не возвращается

        // Отмотано, 0..1
        internal float Back(float s) => MathHelper.Clamp((s - _back) / (_end - _back), 0f, 1f);

        // Ночь стоит, 0..1
        internal float Still(float s) => MathHelper.Clamp((s - _stop) / (StopLong * Beat), 0f, 1f) * (1f - MathHelper.Clamp((s - _back) / Beat, 0f, 1f));

        internal float StopAt => _stop;
        internal float BackAt => _back;
        internal float EndAt => _end;
    }
}
