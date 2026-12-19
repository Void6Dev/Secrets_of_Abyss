using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;

namespace SoA.Content.NPCs.Bosses
{
    // Рисунок и звук зверей неба (ход и урон — .Beasts.cs, шейдер — SkyBeast). Спят — три фигуры по сторонам от врат;
    // чья очередь, та вспыхивает, рассыпается звёздами и летит вниз. Голубая кромка — декорация, янтарная — бьёт
    public partial class VoidWanderer
    {
        // Звёзды фигур, тексели от оси части; линии — по парам
        private static readonly Vector2[] WhaleStars =
        {
            new(-146, -50), new(-142, 38), new(-114, -3), new(-32, -38), new(48, -42), new(138, -6), new(53, -4), new(104, 28), new(34, 38), new(2, 82),
        };
        private static readonly byte[] WhaleLines = { 0, 2, 1, 2, 2, 3, 3, 4, 4, 5, 5, 7, 7, 8, 8, 2, 8, 9, 4, 6, 6, 5 };

        private static readonly Vector2[] CrabStars = { new(-23, -67), new(23, -67), new(-60, -42), new(60, -42), new(-90, -10), new(90, -10), new(-44, 30), new(44, 30), new(0, -20) };
        private static readonly byte[] CrabLines = { 0, 2, 1, 3, 2, 4, 3, 5, 4, 6, 5, 7, 6, 7, 0, 8, 1, 8, 8, 6, 8, 7 };

        private const float WhaleSize = 2f, CrabSize = 2.3f, ClawSize = 2f, SerpentSize = 1.7f;

        // Где зверь спит: в стороне от врат и лестницы
        private static Vector2 SkySpot(int i) => i switch { 0 => new(-560f, -540f), 1 => new(600f, -600f), _ => new(590f, -330f) };

        // ---------- ЧАСТИ ----------

        private static float FlipOf(float turn) => MathF.Cos(turn) < -0.001f ? -1f : 1f;

        private static Vector2 PartPoint(Vector2 at, float turn, float flip, float size, Vector2 texel)
            => at + new Vector2(texel.X, texel.Y * flip).RotatedBy(turn) * size;

        private static void PutWhale(Vector2 at, float turn, float size, float flex, float seed)
            => SkyBeast.Put(SkyBeast.Part.Whale, at, turn, FlipOf(turn), new Vector2(size), flex, seed);

        private static void PutClaw(Vector2 at, float turn, float flip, float open, float size, float seed)
        {
            SkyBeast.Put(SkyBeast.Part.Finger, PartPoint(at, turn, flip, size, new Vector2(58f, -24f)), turn + (0.42f - open) * flip, flip, new Vector2(size), 0f, seed + 0.2f);
            SkyBeast.Put(SkyBeast.Part.Claw, at, turn, flip, new Vector2(size), 0f, seed);
        }

        // Плечо и предплечье: локоть уходит наружу и вверх
        private static void PutArm(Vector2 shoulder, Vector2 wrist, int side, float size, float seed)
        {
            Vector2 way = wrist - shoulder;
            float far = MathF.Max(way.Length(), 1f), bone = MathF.Max(far / 2f + 24f * size, 74f * size), lift = MathF.Sqrt(MathF.Max(0f, bone * bone - far * far / 4f));
            Vector2 across = new Vector2(-way.Y, way.X) / far;
            if (across.X * side - across.Y * 0.4f < 0f)
                across = -across;
            Vector2 elbow = (shoulder + wrist) / 2f + across * lift;
            Bone(shoulder, elbow, 0.1f);
            Bone(elbow, wrist, 0.4f);

            void Bone(Vector2 a, Vector2 b, float shift)
            {
                float turn = (b - a).ToRotation();
                SkyBeast.Put(SkyBeast.Part.Arm, a, turn, FlipOf(turn), new Vector2(bone / 56f, size * 1.1f), 0f, seed + shift);
            }
        }

        private static float ClawFlip(int side) => side > 0 ? 1f : -1f;

