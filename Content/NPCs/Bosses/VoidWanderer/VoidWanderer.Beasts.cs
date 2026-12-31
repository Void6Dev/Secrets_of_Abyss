using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;

namespace SoADev.Content.NPCs.Bosses
{
    // Звери неба: три созвездия из телескопа во плоти, один за другим, порядок случайный. Каждый ищет игрока сам, поэтому
    // ни стоять, ни просто бежать нельзя:
    //   кит    — ныряет под круг, пробивает его снизу под игроком, выпрыгивает и рушится обратно: от падения бегут валы;
    //   краб   — поднимается из-за круга во весь рост, три раза бьёт клешнёй сверху, потом сводит обе по кругу — вверх от них;
    //   змей   — кружит рядом, замирает с раскрытой пастью и бросается по прямой. Ранит только бросок, голова и шея:
    //            остальное время он голубой, и сквозь него можно пройти.
    // Ответ везде один: увести удар и сменить место, когда цель выбрана (метка замерла, змей застыл). От выбора до удара —
    // три четверти секунды: игрок с места разгоняется медленно, и за меньшее время не ушёл бы даже тот, кто всё понял. Каждый зверь выходит в долю музыки, и бьют они тоже в неё.
    // Места, куда целятся (_aim), и змей (_serpent) считаются на каждой машине от одной цели, сервер их поправляет.
    // Рисунок и звук — .BeastsVisuals.cs
    public partial class VoidWanderer
    {
        private enum Beast { Whale, Crab, Serpent }

        private const int BeastCall = 45, BeastCount = 3, BeastGone = 10;
        private static readonly int[] BeastTicks = { 152, 287, 242 };   // без BeastLap — целое число пар долей (StopBeat)
        private static int BeastLap(int n) => Late(n) ? 62 : 17;        // на столько следующий выходит раньше

        // Кит, тики: метка замерла, вылетел, пробил круг, цель падения замерла, упал, ушёл
        private const int WhaleLock = 8, WhaleUp = 33, WhaleBreach = 46, WhaleAim = 76, WhaleFall = 116, WhaleDown = 129;
        private const float WhaleDeep = 470f, WhaleHigh = 600f, WhaleHalf = 190f, WhaleFat = 70f;

        // Краб: удары клешнёй, потом обе сходятся
        private const int CrabRise = 34, CrabSlams = 3, CrabFirst = 90, CrabGap = 45, CrabReach = 66, CrabLock = 47, CrabDrop = 6;     // Reach — рука пошла к цели, Lock — цель выбрана
        private const int PinchSet = 196, PinchGo = 234, PinchHit = 248, CrabSink = 258;
        private const float ClawReach = 218f;       // от запястья до кончика
        private const int ClawHalf = 56;            // половина ширины удара сверху

        private const int SerpentLinks = 21, SerpentGone = 222;
        private const int BiteFirst = 36, BiteGap = 68, BiteAim = 14, BiteWarn = 36, BiteRun = 17, BiteRest = 12;     // Aim — направление выбрано, Warn — бросился, Rest — выдохся
        private const int BiteLinks = 4;            // звеньев за головой, которые ранят в броске
        private const float SerpentStep = 42f;

        private readonly float[] _aim = new float[8];       // от середины круга: 0, 1 — кит; 2..5 — клешни; 6 — тело краба
        private Vector2 _serpent;                           // голова змея, от середины круга
        private float _serpentTurn;
        private float _whaleLean;                           // куда клонится кит, -1..1: сторона меняется поворотом, а не скачком
        private readonly List<Vector2> _serpentPath = new();

        private void SendBeasts(BinaryWriter writer)
        {
            foreach (float at in _aim)
                writer.Write(at);
            writer.WriteVector2(_serpent);
            writer.Write(_serpentTurn);
        }

        private void ReceiveBeasts(BinaryReader reader)
        {
            for (int i = 0; i < _aim.Length; i++)
                _aim[i] = reader.ReadSingle();
            _serpent = reader.ReadVector2();
            _serpentTurn = reader.ReadSingle();
        }

        private Beast BeastKind(int i, int n)
        {
            int roll = (int)(HashOf(_seed, n * 7 + 1000) * 6f);
            return (Beast)((i * (roll % 2 + 1) + roll / 2) % 3);
        }

        private int BeastWay(int i, int n) => HashOf(_seed, n * 7 + i + 1010) > 0.5f ? 1 : -1;

