using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics;

namespace SoADev.Content.NPCs.Bosses
{
    // Полярная звезда: последнее перед вознесением. Посох в небо — тело рассеивается, остаётся одно созвездие, и бить
    // нечего: пока ночь кружит вокруг полюса, он неуязвим, надо продержаться. Узоры — PoleDance, небо — PoleSky.
    //   Начинается на сильной доле (_poleLead) и кончается на границе фразы (_poleLong): с её первой долей ночь уже
    //   отмотана, звёзды снова собрали его тело, и сразу вступает вознесение.
    //   Вокруг — граница PoleDance.Edge: стянулась — наружу не выйти. Внутри нет веса: все летают одинаково, во все
    //   стороны, с крыльями и без (WandererHoldPlayer.Glide). Звёзды задевают только сердце — точку в груди игрока,
    //   она светится (WandererHeartLayer).
    public partial class VoidWanderer
    {
        private const int PoleRise = 54, PoleLeast = 84;    // посох поднят; раньше танец не начнётся
        private const int PoleClose = 70, PoleShut = 14;    // за столько до начала граница пошла внутрь и сомкнулась
        private const int PoleSlack = 420;                  // песня потерялась: ждать фразу дольше незачем
        private const float PoleWide = 1200f;
        private const float PoleCallBeats = 9f;             // за столько до конца спрашивает у песни фразу
        private const float HeartRadius = 2f, GrazeNear = 20f;

        private int _poleLead = PoleLeast, _poleLong = 1200;    // тики: до начала, сам танец
        private PoleDance _dance;
        private int _danceSeed;
        private float _poleHit;         // граница вспыхивает, когда о неё ударились
        private float _poleHitAt;       // где, радианы
        private int _graze;

        private void SendPole(BinaryWriter writer)
        {
            writer.Write((short)_poleLead);
            writer.Write((short)_poleLong);
        }

        private void ReceivePole(BinaryReader reader)
        {
            _poleLead = reader.ReadInt16();
            _poleLong = reader.ReadInt16();
        }

        private PoleDance Dance
        {
            get
            {
                if (_dance == null || _danceSeed != _seed || _dance.Long != _poleLong)
                {
                    _dance = new PoleDance(_seed, _poleLong, Main.expertMode);
                    _danceSeed = _seed;
                }
                return _dance;
            }
        }

        // Тики танца; меньше нуля — ещё не начался
        private float PoleClock => Running - _poleLead;
        private float PoleLeft => _poleLong - PoleClock;

        // Телом он здесь: рассеялся к началу, собрался к концу
        private float PoleFlesh => MathF.Max(1f - Ramp(PoleClock, -34f, -8f), Ramp(PoleLeft, PoleDance.Beat * 2.4f, PoleDance.Beat * 0.6f));

        private int PoleAct => Timer < 6f ? -1 : Clip(Timer - 6f, PlantFirst, [PoleRise - 18, 8, 10]);

        // Зовётся из PlaceAttack, только сервер: где полюс и сколько длится танец
        private void FindPole(Player target)
        {
            // Круг помещается в небо целиком: игрок у нижнего его края, а поднимает его туда сама граница
            float best = float.MaxValue;
            for (float up = 240f; up <= 800f; up += 80f)
            {
                for (int side = -2; side <= 2; side++)
                {
                    Vector2 at = target.Center + new Vector2(side * 120f, -up);
                    float cost = MathF.Abs(side) * 1.5f + MathF.Max(0f, up - 400f) / 40f;
                    for (float x = -480f; x <= 480f; x += 48f)
                    {
                        for (float y = -480f; y <= 480f; y += 48f)
                        {
                            if (x * x + y * y > 500f * 500f)
                                continue;
                            Point tile = (at + new Vector2(x, y)).ToTileCoordinates();
                            cost += tile.Y < 50 ? 4f : WorldGen.InWorld(tile.X, tile.Y, 5) && WorldGen.SolidTile(tile.X, tile.Y) ? 1f : 0f;
                        }
                    }
                    if (cost < best)
                    {
                        best = cost;
                        _anchor = Snap(at);
                    }
                }
            }
            _poleLead = WandererMusic.ToPhrase(2, PoleLeast);
            _poleLong = WandererMusic.ToPhrase(PhraseBars, _poleLead + (int)MathF.Ceiling(PoleDance.Least * PoleDance.Beat)) - _poleLead;
        }

