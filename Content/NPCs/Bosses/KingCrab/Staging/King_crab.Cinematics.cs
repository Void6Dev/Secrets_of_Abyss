using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Common.Systems;
using SoA.Common.UI;
using SoA.Content.Items.Weapons;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    // Постановка появления и смерти.
    //
    // ПОЯВЛЕНИЕ — «корона из песка». Король идёт к игроку под грунтом (бугор, нарастающий гул),
    // останавливается перед ним, и наступает тишина: из песка медленно встаёт ОДНА корона.
    // Грунт вокруг неё лопается в два приёма, затем главный разрыв, тяжёлое приземление и град
    // комьев. Король съедает жемчужину (если она есть), демонстрирует клешни — и рёв с именем.
    // На повторных призывах — короткая версия: без демонстрации и лакомства, имя коротко.
    // Что случается ДО короля (алтарь, дрожь, перенос) — CrabSummonSystem и CrabSummonFx.
    //
    // СМЕРТЬ — «корона уходит к достойному». Четыре такта, раскладка по тикам ниже («СМЕРТЬ: РАСКЛАДКА»):
    // молния сбивает корону — корона катится к ногам игрока, король ищет её на макушке и тянется
    // к ней — давится и выплёвывает Ключ Врат (King_crab.KeySpit.cs) — падает и рассыпается в песок,
    // тучи расходятся, луч ложится на ключ. В конце на месте ключа появляется настоящий предмет.
    //
    // Боевые решения (стадии, позиция, хитбокс) — в AI и синхронны по сети. Всё остальное —
    // косметика клиента по синхронизированным State/SubState/Timer.
    public partial class King_crab
    {
        // ---------- ПОЯВЛЕНИЕ: СТАДИИ ----------
        private const float IntroSubTravel = 0f;  // идёт под песком к игроку
        private const float IntroSubCrown = 1f;   // тишина: из грунта поднимается корона
        private const float IntroSubErupt = 2f;   // выход наружу и полёт
        private const float IntroSubStand = 2.5f; // приземлился, выпрямляется и смотрит на игрока
        private const float IntroSubRoar = 3f;    // рёв
        private const float IntroSubDisplay = 2.9f; // показывает клешни: после лакомства, перед рёвом

        // ---------- ПОЯВЛЕНИЕ: ПАРАМЕТРЫ ----------
        // Первое появление целиком — около 11 секунд: подход ~2.8 с, тишина с короной 2 с,
        // разрывы и выход, лакомство, демонстрация, рёв. Повторные — короткая версия около 4 секунд
        private const float IntroStartDistance = 1400f;      // откуда начинается подземный ход
        private const float IntroStartDistanceShort = 700f;  // на повторных призывах
        private const float IntroStopDistance = 380f;        // выходит ПЕРЕД игроком, а не под ним
        private const float IntroTravelSpeed = 6f;           // медленно: бугор должен успеть прочитаться
        private const int IntroTravelMaxTicks = 340;         // предохранитель на подземный ход
        private const int IntroHushTicks = 120;              // тишина, пока встаёт корона
        private const int IntroHushTicksShort = 40;
        private const float IntroCrownRiseShare = 0.5f;      // за эту долю тишины корона выходит целиком
        private const float IntroTrembleShare = 0.4f;        // последняя доля тишины: корона дрожит, грунт лопается
        private const int IntroStandTicks = 40;              // выпрямился после приземления и смотрит
        private const int IntroStandTicksShort = 12;
        private const int IntroDisplayTicks = 78;            // = клип intro_display
        // Честное время после рёва: король стоит, пока игрок осматривается и читает имя
        private const int IntroAfterRoarGrace = 170;
        private const int IntroAfterRoarGraceShort = 80;
        private const int TitleCardTicks = 280;
        private const int TitleCardTicksShort = 150;
        private const float IntroBreachFirst = 0.34f;        // второй и первый малый разрывы в долях дрожи
        private const float IntroBreachSecond = 0.68f;
        private const float IntroBreachOffset = 130f;        // на сколько в сторону от центра
        private const int DeathCardTicks = 260;           // «Король пал» — когда туша почти осыпалась

        // ---------- СМЕРТЬ: РАСКЛАДКА ----------
        // Часы сцены — DeathElapsed (синхронный Timer), всё ниже в её тиках; сцена целиком — DyingTicks.
        // Клип death авторен по этим же часам (King_crab.Clips.cs), эффекты — UpdateDeathScene.
        // У каждого такта своё место в кадре и свой звук, такты не накладываются:
        //   УДАР    0    последний удар; от туч к короне растёт лидер молнии
        //           3    молния дошла: кадр в две краски, король — белый силуэт; ток по туше, трясёт (до 46)
        //           4    корона сбита и летит высоко к игроку
        //           48   обмяк; дымится
        //   КОРОНА  ~58  корона звякает о грунт, подскакивает, катится к ногам игрока (King_crab.Crown.cs)
        //           62   король приподнимается на звон; 86, 95 — щупает макушку: короны нет
        //           108  тянется к короне клешнёй
        //   КЛЮЧ    134, 150 давится, в пасти холодный свет; 162 запрокидывается
        //           172  плевок; ключ скачет по грунту и ложится к ~236 (King_crab.KeySpit.cs)
        //   КОНЕЦ   238  падает и больше не встаёт
        //           246  тучи расходятся, луч на ключ, ключ разгорается
        //           268  панцирь лопается и сгорает в песок (до 388); 330 — «Король пал»
        //           348  корона у ног игрока уходит к нему искрами; 410 — добыча, предмет на месте ключа
        private const int DeathCrownOffTick = 4;
        private const int DeathShockEndTick = 46;
        private const int DeathSlumpTick = 48;
        private const int DeathStirTick = 62;
        private const int DeathPatTick = 86;
        private const int DeathPat2Tick = 95;
        private const int DeathReachTick = 108;
        private const int DeathChokeTick = 134;
        private const int DeathChoke2Tick = 150;
        private const int DeathSpitWindupTick = 162;
        private const int DeathSpitTick = 172;
        private const int DeathCollapseTick = 238;
        private const int DeathSunbeamTick = 246;
        private const int DeathBurstTick = 268;
        private const int DeathDissolveStart = DeathBurstTick;
        private const int DeathDissolveEnd = DeathDissolveStart + 120;
        private const int DeathTitleTick = 330;
        private const int DeathCrownGoTick = DyingTicks - 62;
        private const float DeathStrikeSize = 1.7f;   // молния добивания — самая толстая в бою (KingCrabStorm.StrikeAt)
        private const int DeathTrembleInterval = 5;   // слабость: тушу мелко трясёт, пока он держится на лапах
        private const int DeathLootShrinkTick = 4;    // Timer, на котором хитбокс сжимается под добычу
        private const int DeathLootBox = 40;
        private const int DeathCrackCount = 10;
        private const int DeathCrackStagger = 3;      // трещины разгораются по очереди, а не разом — за разрядом
        private const int DeathCrackGrowTicks = 30;
        private const int DeathEmberInterval = 9;     // искры из трещин, пока король ещё цел
        private const int DeathEmberIntervalHot = 4;  // после падения трещины накаляются
        private const int DeathSandGrainsPerColumn = 12; // одна песчинка на столько столбцов пикселей в строке
        private const int DeathSandMaxPerTick = 10;

        private static readonly Color DeathCrackColor = new(255, 190, 90);
        private static readonly Color CrownGoldColor = new(255, 205, 110);

        private struct DeathCrack
        {
            public Vector2[] Points; // ломаная на панцире в лицевых координатах (как BodyAnchorToWorld)
            public float Length;
            public int Delay;
            public float Width;      // ответвления тоньше (King_crab.DeathFx.cs)
        }

        private readonly List<DeathCrack> _deathCracks = new();

        // Пиксели панциря на CPU: песок сыплется только там, где у спрайта есть панцирь,
        // и его же цветом. Общие для всех экземпляров — текстура одна
        private static Color[] _bodyPixels;
        private static int _bodyPixelsWidth;
        private bool _deathSceneStarted;
        private float _deathClock = -1f;  // часы сцены тиком раньше: такт срабатывает на пересечении
        private bool _deathTitleShown;

        private int _introBeat;        // клиент: сколько малых разрывов уже отыграло
        private bool _openingAttack;   // сервер: первая атака после появления — читаемая

        // Короткая версия — после победы или когда полное появление в этом мире уже показали.
        // Решение фиксируется на спавне (_introShort, шлётся): флаг мира меняется посреди сцены,
        // а длины её стадий обязаны совпадать на всех машинах до конца
        private bool _introShort;
        private bool IntroShort => _introShort;
        private int IntroHush => IntroShort ? IntroHushTicksShort : IntroHushTicks;

        // 0 — тишина только началась, 1 — выход; с какого момента корона дрожит
        private float IntroHushProgress => 1f - Timer / Math.Max(1f, IntroHush);
        private float IntroTremble => MathHelper.Clamp((IntroHushProgress - (1f - IntroTrembleShare)) / IntroTrembleShare, 0f, 1f);
        private float DeathElapsed => DyingTicks - Timer;

        #region Появление: AI

        // Сцену ставит тот, кто создал NPC (сервер или одиночная игра): клиенты получат
        // стейт и позицию по сети вместе с первой синхронизацией
        public override void OnSpawn(IEntitySource source)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            NPC.TargetClosest(false);
            // Вызов из лаборатории рига (dev-сборка): сразу на грунте, без кат-сцены
            bool labSpawn = false;
            DevSpawn(ref labSpawn);
            if (labSpawn)
                return;

            Player target = Main.player[NPC.target];
            // План кладёт алтарь (CrabSummonSystem). Без него — появился не с алтаря (отладка, чит-меню)
            CrabSpawnPlan plan = CrabSummonSystem.TakeSpawnPlan();
            _introShort = plan.Valid ? plan.Short : (DownedBossSystem.downedKingCrab || DownedBossSystem.seenKingCrabIntro);
            // Призвали прямо на суше — король сам хватает и бросает (King_crab.IntroToss.cs);
            // после переноса это уже сделала клешня у алтаря
            _introToss = !(plan.Valid && plan.Transfer);
            _openingAttack = true;
            int side = plan.Valid ? plan.Side : Math.Sign(NPC.Center.X - target.Center.X);
            if (side == 0)
                side = -1;

            // Жемчужина: у алтаря — в его чаше, после переноса — на песке. На каждом призыве:
            // короткая версия режет ожидание, а не саму историю «съел — схватил — бросил»
            if (plan.Valid && plan.Transfer)
                _feastPearl = plan.Pearl;
            else
                ClaimFeast(target);

            // На годной суше — из-под земли: так и задумано. Без неё — из воды (King_crab.WaterIntro.cs)
            if (!(plan.Valid && plan.GroundExit) && TryBeginWaterIntro(HasFeast ? _feastPearl : target.Center))
                return;

            if (HasFeast && !(plan.Valid && plan.Transfer))
                side = FeastSide(target, side);
            float anchorX = HasFeast ? _feastPearl.X : target.Center.X;

            // Прячем тушу в толщу грунта в стороне от игрока — оттуда начинается подземный ход
            float startX = anchorX + side * (IntroShort ? IntroStartDistanceShort : IntroStartDistance);
            float surfaceY = SurfaceAbove(startX, target.Bottom.Y);
            NPC.Center = new Vector2(startX, surfaceY + BurrowDepth);
            NPC.velocity = Vector2.Zero;
            NPC.noTileCollide = true;

            EnterState(CrabState.Intro, IntroTravelMaxTicks, IntroSubTravel);
            StateData = side; // сторона, с которой король подходит; дальше слот займёт точка выхода
        }

        private void AIIntro(Player target)
        {
            switch (SubState)
            {
                case IntroSubTravel: IntroTravel(target); break;
                case IntroSubCrown: IntroCrown(); break;
                case IntroSubErupt: IntroErupt(); break;
                case IntroSubStand: IntroStand(target); break;
                case IntroSubFeast: IntroFeast(); break;
                case IntroSubDisplay: IntroDisplay(target); break;
                case IntroSubTossReach: IntroTossReach(target); break;
                case IntroSubTossHold: IntroTossHold(target); break;
                case IntroSubTossAfter: IntroTossAfter(target); break;
                default: IntroRoar(target); break;
            }
        }

        // 1. Подземный ход: бугор с пылью бежит к игроку, гул нарастает с приближением
        private void IntroTravel(Player target)
        {
            NPC.noTileCollide = true;

            int side = StateData >= 0f ? 1 : -1;
            float goalX = HasFeast
                ? _feastPearl.X + side * FeastStandoff
                : target.Center.X + side * IntroStopDistance;
            float goalY = SurfaceAbove(goalX, target.Bottom.Y) + BurrowDepth;
            Vector2 desired = (new Vector2(goalX, goalY) - NPC.Center).SafeNormalize(Vector2.UnitY) * IntroTravelSpeed;
            NPC.velocity = Vector2.Lerp(NPC.velocity, desired, BurrowTravelTurn);

            float distX = Math.Abs(goalX - NPC.Center.X);
            float closeness = 1f - MathHelper.Clamp(distX / BurrowRumbleRange, 0f, 1f);
            if (EveryTicks(BurrowRumbleInterval))
                ScreenRumble(MathHelper.Lerp(BurrowRumbleMin, BurrowRumbleMax * 0.8f, closeness));
            if (EveryTicks(BurrowTrailInterval))
                SpawnSurfaceTrail(NPC.Center.X, target.Center.Y, closeness);
            if (EveryTicks(24))
                SoundEngine.PlaySound(CrabSounds.KingBurrow with { Volume = 0.2f + 0.4f * closeness, Pitch = -0.4f }, NPC.Center);

            if (distX > (HasFeast ? FeastExitTolerance : BurrowExitTolerance) && Timer > 0f)
                return;

            StateData = NPC.Center.X; // точка выхода зафиксирована
            EnterSubState(IntroSubCrown, IntroHush);
        }

        // 2. Тишина. Ни гула, ни тряски — только песок, осыпающийся с поднимающейся короны.
        // Сама корона — косметика (UpdateCrownEmerging), король тем временем подбирается под неё
        private void IntroCrown()
        {
            NPC.noTileCollide = true;

            float surfaceY = IntroSurfaceY();
            Vector2 goal = new Vector2(StateData, surfaceY + BurrowWarnDepth);
            NPC.velocity = Vector2.Lerp(NPC.velocity, (goal - NPC.Center) * 0.12f, 0.3f);

            float tremble = IntroTremble;
            if (_introFromWater)
            {
                // Над водой — пузыри и плеск вместо песка (King_crab.WaterIntro.cs)
                WaterIntroHushFx(surfaceY, tremble);
                if (tremble > 0f && EveryTicks(6))
                    ScreenRumble(MathHelper.Lerp(0.8f, BurrowRumbleMax * 0.7f, tremble));
                if (tremble > 0f && EveryTicks(20))
                    SoundEngine.PlaySound(SoundID.Item21 with { Volume = 0.25f + 0.35f * tremble, Pitch = -1f }, NPC.Center);
                if (Timer > 0f)
                    return;
                LeapFromWater(Main.player[NPC.target]);
                EnterSubState(IntroSubErupt, BurrowMaxAir);
                return;
            }

            if (EveryTicks(5))
                SpawnSandBurst(new Vector2(StateData - 24f, surfaceY - 6f), 48, 6, 2, 1.2f, 0.5f, 2f);

            // Конец тишины: под короной что-то огромное шевелится — гул возвращается,
            // грунт вокруг вздрагивает, расходится паутина трещин, и он лопается в два приёма
            if (tremble > 0f)
            {
                if (!Main.dedServ)
                    IntroBreakupTick(surfaceY, tremble);
                if (EveryTicks(6))
                    ScreenRumble(MathHelper.Lerp(0.8f, BurrowRumbleMax * 0.7f, tremble));
                if (EveryTicks(Math.Max(2, 9 - (int)(7f * tremble))))
                {
                    float x = StateData + Main.rand.NextFloatDirection() * 110f;
                    SpawnSandBurst(new Vector2(x - 20f, surfaceY - 6f), 40, 6, 4, 2f, 2f, 5f + 4f * tremble);
                }
                if (EveryTicks(20))
                    SoundEngine.PlaySound(SoundID.Item14 with { Volume = 0.25f + 0.35f * tremble, Pitch = -1f }, NPC.Center);
            }

            if (Timer > 0f)
                return;

            EruptFromGround(new Vector2(StateData, surfaceY));
            EnterSubState(IntroSubErupt, BurrowMaxAir);
        }

        // 3. Выход наружу и тяжёлое приземление
        private void IntroErupt()
        {
            NPC.velocity.Y += Gravity * EruptGravityShare;
            if (NPC.velocity.Y > 0f)
                NPC.noTileCollide = false; // на спуске снова ловим землю

            // Из воды — с туши льёт вода, из песка — сыплется песок
            if (_introFromWater)
            {
                if (!Main.dedServ && EveryTicks(2))
                {
                    Dust d = Dust.NewDustPerfect(NPC.Bottom + new Vector2(Main.rand.NextFloatDirection() * 90f, -Main.rand.NextFloat(80f)),
                        DustID.Water, new Vector2(Main.rand.NextFloatDirection(), Main.rand.NextFloat(1f, 3f)));
                    d.scale = Main.rand.NextFloat(1.2f, 1.8f);
                }
            }
            else
            {
                SpawnSandBurst(NPC.Bottom - new Vector2(60f, 6f), 120, 10, 4, 3f, 2f, 6f);
            }

            if (!Landed() && Timer > 0f)
                return;

            NPC.velocity.X = 0f;
            LandFromEruption();
            if (!Main.dedServ && !IntroShort)
                IntroLandingShock();
            EnterSubState(IntroSubStand, IntroShort ? IntroStandTicksShort : IntroStandTicks);
        }

        // Дрожь перед выходом: трещины расползаются от центра, в двух точках грунт лопается заранее
        private void IntroBreakupTick(float surfaceY, float tremble)
        {
            if (EveryTicks(4))
            {
                float x = StateData + Main.rand.NextFloatDirection() * (30f + 170f * tremble);
                Vector2 at = new(x, SurfaceAbove(x, surfaceY + 40f));
                CrackSurface(at, tremble > 0.55f ? Main.rand.Next(2) : 0, WarnCrackLife);
                HopStones(at, 2, 2.4f + 2.6f * tremble);
            }

            if (_introBeat == 0 && tremble >= IntroBreachFirst)
            {
                _introBeat = 1;
                IntroMinorBreach(-1, 0.85f);
            }
            else if (_introBeat == 1 && tremble >= IntroBreachSecond)
            {
                _introBeat = 2;
                IntroMinorBreach(1, 1.15f);
            }
        }

        // Малый разрыв: столб песка и камни сбоку от короны — будто снизу пробует клешня
        private void IntroMinorBreach(int side, float power)
        {
            float x = StateData + side * IntroBreachOffset;
            Vector2 surface = new(x, SurfaceAbove(x, NPC.Center.Y));
            if (WaterAt(surface - new Vector2(0f, 8f)))
                return;

            TriggerBurrowBurst(surface, 120f * power, 110f * power, 30f);
            RuptureSpray(surface, power);
            Feel(power > 1f ? Tier.Heavy : Tier.Medium, -Vector2.UnitY);
            ImpactLight(surface, ImpactLightColor, 1.2f * power, 14);
            SoundEngine.PlaySound(CrabSounds.GroundCrack with { Volume = 0.7f }, surface);
            SoundEngine.PlaySound(CrabSounds.GroundRupture with { Pitch = -0.4f, Volume = 0.55f * power }, surface);
        }

        private void RuptureSpray(Vector2 surface, float power)
        {
            Color ground = GroundColor(surface);
            int span = 3;
            for (int i = 0; i < 9; i++)
            {
                float spread = Main.rand.NextFloatDirection();
                int tileX = (int)(surface.X / 16f) + (int)(spread * span);
                Vector2 velocity = new(spread * 4f, -Main.rand.NextFloat(7f, 13f) * power);
                SoAParticles.SpawnTileChunk(new Vector2(tileX * 16f + 8f, surface.Y - 8f), velocity, tileX, (int)(surface.Y / 16f) + 1, ground, Main.rand.Next(50, 90));
            }
            SoAParticles.SpawnHeave(surface.X, surface.Y, 80f, 16f * power, ground, 120, 0.15f);
        }

        // Тяжёлая посадка после выхода: ударная волна и дождь из камней, что он поднял
        private void IntroLandingShock()
        {
            TriggerImpactRing(NPC.Bottom, 560f, 42f, 0.5f);
            ScreenWave(NPC.Bottom - new Vector2(0f, 20f), 0.5f, 28f);
            Vector2 center = NPC.Bottom;
            for (int delay = 4; delay <= 30; delay += 5)
            {
                ScheduleFx(delay, () =>
                {
                    Color ground = GroundColor(center);
                    for (int i = 0; i < 3; i++)
                    {
                        Vector2 from = center + new Vector2(Main.rand.NextFloatDirection() * 260f, -Main.rand.NextFloat(380f, 520f));
                        SoAParticles.SpawnClod(from, new Vector2(Main.rand.NextFloatDirection() * 1.6f, Main.rand.NextFloat(5f, 10f)),
                            new Color(ground.ToVector3() * Main.rand.NextFloat(0.65f, 0.95f)), Main.rand.NextFloat(4f, 9f), Main.rand.Next(50, 80));
                    }
                });
            }
        }

        // 4. Пауза: выпрямился, стряхивает песок и смотрит на того, кто его позвал —
        // или на жемчужину, если позвали с алтаря
        private void IntroStand(Player target)
        {
            ApplyGravity();
            Brake();
            if (HasFeast)
                FaceX(_feastPearl.X);
            else
                FaceTarget(target);

            if (EveryTicks(7))
                SpawnSandBurst(NPC.Center - new Vector2(90f, 60f), 180, 60, 3, 1f, -1.5f, 0.5f); // песок осыпается с панциря

            if (Timer > 0f)
                return;

            if (CanReachFeast())
            {
                EnterSubState(IntroSubFeast, FeastTicks);
                return;
            }
            _feastPearl = Vector2.Zero; // приземлился не там — не дотянуться
            BeginDisplayOrRoar();
        }

        // После лакомства — хват и бросок (призыв на суше) или демонстрация (после переноса),
        // повторные призывы сразу ревут
        private void BeginDisplayOrRoar()
        {
            if (_introToss)
                BeginToss(Main.player[NPC.target]);
            else if (IntroShort)
                EnterSubState(IntroSubRoar, RoarWindupTicks);
            else
                EnterSubState(IntroSubDisplay, IntroDisplayTicks);
        }

        private void IntroDisplay(Player target)
        {
            ApplyGravity();
            Brake();
            FaceTarget(target);

            if (Timer > 0f)
                return;
            EnterSubState(IntroSubRoar, RoarWindupTicks);
        }

        // 5. Рёв (клип roar: вдох, пик) и выпуск — с именем на экране при первой встрече
        private void IntroRoar(Player target)
        {
            ApplyGravity();
            Brake();
            FaceTarget(target);

            if (Timer > 0f)
                return;

            // Сцену досмотрели до рёва — в этом мире дальше короткая версия
            if (Main.netMode != NetmodeID.MultiplayerClient && !DownedBossSystem.seenKingCrabIntro)
            {
                DownedBossSystem.seenKingCrabIntro = true;
                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.WorldData);
            }

            SoundEngine.PlaySound(CrabSounds.KingRoar, NPC.Center);
            TriggerImpactRing(NPC.Center, 480f, 36f, 0.8f);
            ScreenPunch(8f, 26);
            if (!Main.dedServ)
            {
                PlayClip("roar_release", once: true); // свет, волна-преломление, пыль из-под лап
                if (LocalPlayerInFight())
                    ShowIntroTitle();
            }
            EnterState(CrabState.Scuttle, IntroShort ? IntroAfterRoarGraceShort : IntroAfterRoarGrace);
        }

        // Полное имя с титулом — один раз; на повторных только имя, коротко
        private void ShowIntroTitle()
        {
            LocalizedText title = Language.GetText("Mods.SoA.Misc.KingCrabTitle");
            if (IntroShort)
            {
                BossTitleCard.Show(title, null, TitleCardTicksShort);
                return;
            }
            BossTitleCard.Show(title, Language.GetText("Mods.SoA.Misc.KingCrabSubtitle"), TitleCardTicks, TitleCardStyle.Royal);
        }

        #endregion

        #region Смерть

        // Сжимает хитбокс вокруг центра: добыча падает в точку, а не по всей туше
        private void ShrinkHitbox(int size)
        {
            Vector2 center = NPC.Center;
            NPC.width = size;
            NPC.height = size;
            NPC.Center = center;
        }

        // Доля рассыпания туши: 0 — цела, 1 — осыпалась целиком. Медленно трогается,
        // разгоняется и медленно доходит до ног — без рывка на старте и обрыва в конце
        private float DeathWipe()
        {
            if (State != CrabState.Dying)
                return 0f;
            float t = MathHelper.Clamp((DeathElapsed - DeathDissolveStart) / (float)(DeathDissolveEnd - DeathDissolveStart), 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        // Скорость, с которой играет базовый клип: темп атаки. Клип смерти идёт по часам сцены (ClipRate)
        private float BaseClipRate => State == CrabState.Dying ? 1f : ActionTempo;

        // Прозрачность ног и клешней: гаснут чуть быстрее, чем осыпается панцирь
        private float DeathPartOpacity() => 1f - MathHelper.Clamp(DeathWipe() * 1.4f, 0f, 1f);

        // Такт сцены: true ровно один раз, когда часы пересекли tick. Клиент, узнавший о смерти
        // с опозданием, отыграет пропущенные такты подряд
        private bool DeathBeat(int tick) => _deathClock < tick && DeathElapsed >= tick;

        // Тикается из TickVisuals (клиент). Старт сцены ловим по смене стейта, а не в CheckDead:
        // в сетевой игре смерть решает сервер, клиент узнаёт о ней из синхронизации
        private void UpdateDeathScene()
        {
            if (State != CrabState.Dying)
            {
                _deathSceneStarted = false;
                _deathTitleShown = false;
                _deathClock = -1f;
                ResetKeySpit();
                return;
            }

            if (!_deathSceneStarted)
            {
                _deathSceneStarted = true;
                OnFinalBlow();
            }

            UpdateDeathShock(); // разряд по туше (King_crab.DeathFx.cs)
            if (DeathBeat(DeathSlumpTick))
                OnDeathSlump();
            if (DeathBeat(DeathStirTick))
                SoundEngine.PlaySound(CrabSounds.KingInhale with { Pitch = -0.5f, Volume = 0.45f }, NPC.Center);
            if (DeathBeat(DeathPatTick) || DeathBeat(DeathPat2Tick))
                OnDeathPat();
            if (DeathBeat(DeathReachTick))
                SoundEngine.PlaySound(CrabSounds.KingBark with { Pitch = -0.6f, Volume = 0.4f }, NPC.Center);
            DeathWeakness();

            UpdateKeySpit(); // давится, плюёт, ключ скачет и ложится (King_crab.KeySpit.cs)

            if (DeathBeat(DeathCollapseTick))
                OnCollapse();
            if (DeathBeat(DeathBurstTick))
                OnShellBurst();
            LightDeathCracks();

            float wipe = DeathWipe();
            if (wipe > 0f && wipe < 1f)
            {
                PourSandFromWipe(wipe);
                LightDissolveEdge(wipe);
            }
            else if (wipe <= 0f && DeathElapsed > 20f
                && EveryTicks(DeathElapsed >= DeathCollapseTick ? DeathEmberIntervalHot : DeathEmberInterval))
                SpawnCrackEmber();

            if (!_deathTitleShown && DeathElapsed >= DeathTitleTick)
            {
                _deathTitleShown = true;
                SpawnDustCloud(NPC.Bottom, 260f, 10, 0.7f); // осыпь оседает
                if (LocalPlayerInFight())
                {
                    BossTitleCard.Show(Language.GetText("Mods.SoA.Misc.KingCrabFallenTitle"),
                        Language.GetText("Mods.SoA.Misc.KingCrabFallenSubtitle"), DeathCardTicks);
                }
            }

            _deathClock = DeathElapsed;
        }

        // Последний удар: в корону бьёт молния — шторм кончается вместе с королём. Лидер молнии
        // идёт от туч три тика; кадр удара, белый силуэт и разряд — когда она дошла
        // (OnLightningHit, King_crab.DeathFx.cs). Стоп-кадра позы нет: клип идёт по часам сцены
        private void OnFinalBlow()
        {
            Vector2 crown = _crownMode == CrownMode.Seated ? CrownSeatWorld(out _) - new Vector2(0f, 20f) : NPC.Center - new Vector2(0f, 40f);
            KingCrabStorm.StrikeAt(crown, DeathStrikeSize);
            ScreenPunch(3f, 8);
            SoundEngine.PlaySound(SoundID.NPCDeath1 with { Pitch = -0.6f }, NPC.Center);
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.3f, Volume = 0.8f }, NPC.Center);

            // Трещины: ломаные с ответвлениями, разгораются по очереди (King_crab.DeathFx.cs)
            GenerateDeathCracks();
        }

        // Разряд отпустил: туша шлёпается на песок и дымится
        private void OnDeathSlump()
        {
            ScreenPunch(2.5f, 10, Vector2.UnitY);
            ShockBody(new Vector2(0f, 2f), 2f);
            SpawnDustCloud(NPC.Bottom, 220f, 6, 0.6f);
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = 0.1f, Volume = 0.4f }, NPC.Bottom);
        }

        // Щупает макушку, где была корона: глухой стук по панцирю, с него сыплется песок
        private void OnDeathPat()
        {
            Vector2 top = BodyAnchorToWorld(DeathShockHub);
            ShockBody(new Vector2(0f, 1.2f), 0.6f);
            SoundEngine.PlaySound(CrabSounds.KingHit with { Pitch = 0.3f, Volume = 0.3f }, top);
            int dust = GroundDustType(NPC.Bottom);
            for (int i = 0; i < 3; i++)
            {
                Dust d = Dust.NewDustPerfect(top + new Vector2(Main.rand.NextFloat(-18f, 18f), 4f), dust,
                    new Vector2(Main.rand.NextFloatDirection() * 0.8f, Main.rand.NextFloat(0.2f, 1.2f)));
                d.scale = Main.rand.NextFloat(0.8f, 1.1f);
            }
        }

        // Между тактами: пока король держится на лапах, его мелко трясёт (пружины рига);
        // после разряда панцирь дымится
        private void DeathWeakness()
        {
            float e = DeathElapsed;
            bool upright = (e >= DeathStirTick + 14 && e < DeathChokeTick) || (e > DeathSpitTick + 6 && e < DeathCollapseTick - 10);
            if (upright && EveryTicks(DeathTrembleInterval))
                ShockBody(new Vector2(Main.rand.NextFloatDirection() * 0.7f, 0f), 0.3f);

            if (e >= DeathShockEndTick - 10 && e < DeathChokeTick && EveryTicks(7))
            {
                Vector2 at = BodyAnchorToWorld(new Vector2(Main.rand.NextFloat(-80f, 80f), Main.rand.NextFloat(-50f, -20f)));
                SoAParticles.SpawnSmoke(at, new Vector2(Main.rand.NextFloatDirection() * 0.3f, -Main.rand.NextFloat(0.6f, 1.1f)),
                    new Color(70, 66, 72), 14f, 44f, 0.28f, 60);
            }
        }

        // Силы кончились: туша падает на песок и больше не встаёт
        private void OnCollapse()
        {
            ScreenPunch(7f, 22, Vector2.UnitY);
            ShockBody(new Vector2(0f, 3f), 3f);
            SandImpact(NPC.Bottom, Tier.Heavy, hot: false);
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.45f, Volume = 0.75f }, NPC.Bottom);
            ScheduleFx(18, () => SpawnSandBurst(NPC.Bottom - new Vector2(120f, 4f), 240, 8, 16,
                2f, 0.3f, 2f, 0.7f, 1.1f));
        }

        // Песок сыплется с линии, которая ползёт по панцирю сверху вниз. Песчинки берутся из
        // РЕАЛЬНЫХ пикселей панциря в этой строке спрайта: сыплется только там, где панцирь есть,
        // его же цветом и с плотностью по ширине строки. Раньше песок сыпался равномерной
        // полосой на всю ширину — у купола панциря он висел в воздухе по бокам
        private void PourSandFromWipe(float wipe)
        {
            if (!EnsureBodyPixels())
                return;

            Texture2D tex = TextureAssets.Npc[Type].Value;
            int frameHeight = tex.Height / Math.Max(1, Main.npcFrameCount[Type]);
            int row = Math.Clamp((int)(frameHeight * DissolveLine(wipe)), 0, frameHeight - 1); // строка рваной кромки шейдера
            int rowStart = (NPC.frame.Y + row) * _bodyPixelsWidth;

            Span<short> solid = stackalloc short[_bodyPixelsWidth];
            int solidCount = 0;
            for (int x = 0; x < _bodyPixelsWidth; x++)
            {
                if (_bodyPixels[rowStart + x].A > 32)
                    solid[solidCount++] = (short)x;
            }
            if (solidCount == 0)
                return;

            BodySpriteTransform(out Vector2 center, out float rotation, out Vector2 scale);
            // Песок — цвета грунта, на котором король стоит: на синем Tidesand бежевый был чужим
            Color sand = new(GetGroundTint(NPC.Bottom));
            bool flipped = VisualDir > 0f; // так же, как в DrawBodySprite
            int grains = Math.Clamp(solidCount / DeathSandGrainsPerColumn, 1, DeathSandMaxPerTick);

            for (int i = 0; i < grains; i++)
            {
                int column = solid[Main.rand.Next(solidCount)];
                float localX = column + 0.5f - _bodyPixelsWidth / 2f;
                if (flipped)
                    localX = -localX;
                Vector2 local = new Vector2(localX * scale.X, (row - frameHeight / 2f) * scale.Y);
                Vector2 at = center + local.RotatedBy(rotation);

                // Цвет пикселя панциря, чуть присыпанный песком — это сам панцирь осыпается
                Color shell = _bodyPixels[rowStart + column];
                Color color = Color.Lerp(shell, sand, Main.rand.NextFloat(0.1f, 0.45f));
                color.A = 255;
                bool chunk = Main.rand.NextBool(6); // изредка откалывается кусок покрупнее
                SoAParticles.SpawnDebris(at, new Vector2(Main.rand.NextFloatDirection() * (chunk ? 2.2f : 1.2f),
                        Main.rand.NextFloat(-1.2f, 0.4f)), color,
                    chunk ? Main.rand.NextFloat(4.5f, 7f) : Main.rand.NextFloat(2f, 4f), Main.rand.Next(120, 170));
            }

            if (EveryTicks(4))
            {
                int column = solid[Main.rand.Next(solidCount)];
                float localX = (column - _bodyPixelsWidth / 2f) * (flipped ? -1f : 1f);
                Vector2 at = center + new Vector2(localX * scale.X, (row - frameHeight / 2f) * scale.Y).RotatedBy(rotation);
                SoAParticles.SpawnSmoke(at, new Vector2(Main.rand.NextFloatDirection() * 0.5f, -0.25f),
                    sand, 40f, 110f, 0.3f, 70);
            }
            if (EveryTicks(10))
                SoundEngine.PlaySound(SoundID.Item13 with { Pitch = -0.6f, Volume = 0.3f }, NPC.Center);
        }

        // Пока король ещё цел, из трещин срываются тлеющие искры — пауза после оседания не пустая
        private void SpawnCrackEmber()
        {
            if (_deathCracks.Count == 0)
                return;
            DeathCrack crack = _deathCracks[Main.rand.Next(_deathCracks.Count)];
            if (DeathElapsed - crack.Delay < DeathCrackGrowTicks * 0.5f)
                return;

            Vector2 at = BodyAnchorToWorld(crack.Points[Main.rand.Next(crack.Points.Length)]);
            SoAParticles.SpawnStreak(at, new Vector2(Main.rand.NextFloatDirection() * 0.8f, -Main.rand.NextFloat(1.5f, 3.2f)),
                DeathCrackColor, 2.2f, gravity: -0.02f, life: Main.rand.Next(24, 40), lengthPerSpeed: 2f);
            SoAParticles.AddLight(at, DeathCrackColor, 0.6f, 6);
        }

        private bool EnsureBodyPixels()
        {
            if (_bodyPixels != null)
                return true;
            Texture2D tex = TextureAssets.Npc[Type].Value;
            if (tex == null)
                return false;
            _bodyPixels = new Color[tex.Width * tex.Height];
            tex.GetData(_bodyPixels);
            _bodyPixelsWidth = tex.Width;
            return true;
        }

        #endregion
    }
}
