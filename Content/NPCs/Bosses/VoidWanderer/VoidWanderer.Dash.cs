using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Screen;

namespace SoADev.Content.NPCs.Bosses
{
    // Рывок: нацеливает посох, и по воздуху ложится строчка — по ней ночь сейчас разойдётся. Приседает, нитки
    // натягиваются, срывается стрелой и рвёт небо насквозь; тормозит посохом, поправляет шляпу, а прореха за ним
    // зашивается (NightRifts). Строчка — настоящий путь: его считает тот же шаг (Sprint), которым он бежит.
    // Пока целится, линия идёт чуть впереди игрока (Ahead); путь выбран — вспыхивает и до самого рывка истончается (DrawAim).
    // Бег фигуры — прореха, тени и нити звёзд — общий с тройным рывком (.Three.cs).
    public partial class VoidWanderer
    {
        private const int DashLock = 22;            // путь выбран, дальше игрок уходит
        private const int DashWindup = 40;
        private const int DashRun = 30;
        private const int DashSkid = 11;            // тормозит посохом
        private const int DashStop = DashSkid + 15;
        private const int DashShortStart = 16;      // после Cord замах короче: игрока уже подтянуло
        private const int DashEnd = DashWindup + DashRun + DashStop;
        private const int DashLink = DashWindup + DashRun + DashSkid;       // в связке шляпу не поправляет
        private const float DashFast = 33f, DashSlow = 12f, DashTau = 11f;      // срывается быстро, дальше накатом
        // Пробегает мимо игрока на DashBeyond. От него бегут — рывок длиннее, а времени на ответ столько же
        private const float DashLength = 625f;      // обычный рывок вместе с торможением
        private const float DashBeyond = 290f, DashLead = 44f, DashShortest = 0.9f, DashLongest = 1.6f;
        private const float DashSteepest = 0.55f;   // бежит, а не падает: предел наклона
        private const float DashLift = 78f;         // середина тела над целью: ступни — вровень с её ногами
        private const float DashAhead = 14f;        // на столько тиков бега линия впереди игрока
        private const float LeadMost = 13f;         // рывок и телепорт линию не забрасывают, px за тик
        private const float LeadHeight = 0.4f;      // прыжок сам свернёт вниз: по высоте упреждение меньше

        private const float DashCut = 54f;          // ниже середины тела: там нижний конец посоха, им он и режет — сквозь игрока

        private Vector2 _dash;          // направление рывка
        private float _dashPass;        // промчавшись мимо этой точки, выравнивается
        private float _dashPower;       // во сколько раз этот рывок длиннее обычного
        private Sprint _sprint;
        private Vector2 _lead;          // скорость цели, сглаженная: линия плывёт за ней, а не дёргается на каждом шаге

        private void WatchLead(Player target)
        {
            Vector2 run = target.velocity;
            if (run.Length() > LeadMost)
                run = Vector2.Normalize(run) * LeadMost;
            _lead = Vector2.Lerp(_lead, run, 0.22f);
        }

        // Где цель окажется через столько тиков, если не свернёт
        private Vector2 Ahead(Player target, float ticks) => target.Center + new Vector2(_lead.X, _lead.Y * LeadHeight) * ticks;

        private static float Rush(float t, float fast, float slow, float tau) => slow + (fast - slow) * MathF.Exp(-t / tau);

        // Шаг рывка. Один и тот же — и для бега, и для строчки перед ним
        private struct Sprint
        {
            public Vector2 At, Way;
            public float Pass, Power;
            public bool Walled;
            private float _level, _grip;        // сколько осталось наклона; сколько скорости оставила стенка мешка

            public Sprint(Vector2 at, Vector2 way, float pass, float power, bool walled)
            {
                At = at;
                Way = way;
                Pass = pass;
                Power = power;
                Walled = walled;
                _level = _grip = 1f;
            }