        private void Pole(Player target)
        {
            FaceTarget(target);
            // Держит звезду на конце посоха: она и есть полюс
            Vector2 stand = _anchor + (NPC.Center - StarWorld(Star.StaffTop));
            Vector2 step = (stand - NPC.Center) * (Timer < PoleRise ? 0.09f : 0.4f);
            NPC.velocity = step.Length() > 16f ? Vector2.Normalize(step) * 16f : step;
            _poleHit *= 0.92f;

            float s = PoleClock;
            if (s >= 0f && PoleLeft > PoleDance.Beat && MeAlive)
                PoleBurns(s);
            if (!Server)
                return;
            if (_turnIn == 0 && !_turnCalled && PoleLeft <= PoleCallBeats * PoleDance.Beat)
                PlanTurn();
            if (PoleLeft <= 10f && TurnDue || PoleLeft < -PoleSlack)
                Enter(EState.Ladder);
        }

        private void PoleBurns(float s)
        {
            Player me = Main.LocalPlayer;
            Vector2 heart = me.Center - _anchor;
            if (heart.Length() > PoleDance.Edge + 60f)
                return;
            float near = Dance.Clearance(s, heart) - HeartRadius;
            if (_graze > 0)
                _graze--;
            if (near <= 0f)
                Strike(ArcDamage, _anchor.X);
            else if (near < GrazeNear && _graze == 0 && !me.immune)
            {
                // Прошла впритирку: искра и тихий звон
                _graze = 9;
                SoundEngine.PlaySound(SoundID.Item25 with { Pitch = 0.7f, Volume = 0.22f, MaxInstances = 3 }, me.Center);
                for (int i = 0; i < 3; i++)
                    Spark(me.Center + Main.rand.NextVector2CircularEdge(12f, 12f), Main.rand.NextVector2Circular(2f, 2f), 0.9f);
            }
        }

        // --- Граница ---

        // Стягивается снаружи и по дороге заносит внутрь всех
        private float PoleEdge => MathHelper.Lerp(PoleWide, PoleDance.Edge, Ease(Ramp(PoleClock, -PoleClose, -PoleShut)));

        // Внутри круга веса нет
        internal bool Weightless(Player player) => State == EState.Pole && PoleClock > -PoleClose && Vector2.Distance(player.Center, _anchor) < LoseRange / 2f;

        private void PoleHolds(Player me, WandererHoldPlayer hold)
        {
            if (!Weightless(me))
                return;
            // Клавиш игрок мог и не менять, а место меняется
            if (Main.netMode == NetmodeID.MultiplayerClient && (int)Timer % 6 == 0)
                NetMessage.SendData(MessageID.PlayerControls, -1, -1, null, me.whoAmI);
            hold.Glide();
            float edge = PoleEdge - 14f;
            Vector2 from = me.Center + me.velocity - _anchor;
            float far = from.Length();
            if (far <= edge)
                return;
            Vector2 outward = from / far;
            if (far > edge + 60f && PoleClock > 0f)
                WandererHoldPlayer.Return(me, _anchor + outward * (edge - 20f), _anchor);
            WandererHoldPlayer.Bounce(me, -outward, MathF.Min(3f + (far - edge) * 0.12f, 17f));
            hold.Pushed();
            if (_poleHit < 0.3f && PoleClock > -PoleShut)
                SoundEngine.PlaySound(SoundID.Item25 with { Pitch = -0.5f, Volume = 0.6f, MaxInstances = 3 }, me.Center);
            _poleHit = 1f;
            _poleHitAt = outward.ToRotation();
        }

