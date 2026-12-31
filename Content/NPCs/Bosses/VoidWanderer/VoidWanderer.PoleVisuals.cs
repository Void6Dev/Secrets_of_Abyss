using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;

namespace SoADev.Content.NPCs.Bosses
{
    // Полярная звезда: небо, камера, звук и рисунок (ход — .Pole.cs, узоры — PoleDance)
    public partial class VoidWanderer
    {
        private float PoleTurn => PoleClock * 0.0035f * Dance.Way;

        // Доля: 1 на ударе, к следующему гаснет
        private float PolePulse => PoleClock < 0f || PoleLeft < PoleDance.Beat ? 0f : MathF.Pow(1f - PoleClock / PoleDance.Beat % 1f, 2f);

        // Небо не стоит на одном цвете: за танец проходит круг, а накал растёт до самой отмотки
        private float PoleHue => MathF.Max(0f, PoleClock) / (PoleDance.Length * PoleDance.Beat) * 1.1f;
        private float PoleHeat => Ease(Ramp(PoleClock, 0f, PoleDance.StartOf(PoleDance.Part.Rewind)));

        private void PoleFx()
        {
            Vector2 hub = Hub;
            if (Main.LocalPlayer.Distance(hub) > LoseRange)
                return;                 // не в бою: небо и камера у него свои
            PoleDance dance = Dance;
            float s = PoleClock, back = dance.Back(s), still = MathF.Max(dance.Still(s), PoleDance.Frozen(s));
            // Звёзды неба тянутся в дуги, как на снимке с выдержкой; ночь пошла назад — собираются в точки
            float open = Ease(Ramp(s, -PoleClose, 14f * PoleDance.Beat));
            float turned = MathF.Min(PoleDance.SkyClock(s), dance.StopAt + (s - dance.StopAt) * 0.12f);
            PoleSky.Show(new PoleSky.View
            {
                Center = hub,
                Edge = PoleEdge,
                Turn = dance.Way * (turned * 0.0035f - back * back * 2.6f),
                Trail = MathHelper.Lerp(0.02f + 0.62f * open, 0.02f, back * back),
                Pulse = PolePulse,
                Still = still,
                Hue = PoleHue,
                Heat = PoleHeat,
                Fade = Ramp(s, -PoleClose, -PoleShut),
            });
            // Небо вознесения уносится вверх и гаснет само, как только его перестали звать
            if (Fell && s < -150f)
            {
                AscensionSky.Show(new AscensionSky.View
                {
                    Center = hub,
                    Gate = hub - new Vector2(0f, HubAbove + GateLow + hub.Y - _poleTop),
                    Rise = MathHelper.Lerp(0.2f, 0.7f, -s / _poleLead),
                    Shut = 1f,
                    Speed = -HubStep.Y * 1.6f,
                });
            }
            // Круг держится в кадре целиком и стоит, как бы игрок ни метался: иначе прыжок сквозь границу бросал бы камеру
            float hold = Fell ? Ramp(Timer, 0f, 40f) : Ramp(s, -PoleClose, -PoleShut);
            CameraFocusFx.Frame(hub, hold * Ramp(PoleLeft, 0f, 30f), 0.5f);

            if (s < -PoleShut && s > -FallGather && Timer > 10f)
            {
                Vector2 far = Main.rand.NextVector2CircularEdge(1f, 1f);
                Spark(hub + far * Main.rand.NextFloat(120f, 420f), -far * 5f + HubStep, 1.1f);
            }
            if (PoleStance > PoleRise && Main.rand.NextBool(3))
                Spark(hub + Main.rand.NextVector2CircularEdge(34f, 34f), HubStep, 0.9f);
            if (PoleStance < 0f)
                Spark(NPC.Center + Main.rand.NextVector2Circular(50f, 80f), new Vector2(0f, HubStep.Y - 5f), 1.2f);
            if (s < 0f && s > -36f)
            {
                // тело расходится искрами
                for (int i = 0; i < 2; i++)
                    Spark(NPC.Center + Main.rand.NextVector2Circular(46f, 84f), Main.rand.NextVector2Circular(2.4f, 2.4f), 1.1f);
            }
        }

        // Пришёлся ли на этот тик миг at танца; то же — доля beat
        private bool PoleAt(float at) => at >= PoleSkipped && Heard(_poleLead + at - PoleSkipped);
        private bool PoleBeat(float beat) => PoleAt(beat * PoleDance.Beat);