        private static int BeastsLength(int n) => BeastCall + BeastTicks[0] + BeastTicks[1] + BeastTicks[2] - BeastLap(n) * 2 + BeastGone;

        private float BeastStart(int i, int n)
        {
            float at = BeastCall;
            for (int k = 0; k < i; k++)
                at += BeastTicks[(int)BeastKind(k, n)] - BeastLap(n);
            return at;
        }

        // Тики зверя: до нуля — ещё спит на небе
        private float BeastClock(int i, int n, float since) => since - BeastStart(i, n);

        private static bool BeastHere(Beast kind, float t) => t >= 0f && t < BeastTicks[(int)kind];

        private static float Chase(float from, float to, float share, float fastest) => from + MathHelper.Clamp((to - from) * share, -fastest, fastest);

        // --- Ход ---

        private void BeastsMove(Player target, int n, float since)
        {
            float goal = target.Center.X + target.velocity.X * 14f - SceneAt.X;
            for (int i = 0; i < BeastCount; i++)
            {
                float t = BeastClock(i, n, since);
                Beast kind = BeastKind(i, n);
                if (!BeastHere(kind, t))
                    continue;
                switch (kind)
                {
                    case Beast.Whale: WhaleMove(goal, i, n, since, t); break;
                    case Beast.Crab: CrabMove(goal, i, n, since, t); break;
                    default: SerpentMove(target, BeastWay(i, n), n, t); break;
                }
            }
        }

        private static float OnDisc(float x, float edge) => MathHelper.Clamp(x, -DiscHalf + edge, DiscHalf - edge);

        private void WhaleMove(float goal, int i, int n, float since, float t)
        {
            goal = OnDisc(goal, 70f);
            if (t < WhaleLock)
                _aim[0] = _aim[1] = t < 2f ? goal : Chase(_aim[0], goal, 0.25f, 18f);
            else if (t is > WhaleBreach and < WhaleAim)
                _aim[1] = Chase(_aim[1], goal, 0.10f, 12f);
            // Метка замерла — уже видно, в какую сторону он упадёт: поворачивается ещё под кругом
            float side = (t <= WhaleBreach ? goal : _aim[1]) - _aim[0];
            _whaleLean = t < WhaleLock ? BeastWay(i, n)
                : MathHelper.Clamp(_whaleLean + MathF.Sign(MathF.Abs(side) > 30f ? side : _whaleLean) * 0.12f, -1f, 1f);
            if (Due(n, since, i * 2, BeastStart(i, n) + WhaleBreach))
                Hit(_aim[0], Late(n) ? 9 : 7, crest: false, 230f, splash: true);
            if (Due(n, since, i * 2 + 1, BeastStart(i, n) + WhaleFall))
                Hit(WhaleAt(t).X, Late(n) ? 9 : 7, crest: true, 250f, splash: true);
        }

        // Середина кита от середины круга: дуга из-под круга и обратно под него
        private Vector2 WhaleAt(float t)
        {
            float u = (t - WhaleUp) / (WhaleDown - WhaleUp);
            return new Vector2(MathHelper.Lerp(_aim[0], _aim[1], Ease(Ramp(t, WhaleBreach, WhaleFall))), WhaleDeep - (WhaleDeep + WhaleHigh) * 4f * u * (1f - u));
        }

        // Куда смотрит носом: вверх, через бок, вниз
        private float WhaleTurn(float t)
        {
            float u = (t - WhaleUp) / (WhaleDown - WhaleUp), rise = -(WhaleDeep + WhaleHigh) * 4f * (1f - 2f * u) / (WhaleDown - WhaleUp);
            return MathF.Atan2(rise, _whaleLean * 11f);
        }

        private static float SlamAt(int k) => CrabFirst + k * CrabGap;

        private void CrabMove(float goal, int i, int n, float since, float t)
        {
            _aim[6] = t < 2f ? goal * 0.4f : Chase(_aim[6], goal * 0.4f, 0.03f, 2.5f);
            for (int k = 0; k < CrabSlams; k++)
            {
                float left = SlamAt(k) - t;
                if (left is > CrabLock and <= CrabReach + 4f)
                    _aim[2 + k] = left > CrabReach + 2f ? OnDisc(goal, 120f) : Chase(_aim[2 + k], OnDisc(goal, 120f), 0.22f, 20f);       // у самого края клешня не достаёт
                if (Due(n, since, i * 5 + k + 8, BeastStart(i, n) + SlamAt(k)))
                    Hit(_aim[2 + k], Late(n) ? 4 : 3, crest: true, 160f, high: CrestLow);
            }
            if (t < PinchGo - 4)
                _aim[5] = t < PinchSet ? OnDisc(goal, 220f) : Chase(_aim[5], OnDisc(goal, 220f), 0.15f, 10f);
            if (Due(n, since, i * 5 + CrabSlams + 8, BeastStart(i, n) + PinchHit))
                Hit(_aim[5], Late(n) ? 9 : 7, crest: false, 220f);
        }

