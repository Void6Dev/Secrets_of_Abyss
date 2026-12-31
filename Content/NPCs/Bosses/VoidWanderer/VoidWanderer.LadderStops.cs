using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Content.Projectiles.VoidWandererFight;

namespace SoADev.Content.NPCs.Bosses
{
    // Атаки вознесения. Идут парами, внутри пары порядок случайный; по дороге они берут то, мимо чего летят:
    //   Chime   — бьёт посохом: доли круга разгораются и встают столбами света, соседние — свободны;
    //   Ballast — вышвыривает добро из мешка, под конец якорь на цепи (.Ballast.cs);
    //   Slam    — спрыгивает с лестницы прямо на игрока: по кругу в обе стороны бегут валы, вверх летят осколки.
    //             Тут он ближе всего: после удара переводит дух;
    //   Beasts  — будит созвездия, те самые, что видны в телескоп: кит, краб, змей (.Beasts.cs);
    //   Crumble — всаживает посох в лестницу: ступени срываются одна за другой, по ходу винта. Не все: над проходами они
    //             держатся, и свет от них стоит на круге задолго до того, как упадёт первая;
    //   Rays    — врата светят вниз веером лучей, веер медленно поворачивается.
    // Всё считается от Timer и _seed, одинаково на всех машинах; урон каждый клиент проверяет по своему игроку.
    // Валы и осколки от ударов по кругу — .Blows.cs.
    public partial class VoidWanderer
    {
        private enum LadderStop : byte { None, Chime, Ballast, Rays, Slam, Crumble, Beasts }

        private const float ChimeHigh = 700f;
        private const int ChimeFirst = 50, ChimeBurn = 15, ChimeRest = 13;
        internal const int Keys = 8;

        private const int RaysWarn = 60, RaysTail = 30;
        private const int RayCount = 8;
        private const float RaySpread = 0.31f, RayHalf = 11f;

        // Прыжок, тики от его начала: присел, взлетел, цель выбрана, завис, ударил
        private const int SlamFirst = 13, SlamGap = 135, SlamBack = 34, SlamKick = 6;     // Back — возвращается на лестницу, Kick — присел перед этим
        private const int SlamUp = 12, SlamLock = 27, SlamHang = 67, SlamHit = 77;
        private const float SlamHigh = 470f;

        private const int CrumbleRaise = 30, CrumbleWave = 135, CrumbleSteps = 15, CrumbleEach = 4;
        private const int CrumbleShake = 36, CrumbleFall = 30, CrumbleTail = 66, CrumbleGrow = 34;

        // Проходы в осыпи: сколько их, половина ширины (px) и за сколько тиков до первой упавшей ступени загораются
        private const int SafeCount = 2, SafeAhead = 95;
        private const float SafeHalf = 64f;

        private readonly float[] _slamAt = new float[3];        // куда прыгает, от середины круга

        private static bool Late(int n) => n >= LadderKinds;

        private static int ChimeGap(int n) => Late(n) ? 56 : 68;
        private static int ChimeStrikes(int n) => Late(n) ? 4 : 3;
        private static int RaysBurn(int n) => Late(n) ? 190 : 150;
        private static int SlamCount(int n) => Late(n) ? 3 : 2;
        private static int CrumbleWaves(int n) => Late(n) ? 3 : 2;

        // Удары ложатся в музыку: остановка начинается в долю, доля — StepTicks (22,5), отсюда числа выше. Перезвон горит
        // на 4-й доле и дальше через три, балласт падает через две, соскок бьёт на 4-й и дальше через шесть.
        // Остановка длится целое число пар ступеней: после неё он снова шагает в долю музыки (WandererMusic)
        private const int StopBeat = 45;       // две ступени, StepTicks * 2

        private static int StopTicks(LadderStop kind, int n) => (StopLength(kind, n) + StopBeat - 1) / StopBeat * StopBeat;