            // t — тик бега, с первого
            public Vector2 Step(float t)
            {
                if ((At.X - Pass) * Way.X > 0f)
                    _level *= 0.88f;            // сверху вниз сквозь игрока, но не в землю
                float speed = Rush(MathF.Min(t, DashRun), DashFast, DashSlow, DashTau) * MathF.Pow(0.82f, MathF.Max(0f, t - DashRun)) * Power;
                Vector2 velocity = new Vector2(Way.X, Way.Y * _level) * speed;
                velocity *= _grip;
                if (Walled)
                {
                    Vector2 free = velocity;
                    velocity = StayIn(At, free);
                    if (Vector2.Distance(velocity, free) > 2f)
                        _grip *= 0.8f;
                }
                At += velocity;
                return velocity;
            }
        }

        private void Dash(Player target)
        {
            if (Timer <= DashWindup)
            {
                NPC.velocity *= 0.86f;
                if (Timer <= DashLock)
                {
                    NPC.direction = SideOf(target.Center.X - NPC.Center.X);
                    Vector2 way = Ahead(target, DashAhead) - new Vector2(0f, DashLift) - NPC.Center;
                    way.Y = MathHelper.Clamp(way.Y, -MathF.Abs(way.X) * DashSteepest, MathF.Abs(way.X) * DashSteepest);
                    way.X = MathF.Max(MathF.Abs(way.X), 1f) * NPC.direction;       // упреждение не разворачивает его спиной к игроку
                    _dash = way.SafeNormalize(new Vector2(NPC.direction, 0f));
                    // Столько он успеет убежать, пока его догоняют
                    float flees = MathF.Max(0f, target.velocity.X * NPC.direction) * DashLead;
                    _dashPass = target.Center.X + flees * 0.6f * NPC.direction;
                    _dashPower = MathHelper.Clamp((MathF.Abs(target.Center.X - NPC.Center.X) + flees + DashBeyond) / DashLength, DashShortest, DashLongest);
                    if (Timer == DashLock && Server)
                        NPC.netUpdate = true;
                }
                else
                    NPC.velocity -= _dash * 0.24f;      // подаётся назад, как натянутая тетива
                return;
            }

            float t = Timer - DashWindup;
            if (t <= 1f || _sprint.Way != _dash)
                _sprint = new Sprint(NPC.Center, _dash, _dashPass, _dashPower, InCloak);
            _sprint.At = NPC.Center;
            NPC.velocity = _sprint.Step(t);
            if (Server && Timer >= DashLink && Timer < DashEnd && ChainDash(target))
                return;
            if (Timer >= DashEnd)
            {
                Side = SideOf(NPC.Center.X - target.Center.X);
                Enter(EState.Walk);
            }
        }

        // Чем ранит бегущий: тело без шляпы и края мешка. Один размер у него и у двойников
        private static Rectangle RunBox(Vector2 center) => Utils.CenteredRectangle(center + new Vector2(0f, 24f), new Vector2(84f, 132f));

        private int DashAct
        {
            get
            {
                float t = Timer - DashWindup;
                if (t <= 0f)
                    return BraceFirst + (Timer <= DashLock ? 0 : 1);
                if (t <= 5f)
                    return LaunchFrame;
                if (t <= DashRun)
                    return RunFrame(t - 5f);
                return SkidFirst + (t <= DashRun + DashSkid ? 0 : 1);
            }
        }

        // ---------- БЕГ: ПРОРЕХА, ТЕНИ, НИТИ ----------

        // Тянут нить те звёзды, что на бегу не мельтешат
        private static readonly Star[] StreakStars = { Star.StaffTop, Star.CrownFront, Star.BrimBack, Star.ShoulderNear, Star.Hip, Star.StaffFoot };
        private const int StreakLength = 30;
        private const int ShadeEvery = 5, ShadeTicks = 22, ShadeCount = 6;

        private struct Shade
        {
            public Vector2 Corner;
            public int Frame, Facing, Age;
        }

        // След одной фигуры: он сам и двойники из тройного рывка
        private sealed class RunTrail
        {
            public NightRifts.Rift Rift;
            public readonly Vector2[,] Streak = new Vector2[StreakStars.Length, StreakLength];
            public int Length;
            public readonly Shade[] Shades = new Shade[ShadeCount];
            public int NextShade;
            public bool Running;
            public Vector2 From, Way;       // откуда сорвался
            public int Since = 999;         // тиков с тех пор

            public void Clear()
            {
                Rift?.Finish();
                Rift = null;
                Length = 0;
                Running = false;
                Since = 999;
                for (int i = 0; i < ShadeCount; i++)
                    Shades[i].Age = ShadeTicks;
            }
        }