        private Vector2 CrabBody(float t)
            => new(_aim[6], -78f + 360f * (1f - Ease(Ramp(t, 0f, CrabRise))) + 420f * Ease(Ramp(t, CrabSink, BeastTicks[1])) + 5f * MathF.Sin(t * 0.09f));

        // Запястье клешни, куда она смотрит и насколько раскрыта. side: -1 или 1
        private (Vector2 At, float Turn, float Open) ClawPose(int side, int first, float t)
        {
            Vector2 body = CrabBody(t), rest = body + new Vector2(side * 350f, -150f + 10f * MathF.Sin(t * 0.11f + side));
            float turn = -MathHelper.PiOver2 + side * 0.30f, open = 0.35f + 0.2f * MathF.Sin(t * 0.13f + side * 2f);
            Vector2 at = rest;
            for (int k = 0; k < CrabSlams; k++)
            {
                if ((k % 2 == 0 ? first : -first) != side)
                    continue;
                float left = SlamAt(k) - t;       // тиков до удара
                if (left > CrabReach || left < -34f)
                    continue;
                float reach = Ease(Ramp(left, CrabReach, CrabLock + 5f)) * (1f - Ease(Ramp(-left, 14f, 34f)));
                float drop = Ramp(left, CrabDrop, 0f), cock = Ramp(left, CrabLock, CrabDrop) * (left > 0f ? 1f - drop : 0f);
                var over = new Vector2(_aim[2 + k], MathHelper.Lerp(-470f - 50f * cock, -ClawReach + 14f, left < 0f ? 1f : drop * drop));
                at = Vector2.Lerp(at, over, reach);        // от прошлого удара, а не из покоя: та же клешня могла ещё не вернуться
                turn = MathHelper.Lerp(turn, MathHelper.PiOver2 * (side > 0 ? 1f : -3f), reach);
                open = MathHelper.Lerp(open, left > 0f ? 0.75f : 0f, reach);
            }
            if (t > PinchSet)
            {
                float set = Ease(Ramp(t, PinchSet, PinchSet + 16f)) * (1f - Ease(Ramp(t, PinchHit + 6f, CrabSink + 10f))), go = Ramp(t, PinchGo, PinchHit);
                var edge = new Vector2(side * (DiscHalf + 150f), -66f);
                var meet = new Vector2(_aim[5] + side * (ClawReach - 6f), -66f);
                edge.X += side * 34f * Pulse(Ramp(t, PinchSet + 12, PinchGo + 3));
                at = Vector2.Lerp(at, Vector2.Lerp(edge, meet, go * go), set);
                turn = MathHelper.Lerp(turn, side > 0 ? -MathHelper.Pi : 0f, set);
                open = MathHelper.Lerp(open, t < PinchHit ? 0.8f : 0f, set);
            }
            return (at, turn, open);
        }

        private static float BiteClock(float t) => t < BiteFirst || t >= BiteFirst + BiteGap * 3 ? -1f : (t - BiteFirst) % BiteGap;

        private void SerpentMove(Player target, int way, int n, float t)
        {
            if (t < 1f || _serpentPath.Count == 0)
            {
                _serpent = new Vector2(-way * 1080f, -520f);
                _serpentTurn = way > 0 ? 0.35f : MathHelper.Pi - 0.35f;
                _serpentPath.Clear();
            }
            Vector2 goal = target.Center + target.velocity * 6f - SceneAt;
            // издалека догоняет, рядом ходит кругами медленнее, чем бежит игрок
            float bite = BiteClock(t), speed = MathHelper.Clamp((Vector2.Distance(goal, _serpent) - 300f) * 0.05f, Late(n) ? 8.5f : 7.5f, 24f), agile = 0.06f;
            if (bite is >= 0f and < BiteAim)
                (speed, agile) = (5f, 0.17f);            // целится: почти встал, пасть раскрыта
            else if (bite is >= BiteAim and < BiteWarn)
                (speed, agile) = (0f, 0f);               // выбрал и застыл: туда и бросится
            else if (bite is >= BiteWarn and < BiteWarn + BiteRun)
                (speed, agile) = (Late(n) ? 27f : 24f, 0f);
            else if (bite is >= BiteWarn + BiteRun and < BiteWarn + BiteRun + BiteRest)
                (speed, agile) = (6f, 0.03f);
            if (t > SerpentGone)
                (goal, speed, agile) = (_serpent + new Vector2(MathF.Cos(_serpentTurn) * 200f, -500f), 24f, 0.08f);
            float turn = MathHelper.WrapAngle((goal - _serpent).ToRotation() - _serpentTurn);
            _serpentTurn = MathHelper.WrapAngle(_serpentTurn + MathHelper.Clamp(turn, -agile, agile));
            _serpent += _serpentTurn.ToRotationVector2() * speed;
            _serpentPath.Add(_serpent);
            if (_serpentPath.Count > 160)
                _serpentPath.RemoveAt(0);
        }