        private static int StopLength(LadderStop kind, int n) => kind switch
        {
            LadderStop.Chime => ChimeFirst + ChimeGap(n) * ChimeStrikes(n) + 10,
            LadderStop.Ballast => BallastLength(n),
            LadderStop.Slam => SlamFirst + SlamGap * SlamCount(n) + SlamBack,
            LadderStop.Crumble => CrumbleRaise + CrumbleWave * CrumbleWaves(n) + CrumbleTail,
            LadderStop.Beasts => BeastsLength(n),
            _ => RaysWarn + RaysBurn(n) + RaysTail,
        };

        private static readonly LadderStop[] StopOrder = { LadderStop.Chime, LadderStop.Ballast, LadderStop.Slam, LadderStop.Beasts, LadderStop.Crumble, LadderStop.Rays };

        // Первый круг по лестнице: столько дорога длится самое меньшее.
        // Не статическое поле: BeastTicks лежит в другом файле класса и к его инициализации может быть ещё null
        private static int LapTicks => CountLap();

        private static int CountLap()
        {
            int ticks = 0;
            for (int i = 0; i < LadderKinds; i++)
                ticks += LadderWalk + StopTicks((LadderStop)(i + 1), 0);
            return ticks;
        }

        private LadderStop StopKind(int n)
        {
            if (_rehearse != LadderStop.None)
                return _rehearse;
            int place = n % LadderKinds;
            if (HashOf(_seed, 410 + n / 2) > 0.5f)
                place ^= 1;
            return StopOrder[place];
        }

        // --- Тело ---

        private int StopAct(LadderStop kind, float since, int n)
        {
            switch (kind)
            {
                case LadderStop.Chime:
                    float t = since - ChimeFirst;
                    if (t < 0f)
                        return PlantFirst + 1;
                    return t < ChimeGap(n) * ChimeStrikes(n) && t % ChimeGap(n) < 20f ? PlantFirst : PlantFirst + 1;
                case LadderStop.Ballast:
                    return BallastAct(since, n);
                case LadderStop.Slam:
                    float jump = SlamClock(since, n, out int which);
                    if (which >= SlamCount(n))
                        return jump < SlamKick ? BraceFirst + 1 : jump < SlamKick + 4 ? LeapFirst : jump < SlamBack - 8 ? LeapFirst + 1 : 0;
                    if (which < 0 || jump < SlamUp)
                        return BraceFirst + 1;          // до первого прыжка счёт свой: без этого он на один тик вспыхивал уже в полёте
                    if (jump < SlamHang)
                        return jump < SlamUp + 4 ? LeapFirst : jump < SlamHang - 16 ? LeapFirst + 1 : DiveFirst;
                    if (jump < SlamHit)
                        return DiveFirst + 1;
                    return jump < SlamHit + 18 ? BraceFirst + 1 : jump < SlamHit + 40 ? PlantFirst : 0;       // приземлился — переводит дух
                case LadderStop.Crumble:
                    float wave = CrumbleClock(since, n, out int strike);
                    if (strike < 0 || wave > CrumbleWave - 26 && strike < CrumbleWaves(n) - 1)
                        return StabFirst;
                    return wave < 26f ? StabFirst + 1 : wave < 42f ? StabFirst + 2 : 0;
                case LadderStop.Beasts:
                    if (since < 10f)
                        return PlantFirst;
                    for (int i = 0; i < BeastCount; i++)
                    {
                        if (BeastClock(i, n, since) is >= 0f and < 18f)
                            return ThrowFirst + 2;
                    }
                    return PlantFirst + 2;
                default:
                    return since < StopTicks(kind, n) - 20 ? PlantFirst + 2 : 0;
            }
        }

        // --- Урон по игроку этой машины ---