        // --- Каждый тик у клиента ---

        private float PoleTurn => PoleClock * 0.0035f * Dance.Way;

        // Доля: 1 на ударе, к следующему гаснет
        private float PolePulse => PoleClock < 0f || PoleLeft < PoleDance.Beat ? 0f : MathF.Pow(1f - PoleClock / PoleDance.Beat % 1f, 2f);

        // Пришёлся ли на этот тик миг at
        private bool PoleAt(float at) => PoleClock >= at && PoleClock - 1f < at;

        private void PoleFx()
        {
            if (Main.LocalPlayer.Distance(_anchor) > LoseRange)
                return;                 // не в бою: небо и камера у него свои
            PoleDance dance = Dance;
            float s = PoleClock, back = dance.Back(s), still = dance.Still(s);
            // Звёзды неба тянутся в дуги, как на снимке с выдержкой; ночь пошла назад — собираются в точки
            float open = Ease(Ramp(s, -PoleClose, 14f * PoleDance.Beat));
            float turned = MathF.Min(s, dance.StopAt + (s - dance.StopAt) * 0.12f);
            PoleSky.Show(new PoleSky.View
            {
                Center = _anchor,
                Edge = PoleEdge,
                Turn = dance.Way * (turned * 0.0035f - back * back * 2.6f),
                Trail = MathHelper.Lerp(0.02f + 0.62f * open, 0.02f, back * back),
                Pulse = PolePulse,
                Still = still,
                Fade = Ramp(s, -PoleClose, -PoleShut),
            });
            // Круг держится в кадре целиком, насколько хватает экрана
            CameraFocusFx.Frame(_anchor, 0.85f * Ramp(s, -PoleClose, -PoleShut) * Ramp(PoleLeft, 0f, 30f), 0.32f);

            if (s < -PoleShut && Timer > 10f)
            {
                Vector2 far = Main.rand.NextVector2CircularEdge(1f, 1f);
                Spark(_anchor + far * Main.rand.NextFloat(120f, 420f), -far * 5f, 1.1f);
            }
            if (Timer > PoleRise && Main.rand.NextBool(3))
                Spark(_anchor + Main.rand.NextVector2CircularEdge(34f, 34f), Vector2.Zero, 0.9f);
            if (s < 0f && s > -36f)
            {
                // тело расходится искрами
                for (int i = 0; i < 2; i++)
                    Spark(NPC.Center + Main.rand.NextVector2Circular(46f, 84f), Main.rand.NextVector2Circular(2.4f, 2.4f), 1.1f);
            }
            if (PoleAt(dance.EndAt))
            {
                for (int i = 0; i < 60; i++)
                    Spark(_anchor, Main.rand.NextVector2CircularEdge(1f, 1f) * Main.rand.NextFloat(3f, 13f), Main.rand.NextFloat(1f, 1.7f));
            }
        }