        private static void PutLink(int link, Vector2 at, float turn, float size, float gape)
        {
            float flip = FlipOf(turn);
            if (link == 0)
            {
                SkyBeast.Put(SkyBeast.Part.Jaw, PartPoint(at, turn, flip, size, new Vector2(6f, 6f)), turn + (0.10f + 0.62f * gape) * flip, flip, new Vector2(size), 0f, 0.3f);
                SkyBeast.Put(SkyBeast.Part.Head, at, turn - 0.16f * gape * flip, flip, new Vector2(size), 0f, 0.3f);
                return;
            }
            SkyBeast.Part part = link == SerpentLinks ? SkyBeast.Part.Tail : link > 13 ? SkyBeast.Part.Thin : link % 2 == 1 ? SkyBeast.Part.Neck : SkyBeast.Part.Trunk;
            SkyBeast.Put(part, at, turn, flip, new Vector2(size, size * (part == SkyBeast.Part.Tail ? 0.8f : LinkFat(link))), 0f, 0.3f + link * 0.17f);
        }

        // ---------- СПЯТ ----------

        // Рисунки на небе: за лестницей и кругом. Батч — пиксельный
        private void DrawSleepers(SpriteBatch sb, int n, float since)
        {
            for (int i = 0; i < BeastCount; i++)
            {
                float t = BeastClock(i, n, since), lit = Ramp(since, 6f + i * 8, 34f + i * 8), wake = Ramp(t, -22f, 0f);
                if (t >= 10f || lit <= 0f)
                    continue;
                Beast kind = BeastKind(i, n);
                int way = SkySpot(i).X < 0f ? 1 : -1;
                Vector2 at = SceneAt + SkySpot(i) + new Vector2(0f, 8f * MathF.Sin(since * 0.03f + i * 2f));
                if (wake > 0f)
                    at.X += (int)since / 2 % 2 * 4f - 2f;
                Shaded(sb, () =>
                {
                    switch (kind)
                    {
                        case Beast.Whale:
                            PutWhale(at, way > 0 ? -0.22f : MathHelper.Pi + 0.22f, 0.9f, 10f * MathF.Sin(since * 0.05f), 0.1f);
                            break;
                        case Beast.Crab:
                            for (int side = -1; side <= 1; side += 2)
                            {
                                Vector2 wrist = at + new Vector2(side * 150f, -70f);
                                PutArm(at + new Vector2(side * 78f, -10f), wrist, side, 0.9f, 0.5f);
                                PutClaw(wrist, -MathHelper.PiOver2 + side * 0.3f, ClawFlip(side), 0.4f, 0.8f, 0.6f);
                            }
                            SkyBeast.Put(SkyBeast.Part.Crab, at, 0f, 1f, new Vector2(1f), 0f, 0.2f);
                            break;
                        default:
                            for (int link = SerpentLinks; link >= 0; link--)
                            {
                                float u = link / (float)SerpentLinks, bend = u * 7.5f + since * 0.02f;
                                PutLink(link, at + new Vector2(way * (130f - 270f * u), 52f * MathF.Sin(bend)), (new Vector2(way * 270f, -52f * 7.5f * MathF.Cos(bend))).ToRotation(), 0.6f, wake);
                            }
                            break;
                    }
                    SkyBeast.Draw(sb, new SkyBeast.Look(wake, lit * (1f - Ramp(t, 0f, 10f)), 0.8f * wake, 0.85f));
                });
            }
        }

        // Рассыпался звёздами и летит туда, откуда выйдет
        private void DrawFall(SpriteBatch sb, Vector2 from, Vector2 to, float t, float ticks)
        {
            for (int s = 0; s < 14; s++)
            {
                float late = Hash(s * 3 + 1) * 0.35f;
                for (int k = 6; k >= 0; k--)
                {
                    float u = Ramp((t - k * 0.7f) / ticks, late, late + 0.65f);
                    if (u is <= 0f or >= 1f)
                        continue;
                    Vector2 spread = new((Hash(s) - 0.5f) * 220f, (Hash(s + 40) - 0.5f) * 120f);
                    Vector2 at = Snap(Vector2.Lerp(from + spread, to + spread * 0.5f, u * u) + new Vector2((Hash(s + 9) - 0.5f) * 260f * MathF.Sin(u * MathHelper.Pi), 0f));
                    if (k == 0)
                        DrawStar(sb, at, 3, s % 2 == 0, 1f, 0.2f, 1f);
                    else
                        Pixels(sb, at, k < 3 ? 4 : 2, k < 3 ? 4 : 2, (s % 2 == 0 ? WarmTip : RayTip) * (1f - k / 7f));
                }
            }
        }