        private void LadderBurns(LadderStop kind, int n, float since)
        {
            if (kind == LadderStop.None || !MeAlive || !OnLadder(Main.LocalPlayer))
                return;
            Player me = Main.LocalPlayer;
            Rectangle body = me.Hitbox;
            body.Inflate(-3, -4);
            switch (kind)
            {
                case LadderStop.Chime:
                    float side = me.width / 2f - 3f, high = SceneAt.Y - me.Center.Y;
                    if (high is > -60f and < ChimeHigh && (KeyHeat(KeyOf(me.Center.X - side), n, since) > 1.3f || KeyHeat(KeyOf(me.Center.X + side), n, since) > 1.3f))
                        Strike(ArcDamage, SceneAt.X);
                    break;
                case LadderStop.Rays when since >= RaysWarn && since < RaysWarn + RaysBurn(n):
                    for (int i = 0; i < RayCount; i++)
                    {
                        Vector2 way = RayAngle(i, n, since).ToRotationVector2(), from = me.Center - GateAt;
                        if (Vector2.Dot(way, from) > 0f && MathF.Abs(way.X * from.Y - way.Y * from.X) < RayHalf + 9f)
                            Strike(ArcDamage, GateAt.X);
                    }
                    break;
                case LadderStop.Ballast:
                    AnchorBurns(body, n, since);
                    break;
                case LadderStop.Crumble:
                    if (InPassage(me.Center.X, n, since))
                        break;
                    int step = (int)MathF.Round(StairStep);
                    for (int k = step; k <= step + 2 + CrumbleSteps * CrumbleWaves(n); k++)
                    {
                        if (StepFalls(k, step, n, since, out float t) && t > 0.2f && t <= 1.1f && body.Intersects(StepBox(k, k - step, t)))
                            Strike(ArcDamage, FallPoint(k, k - step, t, out _).X);
                    }
                    break;
                case LadderStop.Beasts:
                    BeastsBurn(body, n, since);
                    break;
            }
        }

        // --- Перезвон: доли круга ---

        private int KeyOf(float x) => (int)MathHelper.Clamp((x - SceneAt.X + DiscHalf) / (DiscHalf * 2f) * Keys, 0f, Keys - 1);

        // Горят пары долей через пару; удар — узор сдвигается, до свободной всегда не больше одной доли
        private bool KeyLit(int key, int strike, int n)
            => (key + strike * (HashOf(_seed, n * 3 + 500) > 0.5f ? 1 : 3) + (int)(HashOf(_seed, n * 3 + 501) * 4f)) / 2 % 2 == 0;

        // 0 — спит, 0..1 — разгорается, 1..2 — горит. seen — для глаз: столб опадает плавно, а ранить перестаёт сразу
        private float KeyHeat(int key, int n, float since, bool seen = false)
        {
            float t = since - ChimeFirst;
            int gap = ChimeGap(n), warn = gap - ChimeBurn - ChimeRest, strike = (int)MathF.Floor(t / gap);
            if (t < 0f || strike >= ChimeStrikes(n) || !KeyLit(key, strike, n))
                return 0f;
            t -= strike * gap;
            if (t < warn)
                return 0.1f + 0.88f * t / warn;
            t -= warn;
            if (t < ChimeBurn)
                return 1f + MathF.Min(1f, 0.55f + t * 0.16f);
            t -= ChimeBurn;
            return t < 10f ? 1f + (seen ? 1f - (t + 1f) / 11f : 0.29f * (1f - t / 10f)) : 0f;      // догорает: уже не ранит
        }

        // --- Лучи врат ---

        private float RayAngle(int i, int n, float since)
        {
            float way = HashOf(_seed, n + 700) > 0.5f ? 1f : -1f;
            float turn = (Ease(Ramp(since, RaysWarn - 10, RaysWarn + RaysBurn(n))) - 0.5f) * (Late(n) ? 0.46f : 0.30f) * way;
            return MathHelper.PiOver2 + (i - (RayCount - 1) / 2f + HashOf(_seed, n + 720) - 0.5f) * RaySpread + turn;
        }

        // --- Соскок ---

        // Тики прыжка; jump — какой (-1 — ещё на лестнице, SlamCount — возвращается)
        private static float SlamClock(float since, int n, out int jump)
        {
            jump = (int)MathF.Floor((since - SlamFirst) / SlamGap);
            if (jump < 0)
                return since;
            jump = Math.Min(jump, SlamCount(n));
            return since - SlamFirst - jump * SlamGap;
        }

