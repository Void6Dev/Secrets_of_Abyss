using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Common.UI;
using Terraria.Graphics.Shaders;
using SoA.Content.Projectiles;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    // «ПОСЛЕДНИЙ ПРИЛИВ» — финал боя, на 5% HP. До него король не умирает: удары не опускают
    // здоровье ниже 1 (ApplyWeakSpot, CheckDead), так что финал всегда — волна.
    //
    // Постановка по актам:
    //   1. ЗОВ. На экране — название финала. Король лицом к морю, клешни вверх. Ветер разворачивается
    //      к морю — море делает вдох, — а на горизонте из-за моря встаёт тёмная стена (KingCrabStorm, небо).
    //   2. ОТЛИВ. Клешни в грунт: вода утекает от берега, в стороне от игрока из песка выдувается
    //      воздушный купол — единственное укрытие.
    //   3. ВОЛНЫ (LastTideSet). Каждая следующая выше и быстрее прошлой, купол каждый раз в новом месте:
    //      одна волна проходила слишком легко — добежал и стоишь. Волна проходит НАД куполом:
    //      игрок оказывается внутри волны, в пузыре воздуха (мир за стенкой пузыря колышется — FinaleScreenFx).
    //   4. КОРОЛЬ-ВОЛНА. Перед последней волной король прыгает назад в прибой, и волна встаёт прямо
    //      под ним: он поднимается на гребне, ревёт — молния бьёт за его спиной, — и едет на волне к игроку.
    //      Над куполом он бросается с гребня на игрока клешнями вперёд — и купол его отшвыривает:
    //      кувырком он рушится на песок у купола, волна накрывает его следом. Раньше он перелетал
    //      купол и падал сам по себе — причины падения видно не было.
    //   5. ПОВЕРЖЕН. Волна ушла — король лежит и больше не встаёт: панцирь треснут (ShellCrack),
    //      корона открыта — его остаётся только добить. Смерть доигрывает Cinematics/DeathFx.
    //
    // X текущего купола выбирает сервер и держит в StateData, номер волны — в _lastTideWave
    // (SendExtraAI): клиенты рисуют купол с первого тика. Прыжки и езда на гребне — не физика,
    // а траектория, которую каждая машина считает сама из синхронизированного: купол, направление моря,
    // тайлы и снаряд волны. Пакетов сверх смены стадии не нужно.
    // Пока король зовёт воду и пока волна в пути, он неуязвим и не ранит: это сцена, а не дуэль.
    public partial class King_crab
    {
        private const float LastTideSubCall = 0f;     // лицом к морю, клешни вверх: зовёт воду
        private const float LastTideSubRecede = 1f;   // удар в грунт — море отступает
        private const float LastTideSubRetreat = 1.5f; // перед волной-скакуном: присед и прыжок назад в прибой
        private const float LastTideSubSwell = 2f;    // волна встаёт (под королём, если он на ней едет)
        private const float LastTideSubSurge = 3f;    // волна идёт через арену
        private const float LastTideSubLeap = 3.5f;   // бросился с гребня на купол
        private const float LastTideSubRebound = 3.6f; // купол отшвырнул: кувырком летит на песок
        private const float LastTideSubDowned = 3.75f; // рухнул, волна ещё идёт над ним — пока неуязвим
        private const float LastTideSubSpent = 4f;    // повержен: лежит до конца, корона открыта

        private const int LastTideRecedeTicks = 100;
        private const int LastTideCollapseTicks = 44;    // = клип collapse: падает, потом дышит лёжа
        private const float LastTideOvershoot = 2000f;   // сколько волна проходит за последним из всех: от неё не убежать
        private const int LastTideDamage = 60;
        private const int LastTideDomeGrowTicks = 40;    // купол выдувается из песка, а не возникает
        private const float LastTideDomeMaxStep = 400f;  // купол на уступе выше этого — не годится
        private const int LastTideSurgeLimit = 1500;     // предохранитель: волна пропала — серия не виснет
        private const int LastTideDownedLimit = 600;     // предохранитель: лежит под волной не дольше 10 с

        // Король-волна. Прыжок в прибой: присед (клип jump_crouch) и полёт по дуге
        private const int LastTideLeapAirTicks = 60;
        private const int LastTideRetreatTicks = JumpCrouchTicks + LastTideLeapAirTicks;
        // Где король встаёт на гребень — в сторону моря от купола. Отсюда до купола волна едет
        // ~40 тиков: гребень с королём успевает и встать в кадре, и дойти
        private const float LastTideRideFromDome = 700f;
        // Передний край волны-скакуна встаёт не ближе этого к игроку: если купол пришлось ставить
        // на суше (у самой воды не нашлось грунта), волна не встаёт игроку на голову
        private const float LastTideRideFrontClear = 250f;
        private const float LastTideRideBob = 3f;        // король покачивается на гребне
        // Камера на волне-скакуне: гребень с королём ~800 px над берегом — кадр задран выше обычного
        // (при 1080p и зуме 100% корона в ~80 px от верха, игрок в ~170 px от низа) и отъезжает
        private const float LastTideRideFraming = 0.8f;
        private const float LastTideRideShiftY = 0.36f;
        private const float LastTideRideZoom = 0.78f;
        // Бросок с гребня: когда гребень почти над куполом, король подскакивает и пикирует на купол
        // (на игрока в нём), разгоняясь к удару. Бьётся о купол с морской стороны верхушки
        private const float LastTideLeapEarly = 40f;
        private const int LastTideLeapTicks = 44;
        private const float LastTideLeapArc = 60f;
        private const float LastTideDiveContactAngle = 0.5f; // радиан от макушки купола к морю — куда приходится удар
        // Отскок: купол отшвыривает его назад, к морю, полным кувырком; падает в Rebound px
        // от края купола. Там вода или обрыв — ближе, потом через купол на сушу
        private const int LastTideReboundTicks = 52;
        private const float LastTideReboundArc = 220f;
        private static readonly float[] LastTideReboundLand = { 300f, 180f, -300f };
        // Волна-скакун проходит и это место на суше: падать король может и через купол
        private const float LastTideLeapLandPastDome = 900f;

        // Серия волн. Время до волны: подъём + путь от старта до купола со скоростью волны.
        // Rise — тиков встаёт; Reach — насколько дальше в море, чем игрок, встаёт волна;
        // DomeDist — купол от игрока; Landward — купол вглубь суши (true) или к морю, навстречу волне;
        // Scale — размер пикселя арта (каждая волна выше прошлой); Ride — на ней едет король,
        // и встаёт она под ним (Reach не нужен).
        // ~5.5 с на 900 px, ~3.6 с на 780 px, ~3 с на 480 px навстречу: без ботинок не успеть
        private readonly record struct TideWave(int Rise, float Reach, float DomeDist, bool Landward, int Scale, bool Ride);
        private static readonly TideWave[] LastTideSet =
        {
            new(110, 1100f, 900f, true, 4, false),
            new(75, 760f, 780f, true, 5, false),
            new(85, 0f, 480f, false, 5, true),
        };
        private const float LastTideRecedeReach = 1300f; // докуда видно, как утекает вода

        // Насколько высоко над морем встаёт стена на горизонте (небо шторма) — растёт с каждым актом
        private static readonly float[] LastTideSwellByWave = { 0.55f, 0.78f, 1f };
        private const float LastTideSwellCall = 0.2f;
        private const float LastTideSwellRecede = 0.38f;
        private const float LastTideWindInhale = -1.7f;  // море втягивает воздух: дождь летит в море
        private const float LastTideWindSurge = 2.2f;    // волна гонит перед собой шквал

        private static readonly Color LastTideFoam = new(200, 240, 255);

        private bool _lastTideDone;      // финал начат (шлётся: клиент, который бьёт, должен знать, можно ли добить)
        private int _lastTideWave;       // номер волны серии (шлётся)
        private int _lastTideWaveProj = -1; // только сервер: снаряд текущей волны
        private float _lastTideRideX;    // где король встаёт на гребень (шлётся: считает сервер, от игрока)
        // Движение по траектории: каждая машина записывает начало у себя на первом тике стадии
        private float _lastTideMotionSub = -1f;
        private Vector2 _lastTideMotionFrom;
        private Vector2 _lastTideMotionTo;
        private float _lastTideBaseY;         // уровень берега: от него встаёт волна-скакун
        private bool _lastTideFollow;         // на подъёме этой волны король прыгает вслед за игроком
        private float _lastTideSeenSub = -1f; // клиент: на какой стадии уже отыграли вход
        private int _lastTideSubAge;          // клиент: тиков на текущей стадии
        private int _lastTideDomeAge;         // клиент: тиков с появления купола
        private int _lastTideCollapseAge;     // клиент: тиков с того, как король лёг
        private int _lastTidePopAge = 999;    // клиент: тиков с того, как купол лопнул
        private int _lastTideRepelAge = 999;  // клиент: тиков с того, как купол отшвырнул короля (купол пружинит)
        private Vector2 _lastTidePopPos;      // клиент: где лопнул (купол к тому времени уже переехал)
        private float _lastTideShownDomeX = float.NaN; // клиент: какой купол сейчас стоит

        private bool InLastTide => State == CrabState.LastTide;
        private bool LastTideGuarded => InLastTide && SubState < LastTideSubSpent;
        private bool LastTideCollapsed => InLastTide && SubState >= LastTideSubDowned; // лежит: рухнул или повержен
        private bool LastTideSpentNow => InLastTide && SubState >= LastTideSubSpent;
        private float LastTideDomeX => StateData;
        private TideWave LastTideCurrent => LastTideSet[Math.Clamp(_lastTideWave, 0, LastTideSet.Length - 1)];

        // Едет на гребне — от того, как волна встала под ним, до срыва
        private bool LastTideRiding => InLastTide && LastTideCurrent.Ride
                                       && (SubState == LastTideSubSwell || SubState == LastTideSubSurge);

        // Бросок на купол и отскок от него
        private bool LastTideDiving => InLastTide && (SubState == LastTideSubLeap || SubState == LastTideSubRebound);

        // Король идёт за игроком. Купола первых волн встают на 900 и 780 px вглубь суши, игрок бежит
        // к ним, а король стоял на месте — к третьей волне он оказывался в ~2000 px, за краем кадра
        // (камера дальше 100% не отъезжает), и «пропадал». Теперь на подъёме каждой обычной волны он
        // прыгает вслед и встаёт за игроком со стороны моря: стена идёт сквозь него, потом к игроку
        private const float LastTideFollowBehind = 420f; // где встаёт: столько px к морю от игрока
        private const float LastTideFollowMinMove = 360f; // ближе — не прыгает, и так в кадре
        private const int LastTideFollowAirTicks = 40;   // присед JumpCrouchTicks + полёт ≤ подъёма волны (75)

        private float LastTideSwellElapsed => LastTideCurrent.Rise - Timer;

        // Прыжок вслед: от приседа до посадки
        private bool LastTideFollowing => InLastTide && SubState == LastTideSubSwell && !LastTideCurrent.Ride
            && _lastTideFollow && LastTideSwellElapsed < JumpCrouchTicks + LastTideFollowAirTicks;

        // Тело ведёт траектория, а не физика: прыжок в прибой, гребень, бросок и отскок, прыжок вслед
        private bool LastTideScripted => InLastTide
            && (SubState == LastTideSubRetreat || LastTideDiving || LastTideRiding || LastTideFollowing);

        // Лапы в воздухе (риг): присед перед прыжком ещё на грунте
        private bool LastTideLegsAirborne => LastTideScripted
            && (SubState != LastTideSubRetreat || LastTideRetreatTicks - Timer >= JumpCrouchTicks)
            && (!LastTideFollowing || LastTideSwellElapsed >= JumpCrouchTicks);

        // Волны идут от моря к берегу
        private int LastTideWaveDir => -KingCrabStorm.SeaDirection(NPC.Center.X);

        // Грунт под куполом — тем же зондом, что у волны (KingCrabTidalWall.GroundBelow от её основания)
        private float LastTideDomeGround(float x) => KingCrabTidalWall.GroundBelow(x, NPC.Bottom.Y - KingCrabTidalWall.DomeProbeUp);

        // Порог финала пройден, а сам финал ещё не начался
        private bool LastTidePending => NPC.life <= NPC.lifeMax * LastTideThreshold && !_lastTideDone;

        private bool LastTideReady => LastTidePending
                                      && State == CrabState.Scuttle && !PassingThroughTiles && !_swimming;

        // Предохранитель от вечного боя на 1 HP: до финала король не умирает, и если что-то
        // так и не даёт финалу начаться (вода без берега, застрял), бой не должен застрять.
        // Через LastTideGiveUpTicks финал пропускается — король умирает обычной сценой смерти
        private const int LastTideGiveUpTicks = 900;
        private int _lastTideWait; // только сервер

        private void UpdateLastTideWait()
        {
            if (!LastTidePending)
            {
                _lastTideWait = 0;
                return;
            }
            // Ярость — по вине игрока, и кончается, как только он вернётся: её не считаем
            if (InOceanRage || ++_lastTideWait < LastTideGiveUpTicks)
                return;
            _lastTideDone = true;
            NPC.netUpdate = true;
        }

        private void BeginLastTide(Player target)
        {
            _lastTideDone = true;
            NPC.noTileCollide = false;
            NPC.velocity.X = 0f;
            EnterState(CrabState.LastTide, TideTelegraphTicks, LastTideSubCall);
            _lastTideWave = 0;
            StateData = PickDomeX(target, LastTideSet[0], LastTideRecedeTicks); // купол виден уже на отливе
        }

        // Отладка (/soacrabtide): здоровье до порога финала; wave >= 0 — сразу к этой волне серии,
        // без зова и отлива. Только одиночная игра (команда проверяет сама)
        internal string DebugLastTide(int wave)
        {
            NPC.life = System.Math.Max(1, (int)(NPC.lifeMax * LastTideThreshold));
            if (wave < 0)
                return _lastTideDone ? "Last Tide already played." : "HP set to 5%: the Last Tide starts between attacks.";
            if (State == CrabState.Dying || State == CrabState.Intro || PassingThroughTiles)
                return "The King is busy (intro, underground or dying). Try again in a moment.";

            Player target = Main.player[NPC.target];
            BeginLastTide(target);
            _lastTideWave = Math.Clamp(wave, 0, LastTideSet.Length - 1);
            StateData = PickDomeX(target, LastTideCurrent);
            BeginTideWave(target);
            return $"Last Tide: wave {_lastTideWave + 1}.";
        }

        // Купол — в стороне от игрока, чтобы до него надо было бежать. Сторона из серии; если
        // там вода или уступ — пробуем ближе-дальше, потом другую сторону.
        // extraTicks — сколько купол виден до того, как волна тронется (отлив перед первой)
        private float PickDomeX(Player target, TideWave wave, int extraTicks = 0)
        {
            int sea = KingCrabStorm.SeaDirection(NPC.Center.X);
            int preferred = wave.Landward ? -sea : sea;
            float domeDist = wave.Landward ? Math.Min(wave.DomeDist, ReachableDomeDist(target, wave, extraTicks)) : wave.DomeDist;
            for (int side = 0; side < 2; side++)
            {
                int dir = side == 0 ? preferred : -preferred;
                foreach (float shift in new[] { 0f, -80f, 80f, -160f, 160f })
                {
                    float x = target.Center.X + dir * (domeDist + shift);
                    float ground = LastTideDomeGround(x);
                    if (!float.IsNaN(ground) && Math.Abs(ground - NPC.Bottom.Y) < LastTideDomeMaxStep)
                        return x;
                }
            }
            return NPC.Center.X - sea * 260f; // крайний случай: за спиной короля
        }

        // Купол вглубь суши: впритык, но успеваешь. Раньше вторая волна требовала Гермесов
        // (780 px за ~246 тиков при базовых 3 px/тик). Волна идёт от старта (Reach в море) до купола,
        // игрок бежит своей настоящей скоростью; запас — на разгон и реакцию.
        // D·k/s + реакция ≤ Rise + extra + (Reach + D)/V  →  D ≤ (Rise + extra + Reach/V − реакция) / (k/s − 1/V)
        private const float DomeRunAccelMargin = 1.15f;
        private const float DomeRunReactTicks = 25f;
        private const float DomeMinDist = 300f;

        private static float ReachableDomeDist(Player target, TideWave wave, int extraTicks)
        {
            float speed = Math.Max(3f, Math.Max(target.maxRunSpeed, target.accRunSpeed));
            float slope = DomeRunAccelMargin / speed - 1f / KingCrabTidalWall.Speed;
            if (slope <= 0f)
                return wave.DomeDist; // игрок быстрее волны — успеет куда угодно
            float budget = wave.Rise + extraTicks + wave.Reach / KingCrabTidalWall.Speed - DomeRunReactTicks;
            return Math.Max(DomeMinDist, budget / slope);
        }

        private void AILastTide(Player target)
        {
            TrackLastTideMotion();
            if (LastTideScripted)
            {
                NPC.noTileCollide = true;
                LastTideMove();
            }
            else
            {
                // Столкновения с грунтом снова на всех машинах: у клиента noTileCollide по сети не приходит
                NPC.noTileCollide = false;
                ApplyGravity();
                Brake();
            }

            if (SubState >= LastTideSubSpent)
            {
                // Лежит до конца: панцирь треснут, корона открыта. На всех машинах одинаково
                _vulnerableTimer = Math.Max(_vulnerableTimer, 60);
                _crownCareTimer = 0;
                return;
            }

            // Зов и прыжок в прибой — лицом к морю; на гребне и в срыве — к берегу, на игрока
            if (SubState < LastTideSubDowned)
            {
                int sea = KingCrabStorm.SeaDirection(NPC.Center.X);
                int face = LastTideRiding || LastTideDiving ? -sea : sea; // и отлетая, смотрит на купол
                if (LastTideFollowing && _lastTideMotionTo.X != _lastTideMotionFrom.X)
                    face = Math.Sign(_lastTideMotionTo.X - _lastTideMotionFrom.X); // прыгает лицом вперёд
                NPC.direction = NPC.spriteDirection = face;
            }

            // Стадии переключает только сервер: где волна и прошла ли она игрока, знает он.
            // Клиент дождётся пакета, а постановку отыграет по смене SubState (UpdateLastTideFx)
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            switch (SubState)
            {
                case LastTideSubCall when Timer <= 0f:
                    EnterSubState(LastTideSubRecede, LastTideRecedeTicks);
                    break;

                case LastTideSubRecede when Timer <= 0f:
                    BeginTideWave(target);
                    break;

                case LastTideSubRetreat when Timer <= 0f:
                    SpawnRideWave(target);
                    EnterSubState(LastTideSubSwell, LastTideCurrent.Rise);
                    break;

                case LastTideSubSwell when Timer <= 0f:
                    EnterSubState(LastTideSubSurge, LastTideSurgeLimit);
                    break;

                case LastTideSubSurge:
                    LastTideSurgeTick(target);
                    break;

                case LastTideSubLeap when Timer <= 0f:
                    EnterSubState(LastTideSubRebound, LastTideReboundTicks);
                    break;

                case LastTideSubRebound when Timer <= 0f:
                    NPC.velocity = Vector2.Zero;
                    NPC.rotation = 0f;
                    NPC.noTileCollide = false;
                    EnterSubState(LastTideSubDowned, LastTideDownedLimit);
                    break;

                case LastTideSubDowned:
                {
                    // Лежит под волной; прошла и его, и игрока — повержен
                    Projectile wave = CurrentTidalWall();
                    bool gone = wave == null || (KingCrabTidalWall.HasPassed(wave, target.Center.X)
                                                 && KingCrabTidalWall.HasPassed(wave, NPC.Center.X));
                    if (gone || Timer <= 0f)
                        BecomeSpent();
                    break;
                }
            }
        }

        // Очередная волна серии: обычная встаёт в море, на волне-скакуне король сначала прыгает в прибой
        private void BeginTideWave(Player target)
        {
            if (LastTideCurrent.Ride)
            {
                _lastTideRideX = PickRideX(target);
                EnterSubState(LastTideSubRetreat, LastTideRetreatTicks);
                return;
            }
            SpawnTidalWall(target);
            EnterSubState(LastTideSubSwell, LastTideCurrent.Rise);
        }

        private Projectile CurrentTidalWall()
        {
            Projectile wave = _lastTideWaveProj >= 0 ? Main.projectile[_lastTideWaveProj] : null;
            return wave != null && wave.active && wave.type == ModContent.ProjectileType<KingCrabTidalWall>() ? wave : null;
        }

        // Волна на ходу. Спина прошла игрока — встаёт следующая; последняя прошла и короля —
        // он ложится. Король на гребне срывается, когда гребень почти над куполом
        private void LastTideSurgeTick(Player target)
        {
            Projectile wave = CurrentTidalWall();
            if (LastTideCurrent.Ride)
            {
                float rideBack = KingCrabTidalWall.RideBack(LastTideCurrent.Scale);
                bool overDome = wave != null
                    && (wave.Center.X - LastTideDomeX) * LastTideWaveDir >= rideBack - LastTideLeapEarly;
                if (wave == null || overDome || Timer <= 0f)
                    EnterSubState(LastTideSubLeap, LastTideLeapTicks);
                return;
            }

            bool last = _lastTideWave >= LastTideSet.Length - 1;
            bool passed = wave == null || Timer <= 0f
                || (KingCrabTidalWall.HasPassed(wave, target.Center.X) && (!last || KingCrabTidalWall.HasPassed(wave, NPC.Center.X)));
            if (!passed)
                return;

            if (last)
            {
                BecomeSpent();
                return;
            }

            _lastTideWave++;
            StateData = PickDomeX(target, LastTideCurrent);
            BeginTideWave(target);
        }

        // Повержен: ложится и больше не встаёт (ветка в начале AILastTide)
        private void BecomeSpent()
        {
            _vulnerableTimer = 60;
            _crownCareTimer = 0;
            EnterSubState(LastTideSubSpent, 0f);
        }

        // ---------- Траектории: прыжок в прибой, гребень, срыв ----------

        // Начало траектории каждая машина записывает сама, на первом тике стадии
        private void TrackLastTideMotion()
        {
            if (_lastTideMotionSub == SubState)
                return;
            _lastTideMotionSub = SubState;
            _lastTideMotionFrom = NPC.Bottom;
            _lastTideFollow = false;
            if (SubState == LastTideSubSwell && !LastTideCurrent.Ride)
            {
                _lastTideFollow = PickFollowPoint(out Vector2 land);
                _lastTideMotionTo = land;
            }
            else if (SubState == LastTideSubRetreat)
            {
                _lastTideBaseY = NPC.Bottom.Y;
                _lastTideMotionTo = RideLandPoint();
            }
            else if (SubState == LastTideSubLeap)
            {
                _lastTideMotionTo = DiveContactPoint();
            }
            else if (SubState == LastTideSubRebound)
            {
                _lastTideMotionTo = ReboundLandPoint();
            }
        }

        // Где король встанет на гребень: в море за куполом, и волна при этом встаёт дальше игрока.
        // Только сервер — клиенты получат точку в SendExtraAI
        private float PickRideX(Player target)
        {
            int sea = KingCrabStorm.SeaDirection(NPC.Center.X);
            float fromDome = LastTideDomeX + sea * LastTideRideFromDome;
            float fromPlayer = target.Center.X + sea * (KingCrabTidalWall.RideBack(LastTideCurrent.Scale) + LastTideRideFrontClear);
            float x = sea > 0 ? Math.Max(fromDome, fromPlayer) : Math.Min(fromDome, fromPlayer);
            return MathHelper.Clamp(x, Main.leftWorld + 900f, Main.rightWorld - 900f);
        }

        // Куда прыгнуть вслед за игроком: за его спиной со стороны моря, на твёрдый грунт без уступа.
        // Каждая машина считает сама: игрок цели и тайлы у всех почти одинаковы, сервер всё равно
        // пришлёт положение
        private bool PickFollowPoint(out Vector2 land)
        {
            land = NPC.Bottom;
            Player target = Main.player[NPC.target];
            if (!target.active || target.dead)
                return false;
            int sea = KingCrabStorm.SeaDirection(NPC.Center.X);
            foreach (float extra in new[] { 0f, -120f, 120f, 240f })
            {
                float x = target.Center.X + sea * (LastTideFollowBehind + extra);
                float ground = LastTideDomeGround(x);
                if (float.IsNaN(ground) || Math.Abs(ground - NPC.Bottom.Y) >= LastTideDomeMaxStep)
                    continue;
                if (Math.Abs(x - NPC.Center.X) < LastTideFollowMinMove)
                    return false;
                land = new Vector2(x, ground);
                return true;
            }
            return false;
        }

        // Куда король приземляется в прибое: волна встанет ровно под ним
        private Vector2 RideLandPoint() => new(_lastTideRideX, _lastTideBaseY);

        // Куда приходится удар о купол: на его оболочку, чуть к морю от макушки — оттуда король и летит.
        // Купола нет (грунт пропал) — в песок под тем же местом
        private Vector2 DiveContactPoint()
        {
            float baseY = _lastTideBaseY != 0f ? _lastTideBaseY : NPC.Bottom.Y;
            float ground = LastTideDomeGround(LastTideDomeX);
            if (float.IsNaN(ground))
                ground = baseY;
            int sea = KingCrabStorm.SeaDirection(NPC.Center.X);
            float r = KingCrabTidalWall.DomeRadius;
            return new Vector2(LastTideDomeX + sea * r * MathF.Sin(LastTideDiveContactAngle),
                ground - r * MathF.Cos(LastTideDiveContactAngle));
        }

        // Куда купол его отшвырнул: назад к морю, на твёрдый песок. Каждая машина считает сама по тайлам
        private Vector2 ReboundLandPoint()
        {
            int sea = KingCrabStorm.SeaDirection(NPC.Center.X);
            float domeGround = LastTideDomeGround(LastTideDomeX);
            float r = KingCrabTidalWall.DomeRadius;
            foreach (float dist in LastTideReboundLand)
            {
                float x = LastTideDomeX + sea * (dist + Math.Sign(dist) * r);
                float ground = LastTideDomeGround(x);
                if (!float.IsNaN(ground) && (float.IsNaN(domeGround) || Math.Abs(ground - domeGround) < LastTideDomeMaxStep))
                    return new Vector2(x, ground);
            }
            float baseY = float.IsNaN(domeGround) ? NPC.Bottom.Y : domeGround;
            return new Vector2(LastTideDomeX + sea * (LastTideReboundLand[0] + r), baseY);
        }

        private static Vector2 LeapPath(Vector2 from, Vector2 to, float t, float arc)
            => Vector2.Lerp(from, to, t) - new Vector2(0f, arc * 4f * t * (1f - t));

        // Скорость, с которой к концу тика низ туши придёт в точку траектории
        private void LastTideMove()
        {
            Vector2 goal;
            if (SubState == LastTideSubRetreat)
            {
                float air = LastTideRetreatTicks - Timer + 1f - JumpCrouchTicks;
                float t = MathHelper.Clamp(air / LastTideLeapAirTicks, 0f, 1f);
                float arc = 220f + 0.18f * Math.Abs(_lastTideMotionTo.X - _lastTideMotionFrom.X);
                goal = LeapPath(_lastTideMotionFrom, _lastTideMotionTo, t, arc);
            }
            else if (LastTideFollowing)
            {
                // Присед на месте, затем прыжок дугой за игроком
                float air = LastTideSwellElapsed + 1f - JumpCrouchTicks;
                float t = MathHelper.Clamp(air / LastTideFollowAirTicks, 0f, 1f);
                float arc = 150f + 0.12f * Math.Abs(_lastTideMotionTo.X - _lastTideMotionFrom.X);
                goal = air <= 0f ? _lastTideMotionFrom : LeapPath(_lastTideMotionFrom, _lastTideMotionTo, t, arc);
            }
            else if (SubState == LastTideSubLeap)
            {
                // Пике с разгоном: подскок с гребня, дальше всё быстрее к куполу
                float t = MathHelper.Clamp((LastTideLeapTicks - Timer + 1f) / LastTideLeapTicks, 0f, 1f);
                goal = LeapPath(_lastTideMotionFrom, _lastTideMotionTo, t * t, LastTideLeapArc);
            }
            else if (SubState == LastTideSubRebound)
            {
                // Отброшен: быстро взмывает, к песку замедляется; полный кувырок назад —
                // ногами, которые ударил купол, вперёд по ходу полёта
                float t = MathHelper.Clamp((LastTideReboundTicks - Timer + 1f) / LastTideReboundTicks, 0f, 1f);
                float ease = 1f - (1f - t) * (1f - t);
                goal = LeapPath(_lastTideMotionFrom, _lastTideMotionTo, ease, LastTideReboundArc);
                int away = Math.Sign(_lastTideMotionTo.X - _lastTideMotionFrom.X);
                NPC.rotation = -away * MathHelper.TwoPi * ease;
            }
            else
            {
                // На гребне: волна сдвинется после AI короля — целимся туда, где гребень будет.
                // Только своя волна: прошлая ещё катится по суше, а своя у клиента может прийти позже
                Projectile wave = FindTidalWall(exact: true);
                if (wave == null)
                {
                    NPC.velocity = Vector2.Zero;
                    return;
                }
                goal = KingCrabTidalWall.RidePoint(wave, ahead: true)
                       + new Vector2(0f, LastTideRideBob * (float)Math.Sin(Main.GameUpdateCount * 0.13f));
            }
            NPC.velocity = goal - NPC.Bottom;
        }

        // Обе клешни в песок: удар, после которого море уходит
        private void LastTideSlam()
        {
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(CrabSounds.KingRoar with { Pitch = -0.2f }, NPC.Center);
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.2f, Volume = 0.9f }, NPC.Bottom);
            HitStop(6);
            ScreenPunch(7f, 24, Vector2.UnitY);
            TriggerImpactRing(NPC.Bottom, 420f, 34f, 0.4f);
            SpawnDustCloud(NPC.Bottom, 320f, 12, 1.4f);
            SpawnWaterSpray(NPC.Bottom, 36, 14f, -Vector2.UnitY, 0.6f);
            ImpactLight(NPC.Center, TideLightColor, 2.6f, 22);
            KingCrabStorm.Strike(10);
        }

        // Волна встаёт дальше в море, чем игрок, купол и король, и проходит за последним
        // из всех. Только сервер: снаряд разойдётся по сети сам
        private void SpawnTidalWall(Player target)
        {
            TideWave spec = LastTideCurrent;
            int sea = KingCrabStorm.SeaDirection(NPC.Center.X);
            float seaMost = target.Center.X;
            float landMost = target.Center.X;
            foreach (float x in new[] { NPC.Center.X, LastTideDomeX })
            {
                seaMost = sea > 0 ? Math.Max(seaMost, x) : Math.Min(seaMost, x);
                landMost = sea > 0 ? Math.Min(landMost, x) : Math.Max(landMost, x);
            }
            // Старт считаем от игрока: купол к морю обязан оказаться ближе к волне, чем игрок
            float startX = target.Center.X + sea * spec.Reach;
            if ((startX - seaMost) * sea < 200f)
                startX = seaMost + sea * 200f;
            LaunchTidalWall(startX, landMost, NPC.Bottom.Y, spec);
        }

        // Волна-скакун: встаёт под королём, который только что приземлился в прибое
        private void SpawnRideWave(Player target)
        {
            TideWave spec = LastTideCurrent;
            int sea = KingCrabStorm.SeaDirection(NPC.Center.X);
            Vector2 crest = RideLandPoint();
            float startX = crest.X - sea * KingCrabTidalWall.RideBack(spec.Scale);
            float landMost = target.Center.X;
            foreach (float x in new[] { LastTideDomeX, LastTideDomeX - sea * LastTideLeapLandPastDome })
                landMost = sea > 0 ? Math.Min(landMost, x) : Math.Max(landMost, x);
            LaunchTidalWall(startX, landMost, crest.Y, spec);
        }

        private void LaunchTidalWall(float startX, float landMost, float baseY, TideWave spec)
        {
            int sea = KingCrabStorm.SeaDirection(NPC.Center.X);
            startX = MathHelper.Clamp(startX, Main.leftWorld + 800f, Main.rightWorld - 800f);
            float endX = landMost - sea * LastTideOvershoot;
            int travel = (int)(Math.Abs(endX - startX) / KingCrabTidalWall.Speed);

            // Центр снаряда — подножие волны на основании. ai[1] — направление, подъём и размер
            int proj = Projectile.NewProjectile(NPC.GetSource_FromAI(), new Vector2(startX, baseY), Vector2.Zero,
                ModContent.ProjectileType<KingCrabTidalWall>(), ProjDamage(LastTideDamage), 9f, Main.myPlayer,
                LastTideDomeX, KingCrabTidalWall.Motion(-sea, spec.Rise, spec.Scale), travel);
            _lastTideWaveProj = proj < Main.maxProjectiles ? proj : -1;
        }

        // Клип по стадии. Внутри длинных стадий клип сменяется по времени: короткий удар
        // не должен потом стоять замороженным кадром (см. KingCrab_PolishAudit, 1.1)
        private string LastTideClip()
        {
            switch (SubState)
            {
                case LastTideSubCall:
                    return "tide_call";
                case LastTideSubRecede:
                    return LastTideRecedeTicks - Timer < TideReleaseTicks ? "tide_release" : "proud";
                case LastTideSubRetreat:
                    return LastTideRetreatTicks - Timer < JumpCrouchTicks ? "jump_crouch" : AirborneClip();
                case LastTideSubSwell:
                {
                    if (LastTideCurrent.Ride)
                    {
                        // Поднимается на гребне, клешни над головой; рёв — когда волна встала во весь рост
                        return Timer > RoarWindupTicks ? "tide_ride" : "roar";
                    }
                    float elapsed = LastTideSwellElapsed;
                    if (_lastTideFollow)
                    {
                        // Прыжок вслед: присед, полёт, посадка — рычать некогда
                        return elapsed < JumpCrouchTicks ? "jump_crouch"
                            : elapsed < JumpCrouchTicks + LastTideFollowAirTicks ? AirborneClip() : "jump_land";
                    }
                    // Рычит на встающую стену: это его вода
                    return elapsed < RoarWindupTicks ? "roar"
                        : elapsed < RoarWindupTicks + RecoverTicks ? "roar_release" : "proud";
                }
                case LastTideSubSurge:
                    if (LastTideCurrent.Ride)
                        return LastTideSurgeLimit - Timer < RecoverTicks ? "roar_release" : "tide_ride";
                    return "proud"; // стена идёт сквозь него — король стоит в полный рост
                case LastTideSubLeap:
                    return "grip_lunge"; // клешнями вперёд, на игрока
                case LastTideSubRebound:
                    return LastTideReboundTicks - Timer < 20f ? "hurt_heavy" : AirborneClip();
                default:
                    return _lastTideCollapseAge < LastTideCollapseTicks ? "collapse" : "collapsed";
            }
        }

        // Волна текущего купола: прошлая волна серии ещё может катиться вглубь суши.
        // exact — только волна этого купола; иначе, пока её нет, сойдёт любая (камере)
        private Projectile FindTidalWall(bool exact = false)
        {
            int type = ModContent.ProjectileType<KingCrabTidalWall>();
            Projectile any = null;
            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (p.type != type)
                    continue;
                if (Math.Abs(p.ai[0] - LastTideDomeX) < 1f)
                    return p;
                any = p;
            }
            return exact ? null : any;
        }

        // ---------- Клиент: постановка ----------

        // Из TickVisuals: камера, шторм, отступающее море, проход стены сквозь короля
        private void UpdateLastTideFx()
        {
            _lastTidePopAge++;
            _lastTideRepelAge++;
            if (!InLastTide)
            {
                _lastTideSeenSub = -1f;
                _lastTideDomeAge = 0;
                _lastTideCollapseAge = 0;
                _lastTideShownDomeX = float.NaN;
                return;
            }
            if (LastTideCollapsed)
                _lastTideCollapseAge++;

            bool entered = _lastTideSeenSub != SubState;
            _lastTideSeenSub = SubState;
            _lastTideSubAge = entered ? 0 : _lastTideSubAge + 1;
            int sea = KingCrabStorm.SeaDirection(NPC.Center.X);
            Projectile wall = FindTidalWall();
            Player me = Main.LocalPlayer;
            Vector2? dome = LastTideDomeCenter();

            if (SubState >= LastTideSubRecede && SubState < LastTideSubSpent)
            {
                // Новая волна серии — прошлый купол лопается, новый выдувается в другом месте
                if (!float.IsNaN(_lastTideShownDomeX) && Math.Abs(_lastTideShownDomeX - LastTideDomeX) > 1f)
                {
                    float oldGround = LastTideDomeGround(_lastTideShownDomeX);
                    if (_lastTideDomeAge > 0 && !float.IsNaN(oldGround))
                        OnDomePop(new Vector2(_lastTideShownDomeX, oldGround));
                    _lastTideDomeAge = 0;
                }
                _lastTideShownDomeX = LastTideDomeX;
                if (_lastTideDomeAge == 0 && dome is Vector2 born)
                    OnDomeRise(born);
                _lastTideDomeAge++;
            }

            UpdateLastTideAtmosphere();
            UpdateInsideWave(FindTidalWall(exact: true), dome);

            switch (SubState)
            {
                case LastTideSubCall:
                    if (entered)
                        OnLastTideCall();
                    // Наезд на короля: он зовёт море
                    CameraFocusFx.Frame(NPC.Center, 0.5f);
                    CameraFocusFx.HoldZoom(1.08f);
                    break;

                case LastTideSubRecede:
                    if (entered)
                        LastTideSlam();
                    // Камера показывает купол: игроку сейчас главное — куда бежать
                    CameraFocusFx.Frame(dome is Vector2 d1 ? Vector2.Lerp(me.Center, d1, 0.6f) : NPC.Center + new Vector2(sea * 700f, -60f), 0.5f);
                    CameraFocusFx.HoldZoom(0.9f);
                    SpawnRecedingWater(sea);
                    if (EveryTicks(25))
                        SoundEngine.PlaySound(CrabSounds.KingWaveRush with { Pitch = -0.3f, Volume = 0.6f }, NPC.Center + new Vector2(sea * 500f, 0f));
                    break;

                case LastTideSubRetreat:
                    if (entered)
                        KingCrabStorm.Strike(20);
                    if (_lastTideSubAge == JumpCrouchTicks)
                        OnRetreatLaunch();
                    // Камера провожает прыжок в море, но купол из кадра не теряет
                    CameraFocusFx.Frame(Vector2.Lerp(me.Center, NPC.Center, 0.5f), 0.5f, 0.3f);
                    CameraFocusFx.HoldZoom(0.86f);
                    break;

                case LastTideSubSwell when LastTideCurrent.Ride:
                    if (entered)
                        OnRideWaveBirth();
                    // Волна поднимает короля: камера задирается к гребню, игрок остаётся в кадре
                    CameraFocusFx.Frame(Vector2.Lerp(me.Center, NPC.Center, LastTideRideFraming), 0.55f, LastTideRideShiftY);
                    CameraFocusFx.HoldZoom(LastTideRideZoom);
                    if (EveryTicks(BurrowRumbleInterval))
                        ScreenRumble(1.6f + 2f * (1f - Timer / LastTideCurrent.Rise));
                    SpawnRideFoam(0.6f);
                    break;

                case LastTideSubSwell:
                    if (entered)
                    {
                        KingCrabStorm.Strike(25);
                        SoundEngine.PlaySound(CrabSounds.KingWaveRush with { Pitch = -0.3f }, NPC.Center);
                    }
                    if (_lastTideFollow && _lastTideSubAge == JumpCrouchTicks)
                        OnRetreatLaunch();
                    if (_lastTideFollow && _lastTideSubAge == JumpCrouchTicks + LastTideFollowAirTicks)
                    {
                        SandImpact(NPC.Bottom, Tier.Medium, hot: false);
                        SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.1f, Volume = 0.8f }, NPC.Bottom);
                    }
                    // Волна встаёт за краем кадра — камера тянется к ней, игрок остаётся в кадре
                    if (wall != null && _lastTideWave == 0)
                        CameraFocusFx.Frame(Vector2.Lerp(me.Center, wall.Center - new Vector2(0f, KingCrabTidalWall.CrestHeightOf(wall) * 0.4f), 0.6f), 0.5f);
                    CameraFocusFx.HoldZoom(0.86f);
                    // Следующие волны встают, пока игрок бежит к куполу: камера тянется к куполу, а не к волне
                    if (_lastTideWave > 0 && dome is Vector2 next)
                        CameraFocusFx.Frame(Vector2.Lerp(me.Center, next, 0.5f), 0.5f);
                    if (EveryTicks(BurrowRumbleInterval))
                        ScreenRumble(1.2f + 1.6f * (1f - Timer / LastTideCurrent.Rise));
                    break;

                case LastTideSubSurge when LastTideCurrent.Ride:
                    if (entered)
                        OnCrestRoar();
                    // Король едет на волну, игрок — в куполе под ней: оба в кадре
                    CameraFocusFx.Frame(Vector2.Lerp(me.Center, NPC.Center, LastTideRideFraming), 0.55f, LastTideRideShiftY);
                    CameraFocusFx.HoldZoom(LastTideRideZoom);
                    if (EveryTicks(BurrowRumbleInterval))
                        ScreenRumble(3f);
                    SpawnRideFoam(1f);
                    break;

                case LastTideSubSurge:
                    if (wall != null)
                    {
                        CameraFocusFx.Frame(Vector2.Lerp(me.Center, wall.Center - new Vector2(0f, KingCrabTidalWall.CrestHeightOf(wall) * 0.4f), 0.45f), 0.45f);
                        // Стена проходит сквозь короля: он стоит, вода разбивается о панцирь
                        if (Math.Abs(wall.Center.X - NPC.Center.X) < KingCrabTidalWall.Speed * 0.6f)
                        {
                            SpawnWaterSpray(NPC.Top, 40, 15f, -Vector2.UnitY, 1f);
                            ScreenPunch(5f, 20, new Vector2(-sea, 0f));
                            HitStop(4);
                        }
                    }
                    CameraFocusFx.HoldZoom(0.9f);
                    if (EveryTicks(BurrowRumbleInterval))
                        ScreenRumble(2.2f);
                    break;

                case LastTideSubLeap:
                case LastTideSubRebound:
                    if (entered && SubState == LastTideSubLeap)
                        OnCrestLeap();
                    else if (entered)
                        OnDomeRepel(dome);
                    CameraFocusFx.Frame(Vector2.Lerp(me.Center, NPC.Center, 0.6f), 0.55f, 0.32f);
                    CameraFocusFx.HoldZoom(0.88f);
                    // Шлейф воды за летящей тушей
                    if (EveryTicks(2))
                        SpawnWaterSpray(NPC.Center, 3, 4f, -NPC.velocity, 0.5f);
                    break;

                case LastTideSubDowned:
                    if (entered)
                        OnLastTideCrash();
                    // Рухнул: камера на нём, пока волна не накрыла
                    CameraFocusFx.Frame(Vector2.Lerp(me.Center, NPC.Center, 0.6f), 0.45f);
                    break;

                default:
                    if (entered && _lastTideDomeAge > 0 && dome is Vector2 popped)
                    {
                        OnDomePop(popped);
                        _lastTideDomeAge = 0;
                    }
                    // Повержен: крупный план, дальше камера отпускает — добивать в своём темпе
                    if (_lastTideSubAge < 150)
                    {
                        CameraFocusFx.Frame(NPC.Center, 0.35f);
                        CameraFocusFx.HoldZoom(1.05f);
                    }
                    break;
            }
        }

        // Небо и ветер по актам: стена на горизонте растёт, ветер сначала тянет к морю, потом гонит на берег
        private void UpdateLastTideAtmosphere()
        {
            float swell = SubState switch
            {
                LastTideSubCall => LastTideSwellCall,
                LastTideSubRecede => LastTideSwellRecede,
                < LastTideSubDowned => LastTideSwellByWave[Math.Clamp(_lastTideWave, 0, LastTideSwellByWave.Length - 1)],
                _ => 0f, // король повержен — море успокаивается
            };
            KingCrabStorm.RequestSwell(swell);

            if (SubState <= LastTideSubRecede)
                KingCrabStorm.RequestWind(LastTideWindInhale);
            else if (SubState < LastTideSubDowned)
                KingCrabStorm.RequestWind(LastTideWindSurge);
        }

        // Игрок в куполе, а над куполом — толща волны: мир за стенкой пузыря колышется, гул воды
        private void UpdateInsideWave(Projectile wall, Vector2? dome)
        {
            if (wall == null || dome is not Vector2 ground || SubState < LastTideSubSwell || SubState >= LastTideSubSpent)
                return;
            Player me = Main.LocalPlayer;
            float r = KingCrabTidalWall.DomeRadius;
            if (Vector2.Distance(me.Center, ground) > r || !KingCrabTidalWall.DomeSubmerged(wall))
                return;

            FinaleScreenFx.Submerge(ground, r);
            if (EveryTicks(20))
                SoundEngine.PlaySound(CrabSounds.KingWaveRush with { Pitch = -0.4f, Volume = 0.9f }, me.Center);
            // Пузыри частиц лопаются вне настоящей воды — здесь вода нарисованная, поэтому пыль
            if (EveryTicks(3))
            {
                Vector2 at = ground + Main.rand.NextVector2Unit(MathHelper.Pi, MathHelper.Pi) * (r + Main.rand.NextFloat(4f, 40f));
                Dust b = Dust.NewDustPerfect(at, DustID.BreatheBubble, new Vector2(Main.rand.NextFloatDirection() * 0.5f, -Main.rand.NextFloat(1f, 2.5f)));
                b.noGravity = true;
                b.scale = Main.rand.NextFloat(1f, 1.5f);
            }
        }

        // Начало финала: название на экране, молния, гул моря
        private void OnLastTideCall()
        {
            if (LocalPlayerInFight())
            {
                BossTitleCard.Show(Language.GetText("Mods.SoA.Misc.KingCrabLastTideTitle"),
                    Language.GetText("Mods.SoA.Misc.KingCrabLastTideSubtitle"), 220);
            }
            KingCrabStorm.Strike(30);
            SoundEngine.PlaySound(CrabSounds.KingWaveRush with { Volume = 0.7f }, NPC.Center);
            ScreenRumble(1.5f);
        }

        // Толчок в прибой: песок из-под лап, рёв
        private void OnRetreatLaunch()
        {
            SoundEngine.PlaySound(CrabSounds.KingRoar with { Volume = 0.9f }, NPC.Center);
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.2f, Volume = 0.7f }, NPC.Bottom);
            ScreenPunch(6f, 20, Vector2.UnitY);
            SpawnDustCloud(NPC.Bottom, 260f, 10, 1.3f);
            SpawnImpactDebris(NPC.Bottom, 16, 1.1f);
        }

        // Король упал в прибой, и море встаёт прямо под ним
        private void OnRideWaveBirth()
        {
            Vector2 at = NPC.Bottom;
            SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.7f, Volume = 1f }, at);
            SoundEngine.PlaySound(CrabSounds.KingWaveRush, at);
            SpawnWaterSpray(at, 60, 16f, -Vector2.UnitY, 0.9f);
            ScreenPunch(6f, 22, Vector2.UnitY);
            ImpactLight(NPC.Center, TideLightColor, 2.4f, 26);
            KingCrabStorm.Strike(12);
        }

        // Волна встала во весь рост: король ревёт с гребня, за его спиной бьёт молния
        private void OnCrestRoar()
        {
            SoundEngine.PlaySound(CrabSounds.KingRoar with { Pitch = -0.15f }, NPC.Center);
            SoundEngine.PlaySound(CrabSounds.KingWaveRush, NPC.Center);
            int sea = KingCrabStorm.SeaDirection(NPC.Center.X);
            KingCrabStorm.StrikeAt(NPC.Top + new Vector2(sea * 70f, 10f));
            ScreenPunch(9f, 32);
            CameraFocusFx.ZoomPunch(0.04f);
            ImpactLight(NPC.Center, RoyalLightColor, 3f, 30);
        }

        // Сорвался с гребня: всплеск, рёв
        private void OnCrestLeap()
        {
            SoundEngine.PlaySound(CrabSounds.KingBark with { Volume = 0.8f }, NPC.Center);
            SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.5f, Volume = 1f }, NPC.Bottom);
            SpawnWaterSpray(NPC.Bottom, 40, 14f, new Vector2(LastTideWaveDir, -1f), 0.8f);
        }

        // Купол отшвырнул короля: звон оболочки, вспышка и кольцо от точки удара, купол пружинит
        private void OnDomeRepel(Vector2? dome)
        {
            Vector2 at = NPC.Bottom;
            _lastTideRepelAge = 0;
            HitStop(8);
            ScreenPunch(10f, 30, Vector2.UnitY);
            SpawnFlash(at, 420f, new Color(200, 240, 255), 4);
            TriggerImpactRing(at, 520f, 30f, 0.5f);
            ImpactLight(at, TideLightColor, 3f, 26);
            SoundEngine.PlaySound(CrabSounds.KingHit with { Pitch = -0.3f }, at);
            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.5f, Volume = 0.9f }, at);
            SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.3f, Volume = 0.9f }, at);
            SoundEngine.PlaySound(CrabSounds.KingRoar with { Pitch = 0.25f, Volume = 0.7f }, NPC.Center); // от боли, а не грозно

            // Брызги летят от оболочки наружу; по оболочке пробегают искры
            Vector2 normal = dome is Vector2 g ? (at - g).SafeNormalize(-Vector2.UnitY) : -Vector2.UnitY;
            SpawnWaterSpray(at, 36, 13f, normal, 0.7f);
            if (dome is Vector2 ground)
            {
                for (int i = 0; i < 24; i++)
                {
                    Vector2 dir = Main.rand.NextVector2Unit(MathHelper.Pi, MathHelper.Pi);
                    Dust d = Dust.NewDustPerfect(ground + dir * KingCrabTidalWall.DomeRadius, DustID.BreatheBubble, dir * Main.rand.NextFloat(1f, 3f));
                    d.noGravity = true;
                    d.scale = Main.rand.NextFloat(1f, 1.5f);
                }
            }
        }

        // Купол пружинит после удара: приплюснут сверху, раздаётся вширь, затухает в несколько качков
        private float DomeRepelSquash()
            => _lastTideRepelAge > 45 ? 0f : 0.16f * MathF.Exp(-_lastTideRepelAge / 9f) * MathF.Cos(_lastTideRepelAge * 0.7f);

        // Рухнул на песок перед волной: самый тяжёлый удар боя
        private void OnLastTideCrash()
        {
            Vector2 at = NPC.Bottom;
            HitStop(HitStopCap);
            ScreenPunch(14f, 40, Vector2.UnitY);
            CameraFocusFx.ZoomPunch(0.07f);
            SpawnFlash(at, 700f, Color.White, 5);
            ImpactLight(at, TideLightColor, 3.2f, 34);
            TriggerImpactRing(at, 640f, 40f, 0.5f);
            ScheduleFx(6, () => TriggerImpactRing(at, 900f, 46f, 0.3f));
            SpawnCracks(at, 8, 220f);
            SpawnGroundColumn(at, 40, 14f);
            SpawnImpactDebris(at, 40, 1.6f);
            SpawnDustCloud(at, 520f, 16, 1.8f);
            SpawnWaterSpray(at, 60, 18f, -Vector2.UnitY, 1.1f);
            ScreenWave(at, 1.2f, 55f, 2);
            // Молнии здесь нет: единственная молния после волны — та, что его добивает
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.3f }, at);
            SoundEngine.PlaySound(SoundID.Item62 with { Pitch = -0.6f, Volume = 0.9f }, at);
            SoundEngine.PlaySound(SoundID.Item27 with { Pitch = -0.7f, Volume = 0.8f }, at);
            SoundEngine.PlaySound(SoundID.NPCDeath1 with { Pitch = -0.8f, Volume = 0.6f }, at);
        }

        // Пена бурлит у ног короля на гребне
        private void SpawnRideFoam(float strength)
        {
            if (!Main.rand.NextBool(Math.Max(1, (int)(3f - strength * 2f))))
                return;
            Vector2 at = NPC.Bottom + new Vector2(Main.rand.NextFloatDirection() * 110f, -6f);
            SoAParticles.SpawnStreak(at, new Vector2(-LastTideWaveDir * Main.rand.NextFloat(2f, 6f), -Main.rand.NextFloat(2f, 6f)),
                new Color(220, 245, 255) * 0.7f, 2.5f, gravity: 0.3f, life: 28);
            if (Main.rand.NextBool(2))
            {
                Dust d = Dust.NewDustPerfect(at, DustID.Water, new Vector2(Main.rand.NextFloatDirection() * 2f, -Main.rand.NextFloat(1f, 4f)));
                d.scale = Main.rand.NextFloat(1.2f, 1.8f);
            }
        }

        // Вода утекает от берега к морю: пенные струи по грунту и мелкие брызги
        private void SpawnRecedingWater(int sea)
        {
            float progress = 1f - Timer / LastTideRecedeTicks;
            for (int k = 0; k < 3; k++)
            {
                float x = NPC.Center.X + sea * Main.rand.NextFloat(80f, LastTideRecedeReach * (0.4f + 0.6f * progress));
                float ground = FindGroundY(x, NPC.Bottom.Y - 160f, 420f, true);
                if (float.IsNaN(ground))
                    continue;
                Vector2 at = new Vector2(x, ground - 2f);
                SoAParticles.SpawnStreak(at, new Vector2(sea * Main.rand.NextFloat(5f, 10f), 0f),
                    LastTideFoam * 0.55f, 2f, gravity: 0f, life: 26, lengthPerSpeed: 4f);
                if (Main.rand.NextBool(3))
                {
                    Dust d = Dust.NewDustPerfect(at, DustID.Water, new Vector2(sea * Main.rand.NextFloat(2f, 5f), -Main.rand.NextFloat(0.5f, 1.5f)));
                    d.scale = Main.rand.NextFloat(1f, 1.4f);
                }
            }
        }

        private Vector2? LastTideDomeCenter()
        {
            if (!InLastTide)
                return null;
            float ground = LastTideDomeGround(LastTideDomeX);
            return float.IsNaN(ground) ? null : new Vector2(LastTideDomeX, ground);
        }

        // Купол выдувается из песка: столб пузырей, звон, песок разлетается
        private void OnDomeRise(Vector2 ground)
        {
            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.4f, Volume = 0.8f }, ground);
            SoundEngine.PlaySound(SoundID.Item85 with { Pitch = -0.6f }, ground);
            SpawnSandBurst(ground - new Vector2(KingCrabTidalWall.DomeRadius, 6f), (int)(KingCrabTidalWall.DomeRadius * 2f), 12, 24, 4f, 3f, 8f);
            for (int i = 0; i < 30; i++)
            {
                Dust b = Dust.NewDustPerfect(ground + new Vector2(Main.rand.NextFloatDirection() * 60f, -4f), DustID.BreatheBubble,
                    new Vector2(Main.rand.NextFloatDirection() * 1.5f, -Main.rand.NextFloat(2f, 7f)));
                b.noGravity = true;
                b.scale = Main.rand.NextFloat(1f, 1.6f);
            }
        }

        // Волна прошла — купол лопается
        private void OnDomePop(Vector2 ground)
        {
            _lastTidePopAge = 0;
            _lastTidePopPos = ground;
            SoundEngine.PlaySound(CrabSounds.BubblePop with { Pitch = -0.6f, Volume = 1f }, ground);
            for (int i = 0; i < 40; i++)
            {
                Vector2 dir = Main.rand.NextVector2Unit(MathHelper.Pi, MathHelper.Pi);
                Dust d = Dust.NewDustPerfect(ground + dir * KingCrabTidalWall.DomeRadius, DustID.Water, dir * Main.rand.NextFloat(2f, 6f));
                d.scale = Main.rand.NextFloat(1.1f, 1.6f);
            }
        }

        private float DomeGrow() => MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp(_lastTideDomeAge / (float)LastTideDomeGrowTicks, 0f, 1f));

        // Сам купол — пузырь CrabBubble, только верхняя половина: нижняя в песке.
        // Рисовать внутри BeginAdditive/EndAdditive, отдельным батчем (шейдер)
        private void DrawLastTideDome(SpriteBatch sb)
        {
            // Лопнувший купол — пока разлетается оболочка
            if (_lastTidePopAge <= 24)
                DrawDomeBubble(_lastTidePopPos, KingCrabTidalWall.DomeRadius, true);

            if (SubState < LastTideSubSpent && _lastTideDomeAge > 0 && LastTideDomeCenter() is Vector2 ground)
                DrawDomeBubble(ground, KingCrabTidalWall.DomeRadius * DomeGrow(), false, DomeRepelSquash());
        }

        // squash > 0 — купол приплюснут сверху и раздался вширь (пружинит от удара)
        private void DrawDomeBubble(Vector2 ground, float radius, bool popping, float squash = 0f)
        {
            // В шейдере пузыря оболочка на 0.72 полуразмера квада
            Vector2 size = new Vector2(1f + squash * 0.5f, 1f - squash) * (radius / 0.36f);
            MiscShaderData shader = GameShaders.Misc[popping ? "SoA:BubblePop" : "SoA:CrabBubble"];
            shader.UseOpacity(popping ? 1f : 0.9f);
            shader.Shader.Parameters["uSeed"]?.SetValue(3.7f);
            shader.Shader.Parameters["uProgress"]?.SetValue(_lastTidePopAge / 24f);
            shader.Shader.Parameters["uSizePx"]?.SetValue(size);
            shader.Shader.Parameters["uDome"]?.SetValue(1f);
            shader.Apply();
            Texture2D tex = SoAVfx.Quad;
            // Верхняя половина квада = верхняя половина пузыря, низом на грунт
            Rectangle top = new(0, 0, tex.Width, tex.Height / 2);
            Main.EntitySpriteDraw(tex, ground - size / 2f - Main.screenPosition, top, Color.White, 0f,
                Vector2.Zero, new Vector2(size.X / tex.Width, size.Y / tex.Height), SpriteEffects.None, 0);
        }

        // Маяк над куполом: столб света — его видно с края экрана, пока волна в пути.
        // Рисовать внутри BeginAdditive/EndAdditive
        private void DrawLastTideBeacon(SpriteBatch sb)
        {
            if (SubState >= LastTideSubSpent || LastTideDomeCenter() is not Vector2 ground || _lastTideDomeAge <= 0)
                return;
            float pulse = 0.75f + 0.25f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * 6f);
            Color beam = SoAVfx.SafeColor * (0.35f * pulse * DomeGrow());
            beam.A = 0;
            const float height = 700f;
            SoAVfx.DrawTintedQuad(sb, ground - new Vector2(0f, height / 2f), new Vector2(height, 46f), MathHelper.PiOver2, beam);
            SoAVfx.DrawTintedQuad(sb, ground - new Vector2(0f, height / 2f), new Vector2(height, 14f), MathHelper.PiOver2, beam * 1.4f);
            SoAVfx.DrawTintedGlow(sb, ground, new Vector2(KingCrabTidalWall.DomeRadius * 3f, 60f), beam);
        }

        // Купол — безопасная зона: размечен с момента, как встал, и до прохода волны.
        // Рисовать внутри BeginAlphaImmediate/EndAdditive
        private void DrawLastTideDomeZone(SpriteBatch sb)
        {
            if (!InLastTide || SubState < LastTideSubRecede || SubState >= LastTideSubSpent || _lastTideDomeAge <= 0)
                return;
            if (LastTideDomeCenter() is not Vector2 ground)
                return;
            float progress = MathHelper.Clamp(_lastTideDomeAge / 90f, 0f, 1f);
            float r = KingCrabTidalWall.DomeRadius;
            SoAVfx.DrawDangerZone(sb, ground, new Vector2(r * 1.6f, r * 0.9f), progress, 0.9f * DomeGrow(), safe: true);
        }
    }
}