        private void PoleSounds()
        {
            PoleDance dance = Dance;
            Vector2 hub = Hub;
            if (Fell ? Heard(_poleLead - FallGather) : Heard(8f))
            {
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.2f, Volume = 0.8f }, NPC.Center);
                if (Fell)
                    SoundEngine.PlaySound(SoundID.Item35 with { Pitch = -0.6f, Volume = 0.8f }, NPC.Center);        // поймал себя посохом
            }
            if (Heard(_poleLead - PoleClose))
                SoundEngine.PlaySound(SoundID.DD2_EtherianPortalOpen with { Pitch = -0.5f, Volume = 0.8f }, hub);
            if (Heard(_poleLead))
            {
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.6f, Volume = 1f }, hub);
                SoundEngine.PlaySound(SoundID.Item122 with { Pitch = -0.4f, Volume = 0.6f }, hub);
                Shake(hub, 5f);
            }
            for (int i = 0; i < 16; i += 2)
            {
                if (PoleBeat(i))
                    SoundEngine.PlaySound(SoundID.Item25 with { Pitch = -0.6f + i * 0.05f, Volume = 0.45f, MaxInstances = 3 }, hub);
            }
            foreach (PoleDance.Figure figure in dance.Figures)
            {
                for (int i = 0; i < 3; i++)
                {
                    if (PoleAt(figure.From + i * PoleDance.Beat * 0.5f))
                        SoundEngine.PlaySound(SoundID.Item25 with { Pitch = 0.1f + i * 0.2f, Volume = 0.45f, MaxInstances = 4 }, hub);
                }
                if (PoleAt(figure.From + 2f * PoleDance.Beat))
                    SoundEngine.PlaySound(SoundID.Item9 with { Pitch = -0.2f, Volume = 0.9f }, hub);
            }
            foreach ((float beat, PoleDance.Mark mark) in PoleDance.Marks)
            {
                if (!PoleBeat(beat))
                    continue;
                switch (mark)
                {
                    case PoleDance.Mark.Open:
                        SoundEngine.PlaySound(SoundID.DD2_EtherianPortalOpen with { Pitch = 0.3f, Volume = 0.9f }, hub);
                        break;
                    case PoleDance.Mark.Close:
                        SoundEngine.PlaySound(SoundID.Item37 with { Pitch = -0.6f, Volume = 0.7f }, hub);
                        Shake(hub, 4f);
                        break;
                    case PoleDance.Mark.Wall:
                        SoundEngine.PlaySound(SoundID.Item15 with { Pitch = -0.5f, Volume = 0.9f }, hub);
                        break;
                    case PoleDance.Mark.Strike:
                        SoundEngine.PlaySound(SoundID.Item122 with { Pitch = 0.2f, Volume = 0.7f }, hub);
                        break;
                    case PoleDance.Mark.Mirror:
                        SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.6f, Volume = 0.9f }, hub);
                        break;
                    case PoleDance.Mark.Bloom:
                        SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.1f, Volume = 0.45f, MaxInstances = 3 }, hub);
                        break;
                    case PoleDance.Mark.Step:
                        SoundEngine.PlaySound(SoundID.Item37 with { Pitch = 0.6f, Volume = 0.25f, MaxInstances = 2 }, hub);
                        break;
                    case PoleDance.Mark.Foot:
                        SoundEngine.PlaySound(SoundID.Item14 with { Pitch = -0.8f, Volume = 0.55f }, hub);
                        Shake(hub, 6f);
                        break;
                    case PoleDance.Mark.Shrink:
                        SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = -0.6f, Volume = 0.9f }, hub);
                        break;
                    case PoleDance.Mark.Galaxy:
                        SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = -0.3f, Volume = 0.9f }, hub);
                        SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.5f, Volume = 0.8f }, hub);
                        Shake(hub, 5f);
                        break;
                }
            }
            if (PoleAt(dance.StopAt))
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.9f, Volume = 1f }, hub);
            if (PoleAt(dance.BackAt))
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = 0.4f, Volume = 1f }, hub);
            if (PoleAt(dance.EndAt))
            {
                SoundEngine.PlaySound(SoundID.Item122 with { Pitch = 0.1f, Volume = 0.8f }, hub);
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.3f, Volume = 1f }, hub);
                Shake(hub, 8f);
                for (int i = 0; i < 60; i++)
                    Spark(hub, Main.rand.NextVector2CircularEdge(1f, 1f) * Main.rand.NextFloat(3f, 13f), Main.rand.NextFloat(1f, 1.7f));
            }
        }

        // ---------- РИСУНОК ----------

        // Граница: тонкое двойное кольцо с бусинами-звёздами; там, куда ударились, горит. Перед венком бусины копят свет.
        // Раскрылась — кольцо распадается на штрихи, и они бегут: сквозь неё можно
        private void DrawPoleEdge(SpriteBatch sb, Vector2 hub)
        {
            float s = PoleClock, power = Ramp(s, -PoleClose, -PoleClose + 24f) * Ramp(PoleLeft, 0f, PoleDance.Beat) * Melt(0f, 30f);
            if (power <= 0f)
                return;
            float edge = PoleEdge, pulse = PolePulse, wreath = PoleDance.Wreath(s), opened = PoleDance.Opened(s);
            if (opened < 1f)
            {
                float whole = power * (1f - opened);
                DrawArc(sb, hub, edge, 0f, MathHelper.TwoPi, Color.Lerp(RayTip, IrisColor(PoleHue + 0.25f), 0.45f) * ((0.3f + 0.3f * pulse) * whole), 4);
                DrawArc(sb, hub, edge, 0f, MathHelper.TwoPi, RayColor * (0.9f * whole), 0);
                DrawArc(sb, hub, edge + 8f, 0f, MathHelper.TwoPi, IrisColor(Running * 0.004f) * (0.5f * whole), 0);
            }
            if (opened > 0f)
            {
                const int dashes = 36;
                const float share = MathHelper.TwoPi / dashes;
                for (int i = 0; i < dashes; i++)
                {
                    float at = (i + Running * 0.012f) * share;
                    DrawArc(sb, hub, edge, at, share * 0.42f, IrisColor(i / 12f + Running * 0.006f) * (0.8f * power * opened), 2);
                    DrawArc(sb, hub, edge + 10f + 4f * pulse, at + share * 0.5f, share * 0.3f, RayColor * (0.45f * power * opened), 0);
                }
            }
            for (int i = 0; i < 24; i++)
            {
                float angle = i / 24f * MathHelper.TwoPi - PoleTurn * 0.6f;
                DrawStar(sb, Snap(hub + angle.ToRotationVector2() * edge), i % 4 == 0 ? 3 : 2, false, 0.5f + 0.5f * MathF.Sin(Running * 0.1f + i),
                    MathF.Max(wreath * 0.7f, i % 4 == 0 ? pulse * 0.4f : 0f), power);
            }
            if (_poleHit > 0.05f)
            {
                DrawArc(sb, hub, edge, _poleHitAt - 0.34f * _poleHit, 0.68f * _poleHit, RayColor * _poleHit, 8);
                DrawArc(sb, hub, edge, _poleHitAt - 0.3f * _poleHit, 0.6f * _poleHit, Color.White * _poleHit, 2);
            }
        }

        // Созвездие второй части: линии чертятся от вершины к вершине, потом по ним бегут звёзды
        private void DrawPoleFigures(SpriteBatch sb, Vector2 hub, float s)
        {
            foreach (ref readonly PoleDance.Figure figure in Dance.Figures.AsSpan())
            {
                PoleDance.Lines(figure, s, out float drawn, out float power);
                power *= Melt(0f, 30f);
                if (power <= 0f)
                    continue;
                float share = MathHelper.TwoPi / figure.Points, first = figure.Angle + figure.Spin * (s - figure.From - 2f * PoleDance.Beat);
                bool run = s > figure.From + 2f * PoleDance.Beat;
                for (int i = 0; i < figure.Points; i++)
                {
                    Vector2 a = hub + (first + i * share).ToRotationVector2() * PoleDance.Edge;
                    Vector2 b = hub + (first + (i + figure.Step) * share).ToRotationVector2() * PoleDance.Edge;
                    DrawLink(sb, a, b, drawn, LineColor * ((run ? 0.34f : 0.62f) * power), 0);
                    DrawStar(sb, Snap(a), 4, false, 0.8f, 0.8f * Pulse(Ramp(s, figure.From, figure.From + 2.6f * PoleDance.Beat)), power);
                }
            }
        }

        private static readonly Color WallTone = new(255, 106, 168);

        // Стены: стрелки и линии великана. Ещё не ранит — пунктир, ранит — толстая, с белой серединой
        private void DrawPoleWalls(SpriteBatch sb, Vector2 hub, float s)
        {
            Span<PoleDance.Beam> beams = stackalloc PoleDance.Beam[PoleDance.MostBeams];
            Span<Vector2> joints = stackalloc Vector2[StarCount];
            int count = Dance.Beams(s, beams), stars = Dance.Giant(s, joints, out int frame, out _);
            float melt = Melt(0f, 30f);
            for (int link = 0; link < Links.Length && stars > 0; link++)
            {
                // за кругом он виден тенью: ещё или уже не достаёт
                if (LinkIn(frame, link, out Star a, out Star b))
                    DrawLink(sb, hub + joints[(int)a], hub + joints[(int)b], 1f, LineColor * (0.28f * melt), 0);
            }
            foreach (ref readonly PoleDance.Beam beam in beams[..count])
            {
                Vector2 a = hub + beam.A, b = hub + beam.B, way = b - a;
                float length = way.Length(), power = beam.Power * melt;
                if (beam.Power < 0.6f)
                {
                    int dashes = Math.Max(1, (int)(length / 26f));
                    for (int i = 0; i < dashes; i++)
                        DrawStreak(sb, a + way * (i / (float)dashes), a + way * ((i + 0.45f) / dashes), WallTone * MathF.Min(1f, power * 1.6f));
                    continue;
                }
                DrawLink(sb, a, b, 1f, WallTone * (0.35f * power), 6);
                DrawLink(sb, a, b, 1f, WallTone * power, 2);
                DrawLink(sb, a, b, 1f, Color.White * power, 0);
                if (stars > 0)
                    continue;
                for (float at = 30f; at < length; at += 44f)
                    DrawPoleStar(sb, Snap(a + way * (at / length)), 3, WallTone, 0.5f + 0.5f * MathF.Sin(Running * 0.2f + at), 0f, power);
            }
            for (int i = 0; i < stars; i++)
            {
                bool inside = joints[i].Length() < PoleDance.Edge;
                Vector2 at = Snap(hub + joints[i]);
                if (inside)
                    DrawPoleStar(sb, at, 5, WallTone, 0.5f + 0.5f * MathF.Sin(Running * 0.1f + i), 0f, melt);
                else
                    DrawStar(sb, at, StarSize[i] + 1, Warm(i), 0.5f, 0f, 0.5f * melt);
            }
        }

        // Отрезок в арт-пикселях, без просветов у концов
        private static void DrawStreak(SpriteBatch sb, Vector2 a, Vector2 b, Color color, int edge = 0)
        {
            Vector2 d = (b - a) / 2f;
            int steps = (int)MathF.Max(1f, MathF.Max(MathF.Abs(d.X), MathF.Abs(d.Y)));
            var pen = new Pen(sb, color, edge);
            for (int i = 0; i <= steps; i++)
                pen.Put((int)MathF.Floor(a.X / 2f + d.X * i / steps), (int)MathF.Floor(a.Y / 2f + d.Y * i / steps));
            pen.Lift();
        }

        private const int StreakParts = 5;
        private const float StreakTicks = 5f;

        // У каждой части свой цвет, у встречных рукавов — разный: видно, кто куда кружит. Созвездие самого скитальца остаётся белым
        private static Color PoleTone(in PoleDance.Shot shot) => Color.Lerp(IrisColor(shot.Hue), Color.White, 0.1f);

        // Звезда, которая бьёт: плотнее его собственных, с цветным телом и тёмной кромкой
        private static void DrawPoleStar(SpriteBatch sb, Vector2 at, int size, Color tone, float twinkle, float still, float power)
        {
            int arm = size + (still > 0.5f ? 1 : 0), body = size > 3 ? 6 : 4;
            Pixels(sb, at - new Vector2(body), body * 2 + 2, body * 2 + 2, NightEdge * (0.7f * power));
            Cross(sb, at, arm, tone * (0.75f * power));
            Pixels(sb, at - new Vector2(body - 2f, body), body * 2 - 2, body * 2 + 2, tone * power);
            Pixels(sb, at - new Vector2(body, body - 2f), body * 2 + 2, body * 2 - 2, tone * power);
            Cross(sb, at, size - 1 - (twinkle < 0.25f ? 1 : 0), Color.White * power);
            Pixels(sb, at - new Vector2(2f), 6, 6, Color.Lerp(tone, Color.White, 0.6f) * power);
            Pixels(sb, at, 2, 2, Color.White * power);
        }

        private void DrawPoleShots(SpriteBatch sb, Vector2 hub, float s)
        {
            PoleDance dance = Dance;
            var seen = new Rectangle((int)Eye.X - 60, (int)Eye.Y - 60, Main.screenWidth + 120, Main.screenHeight + 120);
            float still = dance.Still(s), melt = Melt(0f, 30f), hint = PoleDance.Hint(s);
            // Сначала все хвосты, потом все звёзды: середину звезды, которая бьёт, ничто не закрывает
            for (int pass = 0; pass < 2; pass++)
            {
                int i = 0;
                for (int part = 0; part < PoleDance.Parts; part++)
                {
                    if (!dance.Live(part, s))
                        continue;
                    foreach (ref readonly PoleDance.Shot shot in dance.Shots(part))
                    {
                        i++;
                        if (!dance.Place(shot, s, out Vector2 at, out float power))
                            continue;
                        power *= melt;
                        Vector2 here = hub + at;
                        if (!seen.Contains((int)here.X, (int)here.Y))
                            continue;
                        if (pass == 1)
                        {
                            float twinkle = 0.5f + 0.5f * MathF.Sin(Running * 0.16f + i * 1.7f);
                            DrawPoleStar(sb, Snap(here), shot.Size > 3 ? 4 : 3, PoleTone(shot), twinkle, still, power);
                            continue;
                        }
                        Color tone = PoleTone(shot);
                        if (PoleDance.Steps(shot))
                        {
                            // Стоит — тонкая черта показывает, куда шагнёт
                            if (hint > 0f && dance.Place(shot, PoleDance.NextStep(s), out Vector2 next, out _))
                                DrawStreak(sb, here, hub + next, tone * (0.42f * hint * power));
                            if (hint >= 1f)
                                continue;
                        }
                        Vector2 last = at;
                        for (int k = 1; k <= StreakParts; k++)
                        {
                            if (!dance.Place(shot, s - k * StreakTicks, out Vector2 was, out _) || Vector2.DistanceSquared(was, last) > 90f * 90f)
                                break;          // родилась или перескочила через границу
                            // У самой звезды след широкий и светлый, дальше сходит в нить
                            float left = 1f - (k - 1f) / StreakParts;
                            if (k <= 3)
                                DrawStreak(sb, hub + last, hub + was, tone * (0.34f * left * power), k == 1 ? 4 : 2);
                            DrawStreak(sb, hub + last, hub + was, Color.Lerp(tone, Color.White, 0.5f * left * left) * (0.95f * left * power));
                            last = was;
                        }
                    }
                }
            }
        }

        private void DrawPole(SpriteBatch sb)
        {
            Vector2 hub = Snap(Hub);         // середина на сетке: иначе, пока круг опускается, звёзды дрожали бы вразнобой
            DrawWind(sb, 0);
            DrawDiscShards(sb);
            DrawPoleEdge(sb, hub);
            float s = PoleClock;
            if (s >= 0f)
            {
                DrawPoleFigures(sb, hub, s);
                DrawPoleWalls(sb, hub, s);
                DrawPoleShots(sb, hub, s);
            }
            if (PoleStance < PoleRise)
                return;
            float end = Dance.EndAt, start = MathF.Abs(Running - _poleLead);
            float flash = MathF.Max(1f - Ramp(start, 0f, 16f), s > end ? 1f - Ramp(s, end, end + 26f) : 0f) * Melt(0f, 30f);
            if (flash > 0f)
            {
                float ring = s > end ? Ramp(s, end, end + 26f) * PoleDance.Edge : MathF.Max(0f, Running - _poleLead) * 9f;
                DrawArc(sb, hub, ring, 0f, MathHelper.TwoPi, RayColor * (0.8f * flash), 4);
                DrawArc(sb, hub, ring, 0f, MathHelper.TwoPi, Color.White * flash, 0);
            }
            DrawStar(sb, Snap(hub), 7, false, 0.5f + 0.5f * MathF.Sin(Running * 0.2f), MathF.Max(flash * 1.6f, 0.4f + 0.6f * PolePulse), Melt(0f, 30f));
        }
    }
}