        // Звено на расстоянии far позади головы, от середины круга
        private Vector2 SerpentPoint(float far, out float turn)
        {
            turn = _serpentTurn;
            Vector2 last = _serpent;
            for (int i = _serpentPath.Count - 1; i >= 0; i--)
            {
                Vector2 next = _serpentPath[i], step = last - next;
                float long_ = step.Length();
                if (long_ > 0.01f)
                    turn = step.ToRotation();
                if (long_ >= far && long_ > 0f)
                    return last - step * (far / long_);
                far -= long_;
                last = next;
            }
            return last - turn.ToRotationVector2() * far;
        }

        private static float LinkFat(int link) => link < 3 ? 1f : link < 12 ? 1.06f : MathHelper.Lerp(1.02f, 0.62f, (link - 12f) / (SerpentLinks - 12f));

        // --- Урон по игроку этой машины ---

        private void BeastsBurn(Rectangle body, int n, float since)
        {
            for (int i = 0; i < BeastCount; i++)
            {
                float t = BeastClock(i, n, since);
                Beast kind = BeastKind(i, n);
                if (BeastHere(kind, t) && BeastTouches(kind, i, n, t, body, out float from))
                    Strike(FigureDamage, SceneAt.X + from);
            }
        }

        private bool BeastTouches(Beast kind, int i, int n, float t, Rectangle body, out float from)
        {
            from = 0f;
            float point = 0f;
            switch (kind)
            {
                case Beast.Whale:
                    if (t is < WhaleUp + 6 or > WhaleDown - 4)
                        return false;
                    Vector2 whale = SceneAt + WhaleAt(t), along = WhaleTurn(t).ToRotationVector2() * WhaleHalf;
                    from = whale.X - SceneAt.X;
                    return Collision.CheckAABBvLineCollision(body.TopLeft(), body.Size(), whale - along, whale + along, WhaleFat * 2f, ref point);
                case Beast.Crab:
                    int first = BeastWay(i, n);
                    for (int k = 0; k < CrabSlams; k++)
                    {
                        float left = SlamAt(k) - t;
                        if (left is > CrabDrop or < -9f)
                            continue;
                        Vector2 wrist = SceneAt + ClawPose(k % 2 == 0 ? first : -first, first, t).At;
                        from = _aim[2 + k];
                        if (body.Intersects(new Rectangle((int)wrist.X - ClawHalf, (int)wrist.Y - 20, ClawHalf * 2, (int)ClawReach + 20)))
                            return true;
                    }
                    if (t is < PinchGo or > PinchHit + 5)
                        return false;
                    from = _aim[5];
                    for (int side = -1; side <= 1; side += 2)
                    {
                        Vector2 wrist = SceneAt + ClawPose(side, first, t).At;
                        if (body.Intersects(new Rectangle((int)(side > 0 ? wrist.X - ClawReach : wrist.X), (int)wrist.Y - 58, (int)ClawReach, 122)))
                            return true;
                    }
                    return false;
                default:
                    if (BiteClock(t) is < BiteWarn or > BiteWarn + BiteRun)
                        return false;
                    from = _serpent.X;
                    for (int link = 0; link <= BiteLinks; link++)
                    {
                        Vector2 at = SceneAt + SerpentPoint(link * SerpentStep, out _);
                        if (body.Intersects(Utils.CenteredRectangle(at, new Vector2(link == 0 ? 62f : 46f * LinkFat(link)))))
                            return true;
                    }
                    return false;
            }
        }
    }
}