        // Летит сверху: касание ранит
        private bool SlamDiving => State == EState.Ladder && _slip == 0 && Climbed(out LadderStop kind, out float since, out int n) >= 0f && kind == LadderStop.Slam
            && SlamClock(since, n, out int jump) is >= SlamHang and <= SlamHit + 1 && jump >= 0 && jump < SlamCount(n);

        // Стоит на ногах: в воздухе он не оборачивается, иначе под ним пробежали — и он на лету вывернулся наизнанку
        private static bool SlamStands(float since, int n)
        {
            float t = SlamClock(since, n, out int jump);
            return jump < 0 || (jump < SlamCount(n) ? t is < 2f or >= SlamHit + 18 : t < 2f || t >= SlamBack);
        }

        // Разворачивается только пригнувшись, на земле, и сразу: иначе он довернулся бы вместе со сменой позы, в самый миг прыжка
        private bool Slamming => State == EState.Ladder && Climbed(out LadderStop kind, out _, out _) >= 0f && kind == LadderStop.Slam;

        private void SlamMove(Player target, int n, float since, Vector2 stair)
        {
            float t = SlamClock(since, n, out int jump);
            var ride = new Vector2(0f, -_lift);         // сцена едет, и он вместе с ней
            if (jump < 0)
            {
                FlyTo(stair, 1f, 26f);
                return;
            }
            if (jump >= SlamCount(n))
            {
                if (t < SlamKick)
                    NPC.velocity = Vector2.Zero;
                else
                    FlyTo(stair, 0.18f + 0.8f * Ramp(t, SlamKick + 8, SlamBack), MathHelper.Lerp(9f, 40f, Ramp(t, SlamKick, SlamKick + 8)));
                NPC.velocity += ride;
                return;
            }
            if (t <= SlamLock)
            {
                _slamAt[jump] = MathHelper.Clamp(target.Center.X + target.velocity.X * 8f - SceneAt.X, -DiscHalf + 90f, DiscHalf - 90f);
                if (t == SlamLock && Server)
                    NPC.netUpdate = true;
            }
            Vector2 ground = SceneAt + new Vector2(_slamAt[jump], -FeetBelow);
            if (t < SlamUp)
                NPC.velocity = ride;
            else if (t < SlamHang)
            {
                // взлетает с разгоном, наверху зависает и перед ударом чуть приподнимается: замах
                float cock = 34f * Ease(Ramp(t, SlamHang - 16, SlamHang));
                FlyTo(new Vector2(ground.X, SceneAt.Y - SlamHigh - cock), 0.17f, MathHelper.Lerp(9f, 36f, Ramp(t, SlamUp, SlamUp + 8)));
                NPC.velocity += ride;
            }
            else if (t < SlamHit)
            {
                // всё быстрее, и ровно на SlamHit — на круге
                float from = (t - SlamHang) / (SlamHit - SlamHang), to = (t + 1f - SlamHang) / (SlamHit - SlamHang);
                NPC.velocity = (ground - NPC.Center) * ((to * to - from * from) / (1f - from * from));
            }
            else
                FlyTo(ground, 1f, 60f);
            if (Due(n, since, 24 + jump, SlamFirst + jump * SlamGap + SlamHit))
                Hit(_slamAt[jump], Late(n) ? 7 : 5, crest: true, 220f);
        }

        // --- Осыпь ---

        // Тики от последнего удара посохом; strike — какой он (-1 — ещё замахивается)
        private static float CrumbleClock(float since, int n, out int strike)
        {
            float t = since - CrumbleRaise;
            strike = t < 0f ? -1 : Math.Min((int)(t / CrumbleWave), CrumbleWaves(n) - 1);
            return strike < 0 ? since : t - strike * CrumbleWave;
        }

        // Проход i волны wave, от середины круга: один слева, другой справа, у каждой волны свои
        private float SafeX(int i, int wave, int n)
            => (i == 0 ? -1f : 1f) * MathHelper.Lerp(110f, 430f, (HashOf(_seed, n * 41 + i + 800) + wave * 0.43f) % 1f);