        // ---------- ЗА КРУГОМ И ПЕРЕД НИМ ----------

        private static float BeastGather(Beast kind, float t) => Ramp(t, 4f, kind == Beast.Serpent ? 10f : 26f) * (1f - Ramp(t, BeastTicks[(int)kind] - 18, BeastTicks[(int)kind]));

        // Что за кругом: краб во весь рост и кит, пока он под стеклом
        private void DrawBeastsBehind(SpriteBatch sb, int n, float since)
        {
            for (int i = 0; i < BeastCount; i++)
            {
                float t = BeastClock(i, n, since);
                Beast kind = BeastKind(i, n);
                if (!BeastHere(kind, t))
                    continue;
                if (kind == Beast.Whale)
                    Shaded(sb, () => DrawWhale(sb, i, n, t, float.MaxValue));
                else if (kind == Beast.Crab)
                {
                    Vector2 at = SceneAt + CrabBody(t);
                    float angry = CrabAnger(t);
                    Shaded(sb, () =>
                    {
                        SkyBeast.Put(SkyBeast.Part.Crab, at, 0.03f * MathF.Sin(t * 0.07f), 1f, new Vector2(CrabSize), 0f, 0.2f);
                        SkyBeast.Draw(sb, new SkyBeast.Look(0.15f, BeastGather(kind, t), 0.35f * angry));
                    });
                    DrawFigureStars(sb, CrabStars, CrabLines, at, 0f, 1f, CrabSize, BeastGather(kind, t), t);
                }
            }
        }

        private static float CrabAnger(float t)
        {
            float anger = Pulse(Ramp(t, PinchSet, PinchHit + 10));
            for (int k = 0; k < CrabSlams; k++)
                anger = MathF.Max(anger, Pulse(Ramp(t, SlamAt(k) - CrabLock, SlamAt(k) + 8)));
            return anger;
        }

        private void DrawWhale(SpriteBatch sb, int i, int n, float t, float cutY)
        {
            if (t < WhaleUp - 12)
                return;
            float turn = WhaleTurn(t, WhaleWay(i, n));
            PutWhale(SceneAt + WhaleAt(t), turn, WhaleSize, 26f * MathF.Sin((t - WhaleBreach) * 0.09f), 0.1f);
            SkyBeast.Draw(sb, new SkyBeast.Look(Ramp(t, WhaleUp, WhaleBreach), BeastGather(Beast.Whale, t),
                0.7f * MathF.Max(Pulse(Ramp(t, WhaleBreach - 5, WhaleBreach + 16)), Pulse(Ramp(t, WhaleFall - 5, WhaleFall + 16))), 1f, cutY));
        }

        private void DrawBeasts(SpriteBatch sb, int n, float since)
        {
            for (int i = 0; i < BeastCount; i++)
            {
                float t = BeastClock(i, n, since);
                Beast kind = BeastKind(i, n);
                if (!BeastHere(kind, t))
                    continue;
                int way = BeastWay(i, n);
                Vector2 sky = SceneAt + SkySpot(i);
                switch (kind)
                {
                    case Beast.Whale:
                        DrawFall(sb, sky, SceneAt + new Vector2(_aim[0], 330f), t, WhaleUp);
                        DrawWhaleWarning(sb, t);
                        Shaded(sb, () => DrawWhale(sb, i, n, t, SceneAt.Y));
                        if (t > WhaleBreach - 4 && t < WhaleFall + 6)
                            DrawFigureStars(sb, WhaleStars, WhaleLines, SceneAt + WhaleAt(t), WhaleTurn(t, WhaleWay(i, n)), FlipOf(WhaleTurn(t, WhaleWay(i, n))), WhaleSize, 1f, t);
                        break;
                    case Beast.Crab:
                        DrawFall(sb, sky, SceneAt + new Vector2(_aim[6], 120f), t, CrabRise);
                        DrawClaws(sb, way, t);
                        break;
                    default:
                        DrawFall(sb, sky, SceneAt + new Vector2(-way * 900f, -480f), t, 18f);
                        DrawSerpent(sb, t);
                        break;
                }
            }
        }