        private readonly RunTrail[] _runs = { new(), new(), new() };

        private void ForgetTrail()
        {
            foreach (RunTrail run in _runs)
                run.Clear();
            NightRifts.Clear();
        }

        private void UpdateRuns()
        {
            bool dash = State == EState.Dash && Timer > DashWindup && Timer <= DashWindup + DashRun + 4;
            if (State == EState.Three)
            {
                for (int i = 0; i < ThreeCount; i++)
                    Follow(i, _figures[i].Center, _figures[i].Dash, _figures[i].Frame, _figures[i].Direction, LungeRuns(LungeClock(i)));
            }
            else
            {
                Follow(0, NPC.Center, _dash, _frame, _facing, dash);
                Follow(1, default, default, 0, 1, false);
                Follow(2, default, default, 0, 1, false);
            }
            if (State == EState.Dash)
                UpdateDash();
        }

        private void Follow(int i, Vector2 center, Vector2 way, int frame, int facing, bool running)
        {
            RunTrail run = _runs[i];
            run.Since++;
            for (int k = 0; k < ShadeCount; k++)
                run.Shades[k].Age++;
            if (!running)
            {
                if (run.Running)
                {
                    run.Rift?.Finish();
                    run.Rift = null;
                }
                run.Running = false;
                run.Length = Math.Max(0, run.Length - 3);
                return;
            }

            Vector2 corner = CornerAt(center, facing), cut = center + new Vector2(0f, State == EState.Dash ? DashCut : 0f);
            if (!run.Running)
            {
                run.Running = true;
                run.Length = 0;
                run.Since = 0;
                run.From = center;
                run.Way = way;
                run.Rift = NightRifts.Open(cut, way, i > 0, State == EState.Three ? 0.8f : 1f);
                LaunchBurst(center, way, State == EState.Three ? 12 : 26);
            }
            run.Rift.Extend(cut);
            if (run.Since % ShadeEvery == 0)
            {
                run.Shades[run.NextShade] = new Shade { Corner = corner, Frame = frame, Facing = facing };
                run.NextShade = (run.NextShade + 1) % ShadeCount;
            }
            for (int s = 0; s < StreakStars.Length; s++)
            {
                Vector2 at = PointIn(corner, facing, StarAt(frame, (int)StreakStars[s]));
                if (run.Length == 0)
                {
                    for (int k = 0; k < StreakLength; k++)
                        run.Streak[s, k] = at;
                    continue;
                }
                // Кадры переставляют звёзды рывками: нить идёт за ними плавно
                for (int k = StreakLength - 1; k > 0; k--)
                    run.Streak[s, k] = run.Streak[s, k - 1];
                run.Streak[s, 0] = new Vector2(at.X, MathHelper.Lerp(run.Streak[s, 1].Y, at.Y, 0.4f));
            }
            run.Length = Math.Min(run.Length + 1, StreakLength);
            for (int k = 0; k < 2; k++)
                Spark(center + Main.rand.NextVector2Circular(54f, 74f), way * Main.rand.NextFloat(2f, 5f), Main.rand.NextFloat(0.8f, 1.3f));
        }

        private static void LaunchBurst(Vector2 at, Vector2 way, int count)
        {
            for (int i = 0; i < count; i++)
                Spark(at + Main.rand.NextVector2Circular(30f, 50f), -way.RotatedByRandom(0.7f) * Main.rand.NextFloat(3f, 13f), Main.rand.NextFloat(1f, 1.6f));
        }

        // ---------- КАЖДЫЙ ТИК ----------