        // Насколько проходы этой волны светятся: загораются заранее, гаснут, когда упала её последняя ступень
        private static float SafeGlow(int wave, float since)
        {
            float first = CrumbleRaise + wave * CrumbleWave + CrumbleShake + CrumbleFall, last = first + (CrumbleSteps - 1) * CrumbleEach + 6f;
            return Ramp(since, first - SafeAhead, first - SafeAhead + 14f) * (1f - Ramp(since, last, last + 14f));
        }

        // Стоит в проходе: пока он светится, осыпь не тронет
        private bool InPassage(float x, int n, float since)
        {
            for (int wave = 0; wave < CrumbleWaves(n); wave++)
            {
                for (int i = 0; i < SafeCount && SafeGlow(wave, since) > 0f; i++)
                {
                    if (MathF.Abs(x - SceneAt.X - SafeX(i, wave, n)) < SafeHalf)
                        return true;
                }
            }
            return false;
        }

        // Ступень над проходом: держится и светит вниз; wave — чья она
        private bool StepHolds(int k, int step, int n, out int wave)
        {
            int i = k - step - 2;
            wave = i / CrumbleSteps;
            if (i < 0 || wave >= CrumbleWaves(n))
                return false;
            float x = FallSpot(k).X - SceneAt.X;
            for (int s = 0; s < SafeCount; s++)
            {
                if (MathF.Abs(x - SafeX(s, wave, n)) < SafeHalf + 66f)      // со всей своей шириной
                    return true;
            }
            return false;
        }

        // Когда ступень k сорвётся, тики от её первой дрожи. false — эта держится, под ней проход
        private bool StepShakes(int k, int step, int n, float since, out float t)
        {
            int i = k - step - 2, wave = i / CrumbleSteps, place = i % CrumbleSteps;
            t = 0f;
            if (i < 0 || wave >= CrumbleWaves(n) || StepHolds(k, step, n, out _))
                return false;
            if (wave % 2 == 1)
                place = CrumbleSteps - 1 - place;       // второй удар — сверху вниз по винту
            t = since - CrumbleRaise - wave * CrumbleWave - place * CrumbleEach;
            return t >= 0f;
        }

        // Падает: t — доля пути, 0..1; больше — уже разбилась
        private bool StepFalls(int k, int step, int n, float since, out float t)
        {
            bool loose = StepShakes(k, step, n, since, out float ticks);
            t = (ticks - CrumbleShake) / CrumbleFall;
            return loose && t >= 0f;
        }

        // Куда упадёт: винт шире, чем сама лестница, — достаёт до края круга
        private Vector2 FallSpot(int k)
        {
            float turn = StairTurn(k);
            // ровно по ширине круга: сам виток у краёв сгущается
            return SceneAt + new Vector2(MathF.Asin(MathF.Cos(turn)) / MathHelper.PiOver2 * (DiscHalf - 74f), MathF.Sin(turn) * DiscDeep * 0.45f);
        }

        private Vector2 FallPoint(int k, float ahead, float t, out float scale)
        {
            Vector2 from = StairPoint(k, ahead, out float small, out _), to = FallSpot(k);
            t = MathHelper.Clamp(t, 0f, 1f);
            scale = MathHelper.Lerp(small, 1f, t);
            return new Vector2(MathHelper.Lerp(from.X, to.X, Ease(t)), MathHelper.Lerp(from.Y, to.Y, t * t));
        }

        private Rectangle StepBox(int k, float ahead, float t)
        {
            Vector2 at = FallPoint(k, ahead, t, out float scale);
            return t <= 1f
                ? Utils.CenteredRectangle(at + new Vector2(0f, 4f), new Vector2(100f * scale, 30f))
                : Utils.CenteredRectangle(at - new Vector2(0f, 16f), new Vector2(110f, 44f));       // разбилась: обломки у самого круга
        }
    }
}