        // Созвездие поверх тела: звёзды в узлах и тихие линии между ними. Ниже круга не видно
        private void DrawFigureStars(SpriteBatch sb, Vector2[] stars, byte[] lines, Vector2 at, float turn, float flip, float size, float alpha, float t)
        {
            float floor = SceneAt.Y - 8f;
            for (int i = 0; i < lines.Length; i += 2)
            {
                Vector2 a = PartPoint(at, turn, flip, size, stars[lines[i]]), b = PartPoint(at, turn, flip, size, stars[lines[i + 1]]);
                if (a.Y < floor && b.Y < floor)
                    DrawLink(sb, Snap(a), Snap(b), 1f, LineColor * (0.34f * alpha), 0);
            }
            for (int i = 0; i < stars.Length; i++)
            {
                Vector2 star = PartPoint(at, turn, flip, size, stars[i]);
                if (star.Y < floor)
                    DrawStar(sb, Snap(star), 3, i % 4 == 1, 0.5f + 0.5f * MathF.Sin(t * 0.15f + i * 2.1f), 0.1f, alpha);
            }
        }

        private void DrawWhaleWarning(SpriteBatch sb, float t)
        {
            float up = Ramp(t, 4f, WhaleBreach), down = Ramp(t, 66f, WhaleFall);
            float heatUp = t < WhaleBreach ? 0.96f * up : 1.75f - 0.1f * (t - WhaleBreach), heatDown = t < WhaleFall ? 0.96f * down : 0f;
            Shaded(sb, () =>
            {
                if (heatUp > 0f && t < WhaleBreach + 12)
                    AscensionSky.DrawPillar(sb, SceneAt + new Vector2(_aim[0], 0f), WhaleFat * 3f, ChimeHigh, heatUp, 0.2f);
                if (heatDown > 0f)
                    AscensionSky.DrawPillar(sb, SceneAt + new Vector2(_aim[1], 0f), WhaleFat * 3f, ChimeHigh, heatDown, 0.7f);
            });
            if (up is > 0f and < 1f)
                DrawMark(sb, SceneAt + new Vector2(_aim[0], 0f), 118f, Ramp(t, WhaleLock, WhaleBreach), Ramp(t, 4f, 14f));
            if (down is > 0f and < 1f)
                DrawMark(sb, SceneAt + new Vector2(_aim[1], 0f), 118f, Ramp(t, WhaleAim, WhaleFall), Ramp(t, 66f, 76f));
        }