        private void UpdateDash()
        {
            float t = Timer - DashWindup;
            if (t <= 0f)
            {
                // Звёзды стекаются к посоху
                if (Main.rand.NextFloat() < Ramp(Timer, 4f, DashWindup))
                {
                    Vector2 tip = StarWorld(Star.StaffTop), off = Main.rand.NextVector2CircularEdge(90f, 90f) * Main.rand.NextFloat(0.5f, 1f);
                    Spark(tip + off, -off / 13f, Main.rand.NextFloat(0.7f, 1.1f));
                }
                return;
            }
            if (t == 1f)
            {
                ScreenShake.Punch(NPC.Center, _dash, 8f, 7f, 16, 1600f, "SoADev:VoidWanderer");
                CameraFocusFx.ZoomPunch(0.03f);
            }
            // Пронёсся мимо игрока этой машины
            float side = (NPC.Center.X - Main.LocalPlayer.Center.X) * _dash.X;
            if (t <= DashRun && side <= 0f && side + NPC.velocity.X * _dash.X > 0f && MathF.Abs(NPC.Center.Y - Main.LocalPlayer.Center.Y) < 260f)
            {
                ScreenShake.Punch(NPC.Center, _dash, 5f, 9f, 14, 900f, "SoADev:VoidWandererPass");
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = 0.6f, Volume = 0.8f }, NPC.Center);
            }
            // Из-под пяток и посоха летят искры
            float skid = t - DashRun;
            if (skid is > 0f and <= DashSkid)
            {
                float power = 1f - skid / (DashSkid + 4f);
                foreach (Star heel in (ReadOnlySpan<Star>)[Star.FootNear, Star.FootFar, Star.StaffFoot])
                {
                    for (int i = 0; i < 2; i++)
                        Spark(StarWorld(heel) + new Vector2(0f, 2f), new Vector2(_dash.X * Main.rand.NextFloat(2f, 11f), -Main.rand.NextFloat(0.5f, 7f)) * power, Main.rand.NextFloat(1f, 1.5f));
                }
            }
        }

        private void DashSounds()
        {
            float t = Timer - DashWindup;
            if (Heard(DashLock))
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.35f, Volume = 0.7f }, NPC.Center);
            else if (t == 1f)
            {
                SoundEngine.PlaySound(SoundID.DD2_GhastlyGlaivePierce with { Pitch = -0.2f, Volume = 1f }, NPC.Center);
                SoundEngine.PlaySound(SoundID.DD2_WyvernDiveDown with { Pitch = 0.2f, Volume = 0.8f }, NPC.Center);
            }
            else if (t == DashRun + DashSkid + 6)
                SoundEngine.PlaySound(SoundID.Item25 with { Pitch = 0.7f, Volume = 0.45f }, NPC.Center);       // блик на шляпе
        }

        // ---------- РИСУНОК ----------

        // Замах: снизу вверх по созвездию бежит свет — ступни, колени, пояс, плечи, посох. В рывке вспыхивает
        // всё разом; поправил шляпу — блик на полях
        private static readonly byte[] DashOrder = { 4, 3, 3, 4, 5, 4, 5, 2, 1, 0, 1, 0, 4, 4, 4, 4, 8, 6 };

        private float DashFlare(int star)
        {
            float t = Timer - DashWindup;
            if (t <= 0f)
            {
                float wave = Pulse((Timer - DashLock + 2f - DashOrder[star] * 1.5f) / 10f) * 0.8f;
                return star == (int)Star.StaffTop ? MathF.Max(wave, Ramp(Timer, DashLock - 2f, DashWindup)) : wave;
            }
            float burst = 1f - Ramp(t, 0f, 9f);
            if (star == (int)Star.StaffTop)
                return MathF.Max(burst, 1f - Ramp(t, DashRun, DashRun + DashSkid));
            return star == (int)Star.BrimFront ? MathF.Max(burst, Pulse((t - DashRun - DashSkid - 4f) / 10f)) : burst;
        }

        // Под ним: строчка впереди, удар рывка, волна перед грудью, борозда торможения
        private void DrawDash(SpriteBatch sb)
        {
            float t = Timer - DashWindup;
            if (t <= DashRun)
            {
                Sprint ahead = t > 0f ? _sprint : new Sprint(NPC.Center, _dash, _dashPass, _dashPower, InCloak);
                ahead.At = NPC.Center;
                Span<Vector2> path = stackalloc Vector2[DashRun + DashSkid + 1];
                int n = 0;
                for (float s = MathF.Max(t, 0f); s <= DashRun + DashSkid && n < path.Length; s++)
                {
                    path[n++] = ahead.At + new Vector2(0f, DashCut);
                    ahead.Step(s + 1f);
                }
                float grown = Ease(Ramp(Timer, 2f, DashLock - 8)), locked = Ramp(Timer, DashLock, DashWindup);
                if (t <= 0f)
                {
                    // Бежит почти по прямой: линия — ломаная того же пути
                    const int link = 5;
                    float before = 0f;
                    for (int i = 0; i + 1 < n * grown; i += link)
                    {
                        Vector2 a = path[i], b = path[Math.Min(i + link, n - 1)];
                        DrawAim(sb, a, b, 1f, locked, Pulse(Ramp(Timer, DashLock - 1, DashLock + 9)), Timer, false, 1f, i, before);
                        before += Vector2.Distance(a, b);
                    }
                }
                if (locked > SeamTorn)
                    DrawSeam(sb, path[..n], Ease(Ramp(Timer, 2f, DashLock - 4)), Ramp(Timer, DashLock, DashWindup), Pulse(Ramp(Timer, DashLock - 2, DashLock + 9)), Timer, false, 1f);
            }
            DrawLaunch(sb, _runs[0], 1f);
            if (t > 0f && t <= DashRun + 4)
                DrawBow(sb, NPC.Center, _dash, Ramp(NPC.velocity.Length(), DashSlow, DashFast * 0.8f) * Ramp(t, 0f, 3f), Timer);
            float skid = t - DashRun;
            if (skid > 0f)
            {
                // Две борозды света под пятками
                float fade = 1f - Ramp(skid, DashSkid - 2, DashStop - 4);
                Vector2 heel = StarWorld(Star.FootNear) + new Vector2(0f, 6f);
                float length = 130f * Ramp(skid, 0f, 6f);
                DrawLink(sb, Snap(heel), Snap(heel - _dash * length), 1f, RayColor * (0.9f * fade), 0);
                DrawLink(sb, Snap(heel + new Vector2(22f, 4f) * NPC.direction), Snap(heel - _dash * length * 0.6f + new Vector2(0f, 4f)), 1f, RayTip * (0.8f * fade), 0);
            }
        }

        // Линия прицела. grown — сколько вытянулось; locked — путь выбран: 0 — только что, 1 — сейчас сорвётся, и линия
        // к этому мигу сходится в нить; flash — сам миг выбора. По линии бегут уголки: видно, откуда и куда.
        // before — сколько линии уже нарисовано до этого отрезка, если она ломаная
        private static void DrawAim(SpriteBatch sb, Vector2 from, Vector2 to, float grown, float locked, float flash, float clock, bool cold, float alpha, int salt, float before = 0f)
        {
            float hot = MathF.Max(flash, locked > 0f ? 1f : 0f);
            int thick = locked > 0f ? 1 + (int)MathF.Round(5f * (1f - locked)) : 1;
            Color rim = Color.Lerp(cold ? RayTip : IrisColors[0], cold ? RayColor : IrisColors[2], hot);
            DrawBeam(sb, from, to, 0f, grown, thick + 6, NightEdge * (0.40f * alpha), 0f, salt);
            DrawBeam(sb, from, to, 0f, grown, thick + 3, rim * ((0.42f + 0.40f * hot) * alpha), 0f, salt);
            DrawBeam(sb, from, to, 0f, grown, thick, Color.Lerp(LineColor, Color.White, hot) * ((0.70f + 0.30f * hot) * alpha), 0f, salt);

            const float gap = 84f;
            Vector2 way = to - from;
            float length = way.Length();
            if (length < 1f)
                return;
            way /= length;
            Vector2 side = new(-way.Y, way.X);
            for (float s = ((clock * (locked > 0f ? 11f : 5f) - before) % gap + gap) % gap; s < length * grown; s += gap)
            {
                Vector2 tip = from + way * s;
                if (!Shown(tip, 40f))
                    continue;
                for (int k = 1; k <= 5; k++)
                {
                    foreach (int turn in (ReadOnlySpan<int>)[-1, 1])
                        Pixels(sb, Snap(tip - way * (k * 2f) + side * (turn * (k * 2f + 2f))), 4, 4, Color.Lerp(rim, Color.White, 0.45f) * ((1f - k * 0.13f) * alpha));
                }
            }
        }

        private static bool Shown(Vector2 at, float slack) => at.X > Eye.X - slack && at.Y > Eye.Y - slack
            && at.X < Eye.X + Main.screenWidth + slack && at.Y < Eye.Y + Main.screenHeight + slack;

        private const float SeamTorn = 0.35f;       // до этого путь показывает одна линия прицела

        // Строчка будущей прорехи. grown — сколько прошито; tight — нитки натянуты: ткань под ними уже расходится
        // щелью, и держат её одни стежки накрест; flash — путь только что выбран
        private static void DrawSeam(SpriteBatch sb, ReadOnlySpan<Vector2> path, float grown, float tight, float flash, float clock, bool cold, float alpha)
        {
            const float step = 10f, stitch = 6f;        // шаг и длина стежка, арт-пиксели
            bool torn = tight > SeamTorn;               // расходится вся разом, а не кусками
            float total = 0f;
            for (int i = 1; i < path.Length; i++)
                total += Vector2.Distance(path[i - 1], path[i]) / 2f;
            if (total < step)
                return;
            float march = tight > 0f ? 0f : clock * 0.5f % step;
            Color thread = Color.Lerp(cold ? RayTip : LineColor, Color.White, MathF.Max(flash, tight * 0.7f));
            Vector2 lastTop = default, lastLow = default;
            int at = 1;
            float before = 0f;
            for (float s = march; s < total * grown; s += step)
            {
                float length = Vector2.Distance(path[at - 1], path[at]) / 2f;
                while (at < path.Length - 1 && before + length < s)
                {
                    before += length;
                    at++;
                    length = Vector2.Distance(path[at - 1], path[at]) / 2f;
                }
                Vector2 way = (path[at] - path[at - 1]).SafeNormalize(Vector2.UnitX), normal = new(-way.Y, way.X);
                Vector2 p = path[at - 1] + way * ((s - before) * 2f);
                float fade = alpha * MathF.Min(1f, (total - s) / 60f) * (0.6f + 0.4f * MathF.Max(tight, flash));
                // Щель дрожит и шире всего посередине
                float gap = tight * tight * 13f * MathF.Min(1f, MathF.Min(s + 8f, total - s) / 70f) * (0.8f + 0.2f * MathF.Sin(s * 0.7f + clock * 1.9f));
                Vector2 top = p - normal * gap, low = p + normal * gap;
                if (!torn || gap < 1f)
                {
                    Stroke(sb, p, p + way * stitch * 2f, NightEdge * (0.6f * fade), 2);
                    Stroke(sb, p, p + way * stitch * 2f, thread * fade, 0);
                    if (tight > 0f)
                        Stroke(sb, p + way * stitch - normal * 5f, p + way * stitch + normal * 5f, thread * fade, 0);
                }
                else if (lastTop != default)
                {
                    Color lip = cold ? RayTip : IrisColor(s * 0.008f + clock * 0.02f);
                    for (float inside = -gap + 2f; inside < gap; inside += 2f)
                        Stroke(sb, p - way * step * 2f + normal * inside, p + normal * inside, Color.Lerp(NightEdge, lip, 0.28f) * fade, 0);
                    Stroke(sb, lastTop, top, lip * fade, 1);
                    Stroke(sb, lastLow, low, lip * fade, 1);
                    Stroke(sb, lastTop - normal * 4f, low + normal * 4f, thread * fade, 0);
                    Stroke(sb, lastLow + normal * 4f, top - normal * 4f, thread * fade, 0);
                }
                lastTop = top;
                lastLow = low;
            }
        }

        internal static void Stroke(SpriteBatch sb, Vector2 a, Vector2 b, Color color, int edge)
        {
            Vector2 d = (b - a) / 2f;
            int steps = Math.Max(1, (int)MathF.Round(MathF.Max(MathF.Abs(d.X), MathF.Abs(d.Y))));
            var pen = new Pen(sb, color, edge);
            for (int i = 0; i <= steps; i++)
                pen.Put((int)MathF.Round(a.X / 2f + d.X * i / steps), (int)MathF.Round(a.Y / 2f + d.Y * i / steps));
            pen.Lift();
        }

        // Откуда сорвался: ударное кольцо, раскрытое назад, и вспышка
        private static void DrawLaunch(SpriteBatch sb, RunTrail run, float size)
        {
            const float ticks = 17f;
            if (run.Since >= ticks)
                return;
            float p = (run.Since + 1f) / ticks, left = 1f - p, far = 1f - left * left * left;
            float back = (-run.Way).ToRotation();
            for (int i = 0; i < 3; i++)
            {
                float open = (1.25f - i * 0.25f) * (0.6f + 0.4f * p);
                Color tone = i == 0 ? Color.White : i == 1 ? RayColor : IrisColor(0.1f + p * 0.3f);
                DrawArc(sb, run.From, (26f + 150f * far) * size * (1f - i * 0.17f), back - open, open * 2f, tone * (left * (1f - i * 0.2f)), i == 0 && p < 0.5f ? 2 : 0);
            }
            if (run.Since < 8)
                DrawStar(sb, Snap(run.From), (int)(13f * size * (1f - run.Since / 8f)) + 2, false, 1f, 0.4f, 1f);
        }

        // Ночь сминается перед грудью: волны-дуги, хвосты сносит назад
        private static void DrawBow(SpriteBatch sb, Vector2 center, Vector2 way, float power, float clock)
        {
            if (power <= 0.05f)
                return;
            Vector2 normal = new(-way.Y, way.X);
            for (int i = 0; i < 3; i++)
            {
                float nose = 146f + i * 14f + 3f * MathF.Sin(clock * 1.3f + i), span = 104f + i * 16f;
                Color tone = (i == 0 ? Color.White : i == 1 ? RayColor : IrisColor(clock * 0.02f)) * (power * (0.85f - i * 0.22f));
                var pen = new Pen(sb, tone, i == 0 ? 1 : 0);
                const int steps = 120;
                for (int k = 0; k <= steps; k++)
                {
                    float u = k / (float)steps * 2f - 1f, far = MathF.Abs(u);
                    // к краям волна рвётся на штрихи
                    if (far > 0.45f && (k * 2 + (int)(clock * 3f)) % 17 > 17f * (1.35f - far))
                    {
                        pen.Lift();
                        continue;
                    }
                    Vector2 p = center + way * (nose - u * u * (90f + 150f * power)) + normal * (u * span);
                    pen.Put((int)MathF.Floor(p.X / 2f), (int)MathF.Floor(p.Y / 2f));
                }
                pen.Lift();
            }
        }

        // Отставшие тени: каждая стоит там, где он был, и рассыпается на звёзды
        private void DrawShades(SpriteBatch sb, int i)
        {
            foreach (Shade shade in _runs[i].Shades)
            {
                if (shade.Age >= ShadeTicks || shade.Corner == Vector2.Zero)
                    continue;
                float left = 1f - shade.Age / (float)ShadeTicks;
                // Одним цветом: вблизи тень не спорит с ним самим
                DrawSheets(sb, shade.Corner, shade.Frame, shade.Facing, Color.Lerp(i > 0 ? RayTip : IrisColor(0.02f + shade.Age * 0.022f), Color.White, 0.16f), 0.10f + 0.52f * left * left, shade: true);
            }
        }

        // Звёзды тянут за собой свет, как на снимке с долгой выдержкой: широкое цветное зарево, по нему — белая жила
        private void DrawStreaks(SpriteBatch sb, int i)
        {
            RunTrail run = _runs[i];
            for (int s = 0; s < StreakStars.Length && run.Length > 1; s++)
            {
                bool bright = StreakStars[s] is Star.StaffTop or Star.Hip;
                Color head = i == 0 && Warm((int)StreakStars[s]) ? WarmRay : bright ? Color.White : RayColor;
                for (int k = 1; k < run.Length; k++)
                {
                    float left = 1f - k / (float)StreakLength;
                    Color glow = i > 0 ? RayTip : IrisColor(s * 0.17f + k * 0.03f);
                    Stroke(sb, run.Streak[s, k - 1], run.Streak[s, k], glow * (left * (bright ? 0.42f : 0.30f)), left > 0.55f ? 4 : 2);
                    Stroke(sb, run.Streak[s, k - 1], run.Streak[s, k], Color.Lerp(glow, head, MathF.Sqrt(left)) * MathF.Min(1f, left * 1.5f), left > (bright ? 0.45f : 0.75f) ? 1 : 0);
                }
            }
        }
    }
}