        private void PoleSounds()
        {
            PoleDance dance = Dance;
            const float beat = PoleDance.Beat;
            float s = PoleClock;
            if (Timer == 8f)
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.2f, Volume = 0.8f }, NPC.Center);
            if (PoleAt(-PoleClose))
                SoundEngine.PlaySound(SoundID.DD2_EtherianPortalOpen with { Pitch = -0.5f, Volume = 0.8f }, _anchor);
            if (PoleAt(0f))
            {
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.6f, Volume = 1f }, _anchor);
                SoundEngine.PlaySound(SoundID.Item122 with { Pitch = -0.4f, Volume = 0.6f }, _anchor);
                Shake(_anchor, 5f);
            }
            for (int i = 0; i < 12; i += 2)
            {
                if (PoleAt(i * beat))
                    SoundEngine.PlaySound(SoundID.Item25 with { Pitch = -0.6f + i * 0.05f, Volume = 0.45f, MaxInstances = 3 }, _anchor);
            }
            foreach (PoleDance.Figure figure in dance.Figures)
            {
                for (int i = 0; i < 3; i++)
                {
                    if (PoleAt(figure.From + i * beat * 0.5f))
                        SoundEngine.PlaySound(SoundID.Item25 with { Pitch = 0.1f + i * 0.2f, Volume = 0.45f, MaxInstances = 4 }, _anchor);
                }
                if (PoleAt(figure.From + 2f * beat))
                    SoundEngine.PlaySound(SoundID.Item9 with { Pitch = -0.2f, Volume = 0.9f }, _anchor);
            }
            for (int i = 0; i < 7; i++)
            {
                if (PoleAt((28f + i * 2f) * beat))
                    SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.1f + i * 0.08f, Volume = 0.5f, MaxInstances = 3 }, _anchor);
            }
            if (PoleAt(44f * beat))
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = -0.3f, Volume = 0.8f }, _anchor);
            if (PoleAt(dance.StopAt))
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.9f, Volume = 1f }, _anchor);
            if (PoleAt(dance.BackAt))
                SoundEngine.PlaySound(SoundID.DD2_BetsyWindAttack with { Pitch = 0.4f, Volume = 1f }, _anchor);
            if (PoleAt(dance.EndAt))
            {
                SoundEngine.PlaySound(SoundID.Item122 with { Pitch = 0.1f, Volume = 0.8f }, _anchor);
                SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.3f, Volume = 1f }, _anchor);
                Shake(_anchor, 8f);
            }
        }

        // ---------- РИСУНОК ----------

        // Граница: тонкое двойное кольцо с бусинами-звёздами; там, куда ударились, горит. Перед венком бусины копят свет
        private void DrawPoleEdge(SpriteBatch sb)
        {
            float power = Ramp(PoleClock, -PoleClose, -PoleClose + 24f) * Ramp(PoleLeft, 0f, PoleDance.Beat) * Melt(0f, 30f);
            if (power <= 0f)
                return;
            float edge = PoleEdge, pulse = PolePulse, wreath = Dance.Wreath(PoleClock);
            DrawArc(sb, _anchor, edge, 0f, MathHelper.TwoPi, RayTip * ((0.3f + 0.3f * pulse) * power), 4);
            DrawArc(sb, _anchor, edge, 0f, MathHelper.TwoPi, RayColor * (0.9f * power), 0);
            DrawArc(sb, _anchor, edge + 8f, 0f, MathHelper.TwoPi, IrisColor(Running * 0.004f) * (0.5f * power), 0);
            for (int i = 0; i < 24; i++)
            {
                float angle = i / 24f * MathHelper.TwoPi - PoleTurn * 0.6f;
                DrawStar(sb, Snap(_anchor + angle.ToRotationVector2() * edge), i % 4 == 0 ? 3 : 2, false, 0.5f + 0.5f * MathF.Sin(Running * 0.1f + i),
                    MathF.Max(wreath * 0.7f, i % 4 == 0 ? pulse * 0.4f : 0f), power);
            }
            if (_poleHit > 0.05f)
            {
                DrawArc(sb, _anchor, edge, _poleHitAt - 0.34f * _poleHit, 0.68f * _poleHit, RayColor * _poleHit, 8);
                DrawArc(sb, _anchor, edge, _poleHitAt - 0.3f * _poleHit, 0.6f * _poleHit, Color.White * _poleHit, 2);
            }
        }

        // Созвездие второй части: линии чертятся от вершины к вершине, потом по ним бегут звёзды
        private void DrawPoleFigures(SpriteBatch sb, float s)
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
                    Vector2 a = _anchor + (first + i * share).ToRotationVector2() * PoleDance.Edge;
                    Vector2 b = _anchor + (first + (i + figure.Step) * share).ToRotationVector2() * PoleDance.Edge;
                    DrawLink(sb, a, b, drawn, LineColor * ((run ? 0.34f : 0.62f) * power), 0);
                    DrawStar(sb, Snap(a), 4, false, 0.8f, 0.8f * Pulse(Ramp(s, figure.From, figure.From + 2.6f * PoleDance.Beat)), power);
                }
            }
        }

        // Отрезок в арт-пикселях, без просветов у концов
        private static void DrawStreak(SpriteBatch sb, Vector2 a, Vector2 b, Color color)
        {
            Vector2 d = (b - a) / 2f;
            int steps = (int)MathF.Max(1f, MathF.Max(MathF.Abs(d.X), MathF.Abs(d.Y)));
            var pen = new Pen(sb, color, 0);
            for (int i = 0; i <= steps; i++)
                pen.Put((int)MathF.Floor(a.X / 2f + d.X * i / steps), (int)MathF.Floor(a.Y / 2f + d.Y * i / steps));
            pen.Lift();
        }

        private const int StreakParts = 3;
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

        private void DrawPole(SpriteBatch sb)
        {
            DrawPoleEdge(sb);
            float s = PoleClock;
            PoleDance dance = Dance;
            if (s >= 0f)
            {
                DrawPoleFigures(sb, s);
                var seen = new Rectangle((int)Eye.X - 60, (int)Eye.Y - 60, Main.screenWidth + 120, Main.screenHeight + 120);
                float still = dance.Still(s);
                // Сначала все хвосты, потом все звёзды: середину звезды, которая бьёт, ничто не закрывает
                for (int pass = 0; pass < 2; pass++)
                {
                    int i = 0;
                    foreach (PoleDance.Shot shot in dance.Shots)
                    {
                        i++;
                        if (!dance.Place(shot, s, out Vector2 at, out float power))
                            continue;
                        power *= Melt(0f, 30f);
                        Vector2 here = _anchor + at;
                        if (!seen.Contains((int)here.X, (int)here.Y))
                            continue;
                        if (pass == 0)
                        {
                            Color tone = PoleTone(shot);
                            Vector2 last = here;
                            for (int k = 1; k <= StreakParts; k++)
                            {
                                if (!dance.Place(shot, s - k * StreakTicks, out Vector2 was, out _))
                                    break;
                                DrawStreak(sb, last, _anchor + was, tone * (power * (0.85f - k * 0.22f)));
                                last = _anchor + was;
                            }
                            continue;
                        }
                        float twinkle = 0.5f + 0.5f * MathF.Sin(Running * 0.16f + i * 1.7f);
                        DrawPoleStar(sb, Snap(here), shot.Size > 3 ? 4 : 3, PoleTone(shot), twinkle, still, power);
                    }
                }
            }
            if (Moment < PoleRise)
                return;
            float flash = MathF.Max(1f - Ramp(MathF.Abs(s), 0f, 16f), s > dance.EndAt ? 1f - Ramp(s, dance.EndAt, dance.EndAt + 26f) : 0f) * Melt(0f, 30f);
            if (flash > 0f)
            {
                float ring = s > dance.EndAt ? Ramp(s, dance.EndAt, dance.EndAt + 26f) * PoleDance.Edge : MathF.Max(0f, s) * 9f;
                DrawArc(sb, _anchor, ring, 0f, MathHelper.TwoPi, RayColor * (0.8f * flash), 4);
                DrawArc(sb, _anchor, ring, 0f, MathHelper.TwoPi, Color.White * flash, 0);
            }
            DrawStar(sb, Snap(_anchor), 7, false, 0.5f + 0.5f * MathF.Sin(Running * 0.2f), MathF.Max(flash * 1.6f, 0.4f + 0.6f * PolePulse), Melt(0f, 30f));
        }
    }
}