        private void DrawClaws(SpriteBatch sb, int first, float t)
        {
            for (int k = 0; k < CrabSlams; k++)
            {
                float left = SlamAt(k) - t;
                if (left is > 0f and < CrabGap - 4f)
                    DrawMark(sb, SceneAt + new Vector2(_aim[2 + k], 0f), 78f, Ramp(left, CrabLock, 0f), Ramp(left, CrabGap - 4f, CrabGap - 12f));
            }
            float pinch = Ramp(t, PinchSet + 4f, PinchSet + 14f) * (1f - Ramp(t, PinchHit - 4f, PinchHit));
            if (pinch > 0f)
            {
                // стрелки бегут по кругу к месту, где клешни сойдутся
                for (int side = -1; side <= 1; side += 2)
                {
                    for (int i = 0; i < 7; i++)
                    {
                        float u = (i + t * 0.07f) % 7f / 7f;
                        Vector2 at = SceneAt + new Vector2(MathHelper.Lerp(side * (DiscHalf - 30f), _aim[5] + side * 24f, u), -66f);
                        Chevron(sb, Snap(at), -side, 26, Color.Lerp(WarmTip, WarmRay, u) * (pinch * Pulse(u * 0.9f + 0.05f)));
                    }
                }
            }
            Vector2 body = SceneAt + CrabBody(t);
            float gather = BeastGather(Beast.Crab, t);
            Shaded(sb, () =>
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    (Vector2 at, float turn, float open) = ClawPose(side, first, t);
                    Vector2 wrist = SceneAt + at;
                    float busy = PinchBusy(t);
                    for (int k = 0; k < CrabSlams; k++)
                    {
                        if ((k % 2 == 0 ? first : -first) == side)
                            busy = MathF.Max(busy, Ramp(SlamAt(k) - t, CrabGap, CrabLock) * (1f - Ramp(t - SlamAt(k), 10f, 24f)));
                    }
                    PutArm(body + new Vector2(side * 176f, -22f), wrist, side, 1.9f, 0.5f);
                    PutClaw(wrist, turn, ClawFlip(side), open, ClawSize, 0.6f);
                    SkyBeast.Draw(sb, new SkyBeast.Look(0.2f + 0.8f * busy, gather, 0.55f * busy * CrabAnger(t)));
                }
            });
        }

        private static float PinchBusy(float t) => Ramp(t, PinchSet, PinchSet + 14f) * (1f - Ramp(t, PinchHit + 8f, CrabSink));

        // Уголок в арт-пикселях остриём в сторону way
        private static void Chevron(SpriteBatch sb, Vector2 at, int way, int half, Color color)
        {
            for (int y = -half; y <= half; y += 2)
                Pixels(sb, at + new Vector2(-way * Math.Abs(y) / 2 * 2 / 2 / 2 * 2, y), 6, 2, color);
        }

        private void DrawSerpent(SpriteBatch sb, float t)
        {
            float bite = BiteClock(t), gape = bite < 0f ? 0.15f : bite < BiteWarn ? Ramp(bite, 0f, 8f) : 1f - Ramp(bite, BiteWarn + BiteRun - 4, BiteWarn + BiteRun + 4) * 0.85f;
            float aim = bite is >= 0f and < BiteWarn ? Ramp(bite, 0f, BiteWarn) : 0f, run = bite is >= BiteWarn and < BiteWarn + BiteRun ? 1f : 0f;
            Vector2 head = SceneAt + _serpent, way = _serpentTurn.ToRotationVector2();
            if (aim > 0f)
            {
                Vector2 from = Snap(head + way * 190f), to = Snap(head + way * 900f);
                DrawLink(sb, from, to, Ramp(aim, 0f, 0.5f), WarmTip * (0.4f * aim), 2);
                DrawLink(sb, from, to, Ramp(aim, 0f, 0.5f), Color.Lerp(WarmRay, Color.White, aim) * (0.4f + 0.6f * aim), 0);
            }
            for (int i = 0; i < 10 && run > 0f; i++)
            {
                Vector2 side = new Vector2(-way.Y, way.X) * ((Hash(i * 3) - 0.5f) * 130f);
                for (int k = 0; k < 9; k++)
                    Pixels(sb, Snap(head + side - way * (60f + 90f * Hash(i + (int)t) + k * 14f)), 4, 4, WarmTip * (0.7f * (1f - k / 9f)));
            }
            Shaded(sb, () =>
            {
                for (int link = SerpentLinks; link >= 0; link--)
                {
                    Vector2 at = SerpentPoint(link * SerpentStep, out float turn);
                    PutLink(link, SceneAt + at, link == 0 ? _serpentTurn : turn, SerpentSize, gape);
                }
                SkyBeast.Draw(sb, new SkyBeast.Look(0.55f + 0.45f * MathF.Max(aim, run), Ramp(t, 0f, 8f) * (1f - Ramp(t, BeastTicks[2] - 10, BeastTicks[2])), 0.5f * Pulse(aim * 0.9f) + 0.2f * run));
            });
            for (int link = 2; link < SerpentLinks; link += 3)
                DrawStar(sb, Snap(SceneAt + SerpentPoint(link * SerpentStep, out _)), 3, link % 2 == 0, 0.5f + 0.5f * MathF.Sin(t * 0.2f + link), 0f, 0.9f);
        }

        // ---------- ЗВУК И ИСКРЫ ----------

        private void BeastSounds(int n, float since)
        {
            if (since == 12f)
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.6f, Volume = 1f }, NPC.Center);
            for (int i = 0; i < BeastCount; i++)
            {
                float t = BeastClock(i, n, since);
                Beast kind = BeastKind(i, n);
                if (t == 0f)
                {
                    SoundEngine.PlaySound(SoundID.Item25 with { Pitch = -0.4f + i * 0.2f, Volume = 0.9f, MaxInstances = 4 }, NPC.Center);
                    SoundEngine.PlaySound(kind == Beast.Whale ? SoundID.Zombie33 with { Pitch = -0.7f, Volume = 1f, MaxInstances = 2 }
                        : kind == Beast.Crab ? SoundID.DD2_OgreRoar with { Pitch = -0.4f, Volume = 0.8f, MaxInstances = 2 }
                        : SoundID.DD2_WyvernScream with { Pitch = -0.2f, Volume = 0.9f, MaxInstances = 2 }, SceneAt);
                }
                if (kind == Beast.Whale && (t == WhaleBreach || t == WhaleFall))
                {
                    SoundEngine.PlaySound(SoundID.DD2_ExplosiveTrapExplode with { Pitch = t == WhaleBreach ? 0.1f : -0.4f, Volume = 1f, MaxInstances = 3 }, SceneAt);
                    SoundEngine.PlaySound(SoundID.Item27 with { Pitch = -0.5f, Volume = 0.9f, MaxInstances = 3 }, SceneAt);
                    Shake(SceneAt, t == WhaleBreach ? 9f : 14f);
                    DiscSplash(WhaleAt(t).X, 46, 120f);
                }
                else if (kind == Beast.Crab)
                {
                    for (int k = 0; k < CrabSlams; k++)
                    {
                        if (t == SlamAt(k) - CrabLock)
                            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.3f, Volume = 0.6f, MaxInstances = 2 }, SceneAt);
                        else if (t == SlamAt(k))
                            Slam(_aim[2 + k], 9f);
                    }
                    if (t == PinchSet + 8)
                        SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.1f, Volume = 0.8f, MaxInstances = 2 }, SceneAt);
                    else if (t == PinchGo)
                        SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = 0.4f, Volume = 0.9f, MaxInstances = 2 }, SceneAt);
                    else if (t == PinchHit)
                        Slam(_aim[5], 12f);
                }
                else if (kind == Beast.Serpent && BeastHere(kind, t))
                {
                    float bite = BiteClock(t);
                    if (bite == 0f)
                        SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.2f, Volume = 0.6f, MaxInstances = 2 }, SceneAt + _serpent);
                    else if (bite == BiteWarn)
                        SoundEngine.PlaySound(SoundID.DD2_WyvernScream with { Pitch = 0.2f, Volume = 0.8f, MaxInstances = 2 }, SceneAt + _serpent);
                    Vector2 at = SceneAt + SerpentPoint(Main.rand.NextFloat(SerpentLinks * SerpentStep), out _);
                    Spark(at + Main.rand.NextVector2Circular(26f, 26f), Vector2.Zero, 1f);
                }
            }

            void Slam(float x, float strength)
            {
                SoundEngine.PlaySound(SoundID.Item37 with { Pitch = -0.3f, Volume = 1f, MaxInstances = 3 }, SceneAt);
                SoundEngine.PlaySound(SoundID.DD2_ExplosiveTrapExplode with { Pitch = 0f, Volume = 0.8f, MaxInstances = 3 }, SceneAt);
                Shake(SceneAt, strength);
                DiscSplash(x, 26, 70f);
            }
        }

        // Искры от удара по кругу
        private void DiscSplash(float x, int count, float wide)
        {
            for (int i = 0; i < count; i++)
            {
                Vector2 at = SceneAt + new Vector2(x + Main.rand.NextFloat(-wide, wide), -4f);
                var way = new Vector2(Main.rand.NextFloat(-8f, 8f), -Main.rand.NextFloat(2f, 13f));
                if (i % 3 == 0)
                    Spark(at, way, 1.5f);
                else
                    Ember(at, way, Main.rand.NextFloat(1.1f, 1.9f));
            }
        }
    }
}
