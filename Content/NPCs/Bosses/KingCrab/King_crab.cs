using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems;
using SoADev.Common.Utils;
using SoADev.Common.Systems.Loot;
using SoADev.Common.UI;
using SoADev.Content.Items.Consumables;
using SoADev.Content.Items.Consumables.Keys;
using SoADev.Content.Items.Materials.MonsterDrops;
using SoADev.Content.Items.Weapons;
using SoADev.Content.Projectiles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    [AutoloadBossHead]
    public partial class King_crab : ModNPC, IStagedNpc
    {
        private enum CrabState
        {
            Scuttle,       // базовое поведение: сближение с целью, пауза между атаками
            ClawSlam,      // удар клешнёй вперёд, шоквейв по земле
            ClawSweep,     // рывок клешнёй в сторону, оставляет волну
            BubbleVolley,  // веер из 6 пузырей
            JumpCrush,     // прыжок и приземление: шоквейв в обе стороны и кольцо пузырей
            TideCall,      // стена воды через арену (с брешью)
            Burrow,        // уход под песок и появление в другой точке
            CrushingGrip,  // захлоп клешнёй в выпаде, большой урон
            TsunamiClap,   // хлопок обеими клешнями, две расходящиеся волны
            RoyalRoar,     // рёв: отбрасывает игрока и меняет траектории пузырей
            OceanRage,     // «ярость океана»: гонит нарушителя обратно в воду (King_crab.Rage.cs)
            Dying,         // последний взгляд перед смертью
            Phase2Transition, // кат-сцена смены фазы: бой на паузе, король неуязвим
            CourtDuel,        // свита фазы 2: король уходит под песок и в бою не участвует
            Intro,            // появление: идёт под песком, из грунта встаёт корона, выход и рёв (King_crab.Cinematics.cs)
            Stagger,          // промахнулся тяжёлой атакой: стоит оглушённый, бить его — самое время
            SandVolley,       // подземный залп: из-под песка шарами, между залпами выглядывает (King_crab.SandVolley.cs)
            RoyalAscent,      // королевский взлёт, Expert+: ракетой на струе к игроку наверху (King_crab.Ascent.cs)
            CrownCall,        // борьба за корону: вступление, корону сбивает молния (King_crab.CrownCall.cs)
            CrownDon,         // надевает подобранную корону
            CrownTaken,       // большая волна уносит короля
            CrownSnatch,      // хватает корону с головы носителя; достал — схватка (King_crab.CrownSnatch.cs)
            CrownSwipes,      // три маха клешнёй за короной
            CrownPounce,      // прыжок с вытянутой клешнёй за короной
        }

        // ---------- СТАТЫ ----------
        // Этап — после Пожирателя/Мозга: Скелетрон 4400 HP при защите 10, Королева пчёл 3400 при 8.
        // У короля сверх того длинные отрезки неуязвимости (подкоп, гвардия, свита),
        // поэтому здоровье и защита ниже, а урон добирается в окнах наказания (Stagger, ShellCrack)
        private const int LifeMax = 3600;
        private const int Defense = 12;
        private const int DefensePhase2 = 8;       // в фазе 2 защита ниже (реф)
        private const int ContactDamage = 26;
        private const int JumpContactDamage = 34;  // на приземлении бьёт сильнее
        private const int ClawSweepContactDamage = 30;
        private const int GripContactDamage = 40;

        private const float Phase2Threshold = 0.6f;     // 60% HP
        private const float DesperateThreshold = 0.25f; // 25% HP
        private const float FinaleThreshold = 0.2f;     // 20% HP: борьба за корону (King_crab.CrownWar.cs)

        // ---------- ДЛИТЕЛЬНОСТИ АТАК ----------
        // ВНИМАНИЕ: на этих же числах построены клипы в King_crab.Animation.cs.
        // Меняешь тут — проверь, что ключи клипа не вылезли за длительность.
        private const int ClawWindupTicks = 45;        // замах слэма; удар на 44-м тике
        private const int ClawRecoverTicks = 30;
        private const int ClawSweepWindupTicks = 60;   // замах-телеграф перед рывком
        private const int ClawSweepDashTicks = 30;     // сам рывок
        private const int VolleyTicks = 46;            // залп: выстрелы на 11/18/25/32/39/46
        private const int JumpCrouchTicks = 25;
        private const int TideTelegraphTicks = 55;
        private const int GripWindupTicks = 50;
        private const int GripLungeTicks = 18;
        private const int RoarWindupTicks = 45;
        private const int TsunamiWindupTicks = 55;     // хлопок на 47-м тике
        private const int DyingTicks = 410;            // сцена смерти целиком; раскладка по тикам — King_crab.Cinematics.cs
        private const int Phase2TransitionTicks = 130; // = длина клипа phase2_transition

        private const int RecoverTicks = 26;           // общий отход после тяжёлых атак
        // Пауза между атаками и скорость хода — плавные по здоровью, см. King_crab.Tempo.cs

        // ---------- ПАРАМЕТРЫ АТАК ----------
        private const int ShockwaveDamage = 28;
        private const int BubbleDamage = 22;
        private const int TsunamiWaveDamage = 24;
        private const int TideWaveDamage = 26;

        private const int VolleyShots = 6;             // веер из 6 пузырей (реф)
        private static readonly float[] VolleyShotTicks = { 11f, 18f, 25f, 32f, 39f, 46f }; // = щелчки пинцера в клипе
        private const float VolleySpread = 0.42f;      // полураствор веера (рад)
        private const float VolleySpeed = 7.5f;

        private const float SweepDashSpeed = 13f;
        private const float JumpArcSpeed = 9f;         // горизонталь прыжка
        private const float JumpLaunchSpeed = 15f;     // вертикаль прыжка
        private const float GripLungeSpeed = 16f;

        internal const int TideWallCount = 7;           // валов в стене
        internal const float TideWallSpacing = 62f;     // шаг по вертикали
        internal const float TideWallSpeed = 6.5f;
        private const float TideWallStartDist = 760f;  // откуда стена начинает ход

        private const int RoarMinBubbles = 3;          // рёв берём, только когда есть что перенацелить
        private const float RoarPushSpeed = 9f;

        // Сколько королевского хитина падает — одно число и для Classic, и для мешка
        internal const int RoyalChitinDropMin = 8;
        internal const int RoyalChitinDropMax = 16;
        internal const int MaskDropChance = 7;     // 1/7, как у ванильных масок боссов
        internal const int TrophyDropChance = 10;  // 1/10, как у ванильных трофеев

        // Оружие с короля — одно из трёх на игрока, как у ванильных боссов (и в мешке, и в Classic)
        internal static int[] WeaponDrops() => new[]
        {
            ModContent.ItemType<RoyalRegalia>(),
            ModContent.ItemType<CrabMageStaff>(),
            ModContent.ItemType<CrabPaladinConch>(),
        };

        // Набор атак по фазам: фаза 1 — медленные тяжёлые удары, фаза 2 добавляет к ним своё (реф)
        private static readonly CrabState[] Phase1Attacks =
        {
            CrabState.ClawSlam, CrabState.ClawSweep, CrabState.BubbleVolley, CrabState.Burrow,
            CrabState.CrushingGrip, // захват с фазы 1: там бьёт об землю раз, дальше — больше (King_crab.Grip.cs)
            CrabState.SandVolley,   // только если игрок далеко или выше короля
        };
        private static readonly CrabState[] Phase2Attacks =
        {
            CrabState.JumpCrush, CrabState.TideCall, CrabState.TsunamiClap,
            CrabState.RoyalRoar,
            CrabState.RoyalAscent,  // Expert+, только если игрок высоко над королём
        };

        // Свита фазы 2: паладин и маг выходят прямо в кат-сцене, отсчёт по её таймеру
        private const int EscortWarnTicks = 95;        // бугры на местах выхода
        private const int EscortSpawnTicks = 70;       // сам выход
        private const float EscortSpawnOffsetX = 200f;
        private const int CourtDuelMaxTicks = 9000;    // предохранитель: 150 секунд под песком
        private const int CourtHealPeriod = 180;       // бой свиты: король лечится под песком, +1% HP раз в 3 с
        private const float CourtHealShare = 0.01f;
        private const float CourtHealCap = 0.7f;       // выше 70% не лечится; фаза 2 второй раз не начнётся (_phase2Announced)
        private const float CourtDuelDepth = 360f;     // глубже обычного подкопа: короля не должно быть видно
        private const float CourtPatrolRadius = 260f;  // кружит под ареной: след ходит вокруг игрока
        private const float CourtPatrolRate = 0.016f;
        private const float CourtPatrolSpeed = 7f;

        private const int BurrowDigTicks = 24;         // закапывание перед «королевской гвардией»
        private const int BurrowMaxAir = 120;          // предохранитель на вылет
        private const float BurrowDepth = 220f;        // насколько глубоко уходит под грунт

        // ---------- ПОДКОП: СТАДИИ ----------
        // ВНИМАНИЕ: числа завязаны на риг и отрисовку. Всё, что МЕНЬШЕ 2, риг считает «король
        // ещё не в воздухе» (King_crab.Legs.cs) и «корона снята» (King_crab.Crown.cs);
        // ровно 2 — вылет наружу. Порядок и границы менять только вместе с теми файлами.
        private const float BurrowHideMargin = 130f; // верх туши с клешнями выше центра на столько
        private const float BurrowSubPrep = 0f;     // упёрся и присел
        private const float BurrowSubSink = 0.5f;   // проваливается сквозь грунт (ещё виден)
        private const float BurrowSubTravel = 1f;   // идёт под землёй (скрыт)
        private const float BurrowSubWarn = 1.5f;   // бугор на поверхности (скрыт)
        private const float BurrowSubErupt = 2f;    // вылет наружу

        // «Королевская гвардия» и бой свиты: та же стадия провала между приседом (0) и
        // ожиданием под землёй (1). Меньше 1 — король ещё на виду и бьётся
        private const float CourtSubSink = 0.5f;

        // ---------- ПОДКОП: ТАЙМИНГИ ----------
        private const int BurrowPrepTicks = 26;        // остановка и присед перед нырком
        private const int BurrowSinkTicks = 22;        // сколько проваливается вниз
        private const int BurrowTravelMaxTicks = 170;  // предохранитель на подземный переход
        private const int BurrowWarnTicks = 52;        // кочка и трещины — телеграф точки выхода (не короче 45: успеть выйти из зоны без ботинок)

        // ---------- ПОДКОП: ДВИЖЕНИЕ ----------
        private const float BurrowSinkSpeed = 5f;      // с какой скоростью начинает проваливаться
        private const float BurrowSinkAccel = 1.1f;    // и как разгоняется вниз
        private const float BurrowSinkSpeedMax = 18f;
        private const float BurrowTravelSpeed = 13f;   // скорость хода под землёй
        private const float BurrowTravelTurn = 0.12f;  // инерция подземного хода (0..1)
        private const float BurrowExitTolerance = 45f; // насколько точно подходит под игрока
        private const float BurrowWarnDepth = 120f;    // на сколько подходит к поверхности в телеграфе
        // Высота вылета — по игроку, а не фиксированная: раньше король всегда взлетал на ~740 px.
        // Сначала он обязан целиком выбраться из толщи, дальше поднимается над грунтом
        // ровно на высоту игрока плюс запас — стоишь на земле, и подскок невысокий
        private const float EruptGravityShare = 0.6f;  // гравитация на вылете — доля от Gravity
        private const float EruptMinClearance = 50f;   // подъём низа туши над грунтом, если игрок внизу
        private const float EruptClearanceMargin = 60f; // запас над ногами игрока
        private const float EruptMaxClearance = 460f;
        private const float EruptUnderwaterClearance = 110f; // под водой — только выбраться из дна, дальше плывёт
        private const float EruptUnderwaterDrag = 0.86f;     // вода гасит вылет за несколько тиков

        // ---------- ПОДКОП: ЭФФЕКТЫ ----------
        private const float BurrowRumbleMin = 1.2f;    // тряска в начале подземного хода
        private const float BurrowRumbleMax = 6.5f;    // и у самой точки выхода
        private const int BurrowRumbleInterval = 6;    // как часто подновлять тряску
        private const float BurrowRumbleRange = 900f;  // с какого расстояния тряска начинает расти
        private const int BurrowTrailInterval = 5;     // как часто сыпать землю над крабом
        private const float BurrowEruptShake = 11f;    // удар камеры на выпрыгивании

        // ---------- ПОВЕДЕНИЕ ----------
        private const float WalkAccel = 0.16f;
        // Ближе не подходит. При 190 край туши стоял в 60 px от игрока, клешня перекрывала его, и
        // любой выпад был без шансов; теперь кончик клешни останавливается у края игрока
        private const float KeepDistance = 270f;
        private const float Gravity = 0.45f;
        private const float MaxFallSpeed = 16f;
        private const float ObstacleHopSpeed = 8.5f;   // подскок через уступ при упоре в стену

        // ---------- СПУСК К ИГРОКУ ----------
        // Без этого король, оказавшись на платформе или уступе над игроком, тормозил по
        // KeepDistance и стоял сверху до конца боя: атаки в упор не достают, а спуститься нечем
        private const float DropDownHeight = 120f;     // насколько игрок должен быть ниже
        private const int DropThroughTicks = 16;       // сколько тиков игнорируем настил на спуске
        private const float DropHopSpeed = 5f;         // горизонтальный подскок в сторону игрока
        private const float DropHopLift = 5f;          // и подброс перед прыжком с уступа

        private const float TurnDeadzone = 56f;        // ближе этого по X к центру король не разворачивается
        private const float MeleeRange = 260f;         // дальность слэма и захлопа
        private const float SweepRange = 520f;
        private const float ProudDistance = 700f;      // дальше этого — «гордая поза»
        private const int SulkTicks = 30;              // «недовольство» после промаха
        private const int CrownCareTicks = 40;         // задняя клешня придерживает корону
        private const int RageTicks = 26;              // ярость от крупного урона
        private const int ShellCrackTicks = 120;       // окно 1.5x урона после тяжёлой атаки

        // Оглушение после промаха тяжёлой атакой: стоит, не бьёт контактом, ловит 1.5x урона.
        // Короче к концу боя, но никогда не меньше полутора секунд — окно должно читаться
        private const int StaggerTicksFullHealth = 130;
        private const int StaggerTicksNearDeath = 85;
        private const int StaggerHitCut = 20;          // волна всё-таки достала игрока — оглушение обрывается

        private const int CrownCareDamage = 45;        // с какого урона придерживает корону
        private const int RageDamage = 90;             // с какого урона впадает в ярость
        private const float ShellCrackMult = 1.5f;     // множитель в окне ShellCrack
        private const float CrownWeakMult = 2f;        // попадание по короне (фаза 2 и Desperate)

        private const int CrownHitboxSize = 80;        // сторона квадратной зоны короны (px мира)
        private const int CrownMeleeReachX = 60;       // допуск ближнего боя до зоны короны по X
        private const int CrownMeleeReachY = 40;       // и по Y

        // ---------- СОСТОЯНИЕ ----------
        // Боевое — в ai[], синхронизируется ванильно
        private CrabState State
        {
            get => (CrabState)(int)NPC.ai[0];
            set => NPC.ai[0] = (int)value;
        }

        private float Timer
        {
            get => NPC.ai[1];
            set => NPC.ai[1] = value;
        }

        private float SubState
        {
            get => NPC.ai[2];
            set => NPC.ai[2] = value;
        }

        // Свободный слот под нужды конкретной атаки (счётчик выстрелов, точка подкопа и т.п.)
        private float StateData
        {
            get => NPC.ai[3];
            set => NPC.ai[3] = value;
        }

        // Фаза 2 держится флагом: в бою свиты король лечится выше 60%, но назад в фазу 1 не откатывается
        private bool Phase2 => _phase2Announced || NPC.life <= NPC.lifeMax * Phase2Threshold;
        private bool Desperate => NPC.life <= NPC.lifeMax * DesperateThreshold;

        // Король полностью в толще грунта: не рисуется, не бьётся и не бьёт.
        // Единая точка правды — её же спрашивает PreDraw в King_crab.Legs.cs
        private bool BurrowHidden =>
            (State == CrabState.Burrow && SubState >= BurrowSubTravel && SubState < BurrowSubErupt)
            || (State == CrabState.CourtDuel && SubState >= 1f && SubState < 2f)
            || (State == CrabState.Intro && SubState < IntroSubErupt)
            || SandHidden;

        // Король идёт сквозь тайлы: подкоп, гвардия, свита, спуск сквозь настил.
        // В этот момент нельзя входить ни в ярость, ни в кат-сцену смены фазы: обе возвращают
        // столкновения с тайлами, а вернуть их туше, сидящей в толще грунта, — значит замуровать
        // её там. Оба решения принимает сервер, поэтому серверного noTileCollide достаточно
        private bool PassingThroughTiles => NPC.noTileCollide && !_swimming; // в воде блоки насквозь, но это не «под землёй»

        // ТОЛЬКО ДЛЯ ОТРИСОВКИ. Ваниль рисует NPC поверх тайлов, поэтому на стадии провала
        // голова и клешни просвечивали сквозь грунт: туша уже под землёй, а видна целиком.
        // Прячем её, как только панцирь ушёл под кромку ямы, — сам нырок при этом виден.
        //
        // В боевую логику это НЕ заходит (там остаётся BurrowHidden): _burrowSurfaceY —
        // локальная косметика, по сети не шлётся, и решать по ней, можно ли бить босса,
        // означало бы разъехаться между сервером и клиентами.
        private bool BurrowBuried
        {
            get
            {
                if (BurrowHidden)
                    return true;
                bool sinking = (State == CrabState.Burrow && SubState == BurrowSubSink)
                    || (State == CrabState.CourtDuel && SubState == CourtSubSink)
                    || SandSubmerged // подземный залп: выныривает и ныряет на виду
                    || _victorySinking;
                if (!sinking || _burrowSurfaceY <= 0f)
                    return false;
                // Туша скрылась целиком: верх панциря (с короной и клешнями) ушёл за кромку.
                // Всё, что ниже кромки, срезает GroundClipLine — голова из грунта не торчит
                return NPC.Center.Y - BurrowHideMargin > _burrowSurfaceY;
            }
        }

        // Настроение и окна уязвимости — читаются анимацией и Vfx, шлются через SendExtraAI
        private int _rageTimer;
        private int _sulkTimer;
        private int _crownCareTimer;
        private int _vulnerableTimer;
        private bool _proudPose;

        private int _dropThrough; // тиков осталось игнорировать тайлы, проваливаясь сквозь настил

        // Кромка ямы, в которую король проваливается: чистая косметика, по сети не шлём —
        // момент нырка синхронизирован через SubState, так что клиенты возьмут её сами
        private float _burrowSurfaceY;

        // Чисто серверная кухня выбора атак.
        // «Мешок»: за цикл каждая атака фазы выпадает не больше одного раза, затем мешок
        // наполняется заново. Рандом решает только порядок: трёх залпов подряд и слэма,
        // которого не было минуту, больше не бывает
        private readonly List<CrabState> _attackBag = new();
        private bool _attackBagPhase2; // для какой фазы собран мешок
        private bool _phase2Announced; // кат-сцена смены фазы уже отыграна — второй раз не входим
        private CrabState _lastAttack = CrabState.Scuttle;
        private bool _attackConnected; // атака достала игрока — иначе «недовольство»

        #region Загрузка

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = 1; // тело рисуем сами в PreDraw, кадров нет
            NPCID.Sets.MPAllowedEnemies[Type] = true;
            NPCID.Sets.BossBestiaryPriority.Add(Type);
            // Ваниль не рисует NPC дальше 800 px за краем экрана, а купол, зоны и маяк «Последнего
            // прилива» рисует король — и они пропадали, когда игрок убегал к дальнему куполу.
            // Тушу далеко за экраном PreDraw пропускает сам (BodyNearScreen)
            NPCID.Sets.MustAlwaysDraw[Type] = true;

            NPCID.Sets.SpecificDebuffImmunity[Type][BuffID.Confused] = true;
            NPCID.Sets.SpecificDebuffImmunity[Type][BuffID.Poisoned] = true;
            NPCID.Sets.SpecificDebuffImmunity[Type][BuffID.Venom] = true;
        }

        public override void SetDefaults()
        {
            NPC.width = 260;
            NPC.height = 200;
            NPC.damage = ContactDamage;
            NPC.defense = Defense;
            NPC.lifeMax = LifeMax;
            NPC.knockBackResist = 0f;
            NPC.aiStyle = -1;       // весь ИИ свой
            NPC.noGravity = true;   // гравитацию считаем сами: прыжок и подкоп ей не подчиняются
            NPC.noTileCollide = false;
            NPC.boss = true;
            NPC.npcSlots = 10f;
            NPC.HitSound = CrabSounds.KingHit;
            NPC.DeathSound = SoundID.NPCDeath1;
            NPC.value = Item.buyPrice(gold: 5);
            if (!Main.dedServ)
                Music = KingCrabMusic.Slot;
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(new IBestiaryInfoElement[]
            {
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Ocean,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.King_crab.Bestiary"),
            });
        }

        public override void ModifyNPCLoot(NPCLoot npcLoot)
        {
            // Ключ Врат — во всех режимах, вне мешка, каждому игроку свой. Ложится не в хитбокс, а туда,
            // куда его выплюнул король в сцене смерти (King_crab.KeySpit.cs), и без подскока
            npcLoot.Add(new DropPerPlayerRule(ModContent.ItemType<GateKey>(),
                npc => (npc.ModNPC as King_crab)?.KeyLandPoint,
                (npc, item) =>
                {
                    // Свечение в фазе ключа, нарисованного сценой: подмены не видно
                    if (item.ModItem is GateKey key)
                        key.GlowSeed = npc.whoAmI;
                }));

            // Реликвия — в Master с самого босса, как у ванильных (не из мешка)
            npcLoot.Add(ItemDropRule.MasterModeCommonDrop(ModContent.ItemType<Items.Placeables.KingCrabRelic>()));

            // Expert и Master — мешок, каждому игроку свой: оружие (1 из 3), клешни, маска, трофей
            // (KingCrabBag.ModifyItemLoot). Classic — мешка нет, всё это падает напрямую
            npcLoot.Add(ItemDropRule.BossBag(ModContent.ItemType<KingCrabBag>()));
            LeadingConditionRule classicOnly = new(new Conditions.NotExpert());
            classicOnly.OnSuccess(ItemDropRule.OneFromOptionsNotScalingWithLuck(1, WeaponDrops()));
            classicOnly.OnSuccess(ItemDropRule.Common(ModContent.ItemType<RoyalChitin>(), 1, RoyalChitinDropMin, RoyalChitinDropMax));
            classicOnly.OnSuccess(ItemDropRule.Common(ModContent.ItemType<Items.Armor.KingCrabMask>(), MaskDropChance));
            classicOnly.OnSuccess(ItemDropRule.Common(ModContent.ItemType<Items.Placeables.KingCrabTrophy>(), TrophyDropChance));
            npcLoot.Add(classicOnly);
        }

        public override void OnKill()
        {
            if (!DownedBossSystem.downedKingCrab)
            {
                DownedBossSystem.downedKingCrab = true;
                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.WorldData);
            }
        }

        #endregion

        #region Главный тик

        public override void AI()
        {
            _stoppedByGround = !NPC.noTileCollide && NPC.velocity.Y == 0f && NPC.oldVelocity.Y > 0f;
            Sync.Tick(); // King_crab.Net.cs: стадия, которую прислал сервер
            ConductSong(); // King_crab.Song.cs
            if (!AcquireTarget())
                return;

            UpdateMoodTimers();
            UpdateStats();
            UpdateSwimming(); // King_crab.Swim.cs

            Player target = Main.player[NPC.target];
            if (InCrownWar)
                CrownWarTick(ref target); // King_crab.CrownWar.cs: может сменить и цель, и стейт

            // Отладка: король стоит в позе (лаборатория рига, /soacrab pose — только dev-сборка)
            bool posing = false;
            DevHoldPose(target, ref posing);
            if (posing)
            {
                AdvanceTimer();
                return;
            }

            // Кат-сцена смены фазы перебивает всё: пока она идёт, бой на паузе.
            // Решает только сервер — иначе клиенты войдут в стейт на своём тике и разъедутся.
            // Сквозь грунт кат-сцену не начинаем: дождёмся, пока король выберется наружу
            // Ждём конца текущей атаки: раньше переход обрывал её на ходу и гасил скорость —
            // рывок вставал как вкопанный
            if (Main.netMode != NetmodeID.MultiplayerClient && Phase2 && !_phase2Announced
                && State is CrabState.Scuttle or CrabState.Stagger && !PassingThroughTiles && AwaitBar(war: false))
                BeginPhase2Transition();

            // Финал — борьба за корону: один раз, между атаками
            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                if (FinaleReady && (!SongCalled || _songWar)) // не раньше свиты, если та уже назначена
                {
                    if (AwaitBar(war: true))
                        BeginCrownWar();
                }
                else
                    UpdateFinaleWait();
            }

            // В кат-сценах владения не сторожатся: появление ещё и задаёт, где «дом» короля
            if (State != CrabState.Phase2Transition && State != CrabState.Intro && !IntroGuarded && !InCrownWar && !SongCalled)
                UpdateTerritoryWatch(target); // сторож владений: может перебить обычный AI яростью

            if (Sync.Awaiting)
                AwaitMotion(); // клиент доиграл стадию и ждёт, что назовёт сервер
            else
                RunStage(target);
            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                TickAscentCooldown();
                TickGripSnapAge();
            }

            // Ступенька по ходу — шагом вверх. Раньше и один блок останавливал рывок
            // как «удар о стену», а ходьба упиралась и подпрыгивала
            float step = SoAPhysics.TryStepUp(NPC, MaxStepUp);
            if (step > 0f && !Main.dedServ)
                _stepVisualLift += step;

            if (!Sync.Awaiting)
                ClawStrikeTick(); // рывок и выпад ранят клешнёй, а не тушей

            AdvanceTimer();
        }

        private void RunStage(Player target)
        {
            switch (State)
            {
                case CrabState.Scuttle: AIScuttle(target); break;
                case CrabState.ClawSlam: AIClawSlam(); break;
                case CrabState.ClawSweep: AIClawSweep(target); break;
                case CrabState.BubbleVolley: AIBubbleVolley(target); break;
                case CrabState.JumpCrush: AIJumpCrush(target); break;
                case CrabState.TideCall: AITideCall(target); break;
                case CrabState.Burrow: AIBurrow(target); break;
                case CrabState.CrushingGrip: AICrushingGrip(target); break;
                case CrabState.TsunamiClap: AITsunamiClap(); break;
                case CrabState.RoyalRoar: AIRoyalRoar(target); break;
                case CrabState.OceanRage: AIOceanRage(target); break;
                case CrabState.Dying: AIDying(target); break;
                case CrabState.Phase2Transition: AIPhase2Transition(target); break;
                case CrabState.CourtDuel: AICourtDuel(target); break;
                case CrabState.Intro: AIIntro(target); break;
                case CrabState.Stagger: AIStagger(); break;
                case CrabState.SandVolley: AISandVolley(target); break;
                case CrabState.RoyalAscent: AIRoyalAscent(target); break;
                case CrabState.CrownCall: AICrownCall(target); break;
                case CrabState.CrownDon: AICrownDon(); break;
                case CrabState.CrownTaken: AICrownTaken(); break;
                case CrabState.CrownSnatch: AICrownSnatch(target); break;
                case CrabState.CrownSwipes: AICrownSwipes(target); break;
                case CrabState.CrownPounce: AICrownPounce(target); break;
            }
        }

        // Цель и деспаун. Возвращает false, если крабу больше не с кем драться
        private bool AcquireTarget()
        {
            bool lostTarget = NPC.target < 0 || NPC.target == Main.maxPlayers
                              || Main.player[NPC.target].dead || !Main.player[NPC.target].active;
            if (lostTarget)
                NPC.TargetClosest(false);

            Player target = Main.player[NPC.target];
            if (!target.active || target.dead)
            {
                // Сцена смерти доигрывается и без живого игрока: взгляд ей не нужен
                if (State == CrabState.Dying)
                    return true;
                VictoryTick();
                return false;
            }
            if (_victorySinking)
            {
                // Кто-то ожил, пока он закапывался: бой идёт дальше, а без этого он провалился бы сквозь мир
                _victorySinking = false;
                if (_burrowSurfaceY > 0f && NPC.Bottom.Y > _burrowSurfaceY)
                {
                    NPC.Bottom = new Vector2(NPC.Center.X, _burrowSurfaceY);
                    TriggerBurrowBurst(NPC.Bottom, 170f, 95f, 32f);
                }
                if (!_swimming)
                    NPC.noTileCollide = false;
                NPC.velocity = Vector2.Zero;
                NPC.netUpdate = true;
            }
            _victoryTicks = 0;
            return true;
        }

        // ПОБЕДА КОРОЛЯ: раньше туша сразу проваливалась сквозь мир. Теперь — миг торжества:
        // стоит в полный рост, ревёт, щёлкает клешнями, и только потом закапывается и уходит.
        // Считается на каждой машине из одного и того же факта (цель мертва), по сети не шлётся
        private const int VictoryStandTicks = 100;
        private const int VictoryRoarTick = 14;
        private int _victoryTicks;
        private bool _victorySinking; // закапывается после торжества (из воды — сразу): кромка ямы уже выбрана
        private bool InVictory => _victoryTicks > 0;
        private bool VictoryStanding => InVictory && _victoryTicks < VictoryStandTicks;

        private void VictoryTick()
        {
            _victoryTicks++;
            NPC.damage = 0;
            NPC.dontTakeDamage = true;

            // Бой за корону кончился его победой: корона долетает и ложится, а не висит в воздухе
            if (InCrownWar)
            {
                if (_warOwner >= 0 && Main.netMode != NetmodeID.MultiplayerClient)
                    LoosenCrown(WarHeadPoint(Main.player[_warOwner]), new Vector2(0f, -4f), -1, 0);
                if (_warOwner == CrownLoose)
                    FlyWarCrown();
            }
            // Струя взлёта опадает и без самой атаки
            if (!Main.dedServ && _ascentJetAge >= 0)
            {
                if (_ascentJetFadeFrom < 0)
                    _ascentJetFadeFrom = _ascentJetAge;
                AscentJetTick();
            }

            // В полёте (взлёт, вылет из песка) он не под землёй: пусть приземлится и торжествует
            if (VictoryStanding && PassingThroughTiles && !BurrowHidden && !SandSubmerged
                && !Collision.SolidCollision(NPC.position, NPC.width, NPC.height))
                NPC.noTileCollide = false;

            // Из-под земли и из воды — сразу вниз: стоять там не на чем
            if (VictoryStanding && !PassingThroughTiles && !_swimming)
            {
                // Часы позы ждут приземления: иначе ревел бы и закапывался в воздухе
                if (_victoryTicks == VictoryRoarTick - 1 && !Landed())
                    _victoryTicks--;
                ApplyGravity();
                Brake();
                if (_victoryTicks == VictoryRoarTick && !Main.dedServ)
                {
                    SoundEngine.PlaySound(CrabSounds.KingRoar, NPC.Center);
                    PlayClip("roar_release", once: true);
                    TriggerImpactRing(NPC.Center, 380f, 30f, 0.8f);
                }
                if (_victoryTicks == VictoryStandTicks - 1 && !Main.dedServ)
                {
                    SoundEngine.PlaySound(CrabSounds.KingBurrow, NPC.Center);
                    TriggerBurrowBurst(NPC.Bottom, 170f, 95f, 32f);
                }
                return;
            }

            // Закапывается и растворяется
            if (!_victorySinking && !PassingThroughTiles) // до noTileCollide: PassingThroughTiles его читает
            {
                _victorySinking = true;
                // Кромка — под ногами, а в воде — дно под ним: прошлая яма могла быть на другой высоте
                float edge = _swimming ? FindGroundY(NPC.Center.X, NPC.Bottom.Y - 8f, 2400f, false) : NPC.Bottom.Y;
                _burrowSurfaceY = float.IsNaN(edge) ? 0f : edge;
            }
            NPC.noTileCollide = true;
            NPC.velocity.X *= 0.8f;
            NPC.velocity.Y = Math.Min(NPC.velocity.Y + 0.4f, 8f);
            // Песок летит с кромки ямы, а не оттуда, куда уже ушла туша
            float rim = _victorySinking && _burrowSurfaceY > 0f ? _burrowSurfaceY : NPC.Bottom.Y;
            if (!Main.dedServ && Main.GameUpdateCount % 4 == 0 && !BurrowBuried && NPC.Bottom.Y >= rim)
                SpawnSandBurst(new Vector2(NPC.Center.X - 80f, rim - 6f), 160, 10, 5, 3f, 1f, 5f);
            NPC.EncourageDespawn(30);
        }

        // Имя ещё на экране, игроки замерли: король стоит, неуязвим и не ранит. Считается на каждой
        // машине от конца появления, по сети не шлётся
        private int _introGuard;
        private bool IntroGuarded => _introGuard > 0;

        private void UpdateStats()
        {
            if (State == CrabState.Intro)
                _introGuard = BossIntro.LengthTicks(IntroShort);
            else if (_introGuard > 0)
                _introGuard--;

            NPC.defense = Phase2 ? DefensePhase2 : Defense;

            // Контактный урон зависит от стадии: разгон и приземление больнее обычной ходьбы.
            // Через ScaledByStrength: ваниль умножает урон на сложность один раз в SetDefaults,
            // а сырая константа каждый тик стирала множитель — в Expert туша била как в Normal
            NPC.damage = NPC.GetAttackDamage_ScaledByStrength(State switch
            {
                CrabState.JumpCrush when SubState >= 1f => JumpContactDamage,
                CrabState.ClawSweep when SubState >= 1f => ClawSweepContactDamage,
                CrabState.CrushingGrip when SubState >= 1f => GripContactDamage,
                CrabState.RoyalAscent when SubState == AscentSubLaunch => AscentContactDamage, // ракетой сквозь игрока
                CrabState.RoyalAscent when SubState == AscentSubFall => JumpContactDamage,
                // Выглянувший из песка — окно для удара, а не ловушка: касание не ранит
                CrabState.SandVolley when SubState < SandSubErupt => 0,
                // В ярости туша не ранит вообще: король не убивает нарушителя, а выдворяет его.
                // Единственный урон состояния — бросок (см. RageThrowDamage), а толчок при
                // касании считает RageContactCheck: ваниль пропускает NPC с damage <= 0
                CrabState.OceanRage => 0,
                CrabState.Stagger => 0, // оглушённый не наказывает за то, что к нему подошли
                CrabState.CrownCall or CrabState.CrownDon or CrabState.CrownTaken => 0,
                CrabState.CrownSnatch or CrabState.CrownSwipes or CrabState.CrownPounce => 0, // ранит клешня (ClawStrikeTick)
                CrabState.Scuttle when WarBodyHarmless => 0, // борьба за корону (King_crab.CrownWar.cs)
                _ => ContactDamage,
            });

            // Под толщей грунта король недосягаем и не бьёт контактом. Присед и провал —
            // ещё на поверхности: это телеграф, и бить по нему можно
            // В ярости король неуязвим: пока нарушитель не в воде, бить его бесполезно —
            // об этом игроку говорит сама аура
            bool cutscene = State == CrabState.Phase2Transition || State == CrabState.Intro || IntroGuarded;
            NPC.dontTakeDamage = State == CrabState.Dying || BurrowHidden || InOceanRage || cutscene
                || State is CrabState.CrownCall or CrabState.CrownTaken;
            if (BurrowHidden || cutscene)
                NPC.damage = 0; // в кат-сцене туша не бьёт: игрок не должен умирать от статиста
        }

        private void UpdateMoodTimers()
        {
            if (_rageTimer > 0) _rageTimer--;
            if (_sulkTimer > 0) _sulkTimer--;
            if (_crownCareTimer > 0) _crownCareTimer--;
            if (_vulnerableTimer > 0) _vulnerableTimer--;

            // «Гордая поза» — только когда стоит без дела и игрок далеко
            Player target = Main.player[NPC.target];
            _proudPose = State == CrabState.Scuttle
                         && _sulkTimer <= 0 && _crownCareTimer <= 0
                         && Math.Abs(NPC.velocity.X) < 0.5f
                         && NPC.Distance(target.Center) > ProudDistance;
        }

        #endregion

        #region Базовое поведение

        private void AIScuttle(Player target)
        {
            if (InCrownWar)
            {
                AIWarScuttle(target);
                return;
            }
            if (_swimming)
            {
                // На пороге финала — к берегу: борьба за корону начинается только на суше
                if (FinalePending)
                    SwimToShore();
                else
                    SwimToward(target.Center, target.Bottom.Y);
            }
            else if (IntroGuarded)
            {
                ApplyGravity();
                Brake();
            }
            else
            {
                TryDropToTarget(target.Center.X, target.Bottom.Y); // игрок ниже — спускаемся, а не топчемся сверху
                ApplyGravity();
                WalkToward(target.Center.X, MaxWalkSpeed());
            }
            FaceTarget(target);

            if (Timer > 0f)
                return;

            // Атаку выбирает только сервер — иначе клиенты разъедутся на своём rand
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            // Плывёт к берегу на финал — по пути не отвлекается
            if (_swimming && FinalePending)
                return;

            ChooseAttack(target);
        }

        private void ChooseAttack(Player target)
        {
            float dist = NPC.Distance(target.Center);

            // Первый удар после появления — читаемый: игрок ещё только осматривается
            if (_openingAttack)
            {
                _openingAttack = false;
                StartAttack(dist < MeleeRange ? CrabState.ClawSlam : CrabState.BubbleVolley);
                return;
            }

            // Продолжение связки, решённое на выходе из прошлой атаки
            if (TryTakeQueuedCombo(dist, out CrabState combo))
            {
                StartAttack(combo);
                return;
            }

            // Игрок наверху — подземный залп (и взлёт в Expert) вне очереди (King_crab.SandVolley.cs)
            if (TryHighGroundAttack(dist))
                return;

            // Первый круг фазы 2: новые атаки по одной (King_crab.Teaching.cs)
            if (TryPickLesson(dist, out CrabState lesson))
            {
                StartAttack(lesson);
                return;
            }



            // Новая фаза — новый цикл: мешок фазы 1 не должен откладывать атаки фазы 2
            if (_attackBagPhase2 != Phase2)
            {
                _attackBag.Clear();
                _attackBagPhase2 = Phase2;
            }
            if (_attackBag.Count == 0)
                RefillAttackBag();

            Span<CrabState> ready = stackalloc CrabState[Phase1Attacks.Length + Phase2Attacks.Length];
            int count = CollectReadyAttacks(dist, ready, _lastAttack);

            // Всё, что осталось в мешке, сейчас не подходит по дистанции или условию — цикл окончен
            if (count == 0)
            {
                RefillAttackBag();
                count = CollectReadyAttacks(dist, ready, _lastAttack);
            }

            // Подходит только повтор предыдущей атаки — лучше повтор, чем стоять
            if (count == 0)
                count = CollectReadyAttacks(dist, ready, CrabState.Scuttle);

            StartAttack(count > 0 ? ready[Main.rand.Next(count)] : CrabState.BubbleVolley);
        }

        private void StartAttack(CrabState next)
        {
            _attackSerial = _attackSerial % 250 + 1; // 1..250: ноль — «касание туши, текущая атака»
            MarkLesson(next);
            _attackBag.Remove(next); // и продолжение связки засчитывается в цикл мешка
            _lastAttack = next;
            _attackConnected = false;
            EnterState(next, AttackDuration(next));

            // Брешь в приливной стене выбираем сразу: её надо успеть подсветить телеграфом
            if (next == CrabState.TideCall)
                StateData = PickTideGap();
            if (next == CrabState.Burrow)
                _burrowFeintUsed = _burrowSkipClaws = false;
            if (next == CrabState.SandVolley)
                StartSandVolley();
            if (next == CrabState.RoyalAscent)
                StartRoyalAscent(Main.player[NPC.target]);
        }

        // Добивает мешок атаками текущей фазы. То, что в прошлом цикле так и не подошло
        // по дистанции, уже лежит в мешке и второй раз не добавляется
        private void RefillAttackBag()
        {
            AddMissingAttacks(Phase1Attacks);
            if (Phase2)
                AddMissingAttacks(Phase2Attacks);
        }

        private void AddMissingAttacks(CrabState[] attacks)
        {
            foreach (CrabState attack in attacks)
            {
                if (!_attackBag.Contains(attack))
                    _attackBag.Add(attack);
            }
        }

        private int CollectReadyAttacks(float dist, Span<CrabState> ready, CrabState skip)
        {
            int count = 0;
            foreach (CrabState attack in _attackBag)
            {
                if (attack != skip && AttackReady(attack, dist))
                    ready[count++] = attack;
            }
            return count;
        }

        // Условия атак: дистанция до цели и то, что атаке нужно для смысла.
        // В воде — только то, что там имеет смысл (King_crab.Swim.cs)
        private bool AttackReady(CrabState attack, float dist)
            => (!_swimming || IsSwimAttack(attack)) && AttackReadyByDistance(attack, dist);

        private bool AttackReadyByDistance(CrabState attack, float dist) => attack switch
        {
            CrabState.ClawSlam => dist < MeleeRange,
            CrabState.ClawSweep => dist < SweepRange,
            CrabState.Burrow => dist > MeleeRange,
            CrabState.CrushingGrip => dist < MeleeRange * 1.6f,
            CrabState.RoyalRoar => CountBubbles() >= RoarMinBubbles,
            CrabState.SandVolley => SandVolleyReady(dist),
            CrabState.RoyalAscent => RoyalAscentReady(),
            _ => true,
        };

        private float AttackDuration(CrabState attack) => attack switch
        {
            CrabState.ClawSlam => ClawWindupTicks,
            CrabState.ClawSweep => ClawSweepWindupTicks,
            CrabState.BubbleVolley => VolleyTicks,
            CrabState.JumpCrush => JumpCrouchTicks,
            CrabState.TideCall => TideTelegraphTicks,
            CrabState.Burrow => BurrowPrepTicks,
            CrabState.CrushingGrip => GripWindupTicks,
            CrabState.TsunamiClap => TsunamiWindupTicks,
            CrabState.RoyalRoar => RoarWindupTicks,
            CrabState.SandVolley => BurrowPrepTicks,
            CrabState.RoyalAscent => AscentCrouchTicks,
            CrabState.CrownSnatch => SnatchWindupTicks,
            CrabState.CrownSwipes => SwipesTicks,
            CrabState.CrownPounce => JumpCrouchTicks,
            _ => PauseBetweenAttacks(),
        };

        // Возврат в стойку: промах отзывается «недовольством» (реф).
        // На низком здоровье вместо паузы — короткий вдох и продолжение связки.
        // Промах ТЯЖЁЛОЙ атакой — оглушение вместо связки: это и есть окно наказания
        private void ReturnToScuttle(bool heavyAttack = false)
        {
            // Попал король или промахнулся, знает только сервер: раньше клиент решал сам, считал
            // каждую атаку промахом и ронял короля в оглушение, которого не было
            if (Sync.AwaitServer())
                return;

            if (heavyAttack && !_attackConnected)
            {
                _queuedCombo = CrabState.Scuttle;
                _comboLength = 0;
                int stagger = StaggerDuration();
                if (InCrownWar && _warOwner >= 0)
                    stagger = Math.Min(stagger, WarChaseStagger);
                _vulnerableTimer = Math.Max(_vulnerableTimer, stagger + 30); // ShellCrack на всё оглушение
                EnterState(CrabState.Stagger, stagger);
                return;
            }

            bool combo = TryQueueCombo(State);
            if (!_attackConnected && !combo)
                _sulkTimer = SulkTicks;
            if (heavyAttack)
                _vulnerableTimer = ShellCrackTicks; // окно ShellCrack: 1.5x урона — живёт и во время связки

            EnterState(CrabState.Scuttle, combo ? ComboGapTicks : PauseBetweenAttacks());
        }

        private void EnterState(CrabState state, float duration, float subState = 0f)
        {
            if (Sync.Intercept(decision: true))
                return;

            // Темп атаки фиксируется на входе: HP меняется посреди замаха, а клип и Timer
            // должны идти одной скоростью до конца атаки
            _actionTempo = IsTempoState(state) ? TempoForHealth() : 1f;
            // Ярость, кат-сцена и прочие стейты вне атак обрывают связку
            if (state != CrabState.Scuttle && !IsTempoState(state))
                _queuedCombo = CrabState.Scuttle;

            State = state;
            Timer = duration;
            SubState = subState;
            StateData = 0f;
            // Спуск сквозь настил отменяется любой сменой стейта: иначе его окно доживёт до
            // подкопа и вернёт столкновения с тайлами посреди подземного хода.
            // Столкновения при этом возвращаем сразу: раньше атака, выбранная посреди спуска,
            // оставляла noTileCollide включённым, ApplyGravity на нём выходит сразу — и король
            // уходил сквозь мир с той скоростью, с которой падал
            if (_dropThrough > 0)
                NPC.noTileCollide = false;
            _dropThrough = 0;
            Sync.Changed();
            OnStageEntered();
        }

        // Смена стадии внутри атаки — без сброса StateData, он часто нужен насквозь
        private void EnterSubState(float subState, float duration)
        {
            if (Sync.Intercept(decision: false))
                return;
            SubState = subState;
            Timer = duration;
            Sync.Changed();
            OnStageEntered();
        }

        #endregion

        #region Атаки: клешни

        // CLAW SLAM: замах над головой → удар в землю, шоквейв в обе стороны
        private void AIClawSlam()
        {
            ApplyGravity();
            Brake();

            if (SubState == 0f)
            {
                if (Timer <= 1f)
                {
                    SlamImpact();
                    EnterSubState(1f, ClawRecoverTicks);
                }
                return;
            }

            if (Timer <= 0f)
                ReturnToScuttle(heavyAttack: true);
        }

        // Точка удара клешнёй — её же показывает растущая тень телеграфа (DrawSlamTelegraph)
        private Vector2 SlamImpactPoint() => NPC.Bottom + new Vector2(NPC.spriteDirection * 90f, 0f);

        private void SlamImpact()
        {
            Vector2 impact = SlamImpactPoint();
            SoundEngine.PlaySound(CrabSounds.KingSlam, NPC.Center);
            // Вся косметика удара приходит с метки slam_strike: она попадает ровно в кадр касания,
            // а этот метод зовётся боевым Timer'ом. Два удара подряд читались бы одним размазанным

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            for (int side = -1; side <= 1; side += 2)
            {
                Projectile.NewProjectile(NPC.GetSource_FromAI(), impact,
                    new Vector2(side * 7f, 0f), ModContent.ProjectileType<KingCrabShockwave>(),
                    ProjDamage(ShockwaveDamage), 4f, Main.myPlayer, 0f, 0f, AttackTag);
            }
        }

        // CLAW SWEEP: замах → рывок клешнёй в сторону, за собой оставляет волну
        private void AIClawSweep(Player target)
        {
            ApplyGravity();

            if (SubState == 0f)
            {
                Brake();
                StrikeWindupFacing(target, ClawSweepWindupTicks); // доворот до фиксации (King_crab.Strikes.cs)
                if (Timer <= 0f)
                {
                    NPC.velocity.X = NPC.spriteDirection * SweepDashSpeed * SweepDashTempo; // одна скорость на весь бой, дистанция та же
                    SoundEngine.PlaySound(CrabSounds.KingClawSwing, NPC.Center);
                    EnterSubState(1f, ClawSweepDashTicks);

                    if (Main.netMode != NetmodeID.MultiplayerClient)
                    {
                        // ai[1] — сколько тиков вал идёт: за рывком он гаснет, а не катится через весь мир
                        Projectile.NewProjectile(NPC.GetSource_FromAI(), NPC.Bottom,
                            new Vector2(NPC.spriteDirection * 8f, 0f), ModContent.ProjectileType<KingCrabWave>(),
                            ProjDamage(TsunamiWaveDamage), 5f, Main.myPlayer, 0f, SweepWaveTravelTicks, AttackTag);
                    }
                }
                return;
            }

            // Рывок: тормозим об стену, иначе едем до конца стадии.
            // Удар о стену раньше был вообще не озвучен — а это столкновение туши на 13 px/тик
            if (NPC.collideX)
            {
                if (Math.Abs(NPC.velocity.X) > 4f)
                    SweepWallImpact();
                NPC.velocity.X = 0f;
            }

            PloughGround();
            // Фоновый гул, а не удар: тише и реже — трясущийся кадр мешает прыгать через клешню
            if (EveryTicks(4))
                ScreenRumble(1f);

            if (Timer <= 0f)
            {
                Brake();
                ReturnToScuttle(heavyAttack: true);
            }
        }

        // Врезался клешнёй в стену на полном ходу: отдача, каскад камней, тяжёлый удар камеры
        private void SweepWallImpact()
        {
            Vector2 at = NPC.Center + new Vector2(NPC.spriteDirection * NPC.width * 0.5f, 0f);
            Feel(Tier.Heavy, new Vector2(-NPC.spriteDirection, 0f));
            _clawShake = ClawShakeTicks;
            TriggerImpactRing(at, 300f, 26f, 0.4f);
            SandImpact(at, Tier.Heavy, -NPC.spriteDirection); // отлетает назад, от стены
            ChitinImpact(at, Tier.Medium);
            ImpactLight(at, ImpactLightColor, 1.8f);
            ShockBody(new Vector2(-NPC.spriteDirection * 8f, 0f), 2f);
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = 0.1f }, at);
        }

        // CRUSHING GRIP: изготовка → выпад с захлопом клешни
        private void AICrushingGrip(Player target)
        {
            ApplyGravity();

            // Хват, удар об землю, вырывание (King_crab.Grip.cs)
            if (SubState >= GripSubHold)
            {
                AIGripCatch();
                return;
            }

            if (SubState == 0f)
            {
                Brake();
                // В воде цель — сам игрок в момент выпада, на суше — точка фиксации
                if (_swimming)
                    FaceTarget(target);
                else
                    StrikeWindupFacing(target, GripWindupTicks);
                if (Timer <= 0f)
                {
                    // Пинцер щёлкает туда, где игрок стоял в момент фиксации (King_crab.Strikes.cs)
                    NPC.velocity.X = GripLungeVelocityX();
                    NPC.velocity.Y = -3f;
                    // В воде выпад идёт прямо к игроку — хоть вверх, хоть вниз
                    if (_swimming)
                        NPC.velocity = (target.Center - NPC.Center).SafeNormalize(new Vector2(NPC.spriteDirection, 0f))
                            * GripLungeSpeed * _actionTempo;
                    SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = -0.2f }, NPC.Center);
                    EnterSubState(1f, GripLungeTicks);
                }
                return;
            }

            if (SubState == 1f)
            {
                if (NPC.collideX)
                    NPC.velocity.X = 0f;
                if (Timer <= 0f)
                {
                    // Щелчок пинцера в конце выпада: звук и искры — на метке grip_snap, кадром раньше
                    EnterSubState(2f, RecoverTicks);
                }
                return;
            }

            Brake();
            if (Timer <= 0f)
                ReturnToScuttle(heavyAttack: true);
        }

        #endregion

        #region Атаки: вода

        // BUBBLE VOLLEY: веер из 6 пузырей; выстрелы на тех же тиках, что щелчки пинцера в клипе
        private void AIBubbleVolley(Player target)
        {
            ApplyGravity();
            Brake();
            FaceTarget(target);
            VolleyChargeFx();

            foreach (float shotTick in VolleyShotTicks)
            {
                if (!TimerPassed(VolleyTicks - shotTick))
                    continue;
                int shot = (int)StateData;
                StateData = shot + 1;
                FireBubble(target, shot);
            }

            if (Timer <= 0f)
                ReturnToScuttle();
        }

        private void FireBubble(Player target, int shot)
        {
            Vector2 muzzle = FacingToWorld(new Vector2(150f, -30f));
            // Нисходящий питч по номеру выстрела: очередь получает «динамику ствола»,
            // шесть одинаковых щелчков скучны по определению
            float pitch = MathHelper.Lerp(0.15f, -0.15f, VolleyShots <= 1 ? 0f : shot / (float)(VolleyShots - 1));
            SoundEngine.PlaySound(CrabSounds.BubbleShot with { Pitch = pitch }, NPC.Center);

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            // Веер разворачивается от края к краю за 6 выстрелов
            float t = VolleyShots <= 1 ? 0.5f : shot / (float)(VolleyShots - 1);
            float spread = MathHelper.Lerp(-VolleySpread, VolleySpread, t);
            Vector2 dir = (target.Center - muzzle).SafeNormalize(new Vector2(NPC.spriteDirection, 0f));
            Vector2 velocity = dir.RotatedBy(spread) * VolleySpeed;

            // В фазе 2 пузыри слегка ведут цель (режим 1 в KingCrabBubble)
            Projectile.NewProjectile(NPC.GetSource_FromAI(), muzzle, velocity,
                ModContent.ProjectileType<KingCrabBubble>(), ProjDamage(BubbleDamage), 2f,
                Main.myPlayer, Phase2 ? 1f : 0f, 0f, AttackTag);
        }

        // TIDE CALL: стена валов идёт через арену, в стене одна брешь
        private void AITideCall(Player target)
        {
            ApplyGravity();
            Brake();
            FaceTarget(target);

            if (EveryTicks(6))
                SpawnWaterColumn(4);

            if (Timer > 0f)
                return;

            SoundEngine.PlaySound(CrabSounds.KingBark, NPC.Center);
            if (!Main.dedServ)
            {
                // Обрушение клешней и плюха тела: раньше король призывал цунами
                // и телепортировался в стойку
                PlayClip("tide_release", once: true);
                Feel(Tier.Heavy, Vector2.UnitY);
                WaterImpact(NPC.Bottom - new Vector2(0f, 10f), Tier.Heavy, -Vector2.UnitY, 0.55f);
                ImpactLight(NPC.Center, TideLightColor, 2.2f, 18);
            }

            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                int dir = Math.Sign(target.Center.X - NPC.Center.X);
                if (dir == 0) dir = NPC.spriteDirection;
                if (IsSecondTideWave)
                    dir = -dir; // второй вал идёт С ДРУГОЙ стороны — это читается как замысел

                float startX = NPC.Center.X - dir * TideWallStartDist;
                float baseY = NPC.Bottom.Y;
                int gap = TideGapIndex();                          // брешь — единственный проход

                bool InGap(int i) => i >= gap && i < gap + TideGapWidth;
                for (int i = 0; i < TideWallCount; i++)
                {
                    if (InGap(i))
                        continue;

                    // Верхние валы отстают от нижних: передний край стены наклонён назад
                    // (KingCrabWave.WallLag). Номер вала и соседство с брешью — в ai[0]:
                    // и место бреши: по ним верхний вал рисует волну целиком
                    Vector2 pos = new Vector2(startX - dir * i * KingCrabWave.WallLag, baseY - i * TideWallSpacing);
                    Projectile.NewProjectile(NPC.GetSource_FromAI(), pos,
                        new Vector2(dir * TideWallSpeed, 0f), ModContent.ProjectileType<KingCrabWave>(),
                        ProjDamage(TideWaveDamage), 6f, Main.myPlayer,
                        KingCrabWave.WallCode(i, i == TideWallCount - 1 || InGap(i + 1), i > 0 && InGap(i - 1), gap),
                        TideWallTravelTicks, AttackTag);
                }
            }

            // В агонии прилив идёт двойной волной (реф: Desperate — двойные Tide Call).
            // Флаг второго вала живёт в десятках StateData, брешь — в единицах.
            if (Desperate && !IsSecondTideWave)
            {
                if (Sync.Intercept(decision: false))
                    return;
                StateData += TideWaveFlagStep;
                Timer = TideReleaseTicks;
                Sync.Changed();
                return;
            }

            ReturnToScuttle();
        }

        // Брешь выбирается НА ВХОДЕ в стейт (см. ChooseAttack) и живёт в StateData, чтобы
        // клиенты могли зажечь столб света в этом месте заранее — раньше проход выбирался
        // только в момент спавна валов, и предупредить о нём было нечем.
        private const float TideWaveFlagStep = 10f;  // единицы StateData — брешь, десятки — номер вала

        // Брешь — только там, куда игрок без крыльев достаёт. Ноги игрока должны оказаться в окне
        // [62g − 34; 62g + 54] px над грунтом: g = 0 — стоять, 1–2 — прыжок. Раньше брешь падала
        // на любую из 7 высот (g ≥ 3 — только двойной прыжок или крылья), а в агонии сужалась до
        // одного вала: окно 26 px, а при g = 0 не проходилось вовсе (низ вала на 34 px, рост 42).
        // В агонии на земле не отсидеться: вторая стена идёт навстречу, нужен прыжок
        internal const int TideGapWidth = 2;
        private const int TideGapMaxReachable = 2;

        // Стена проходит всю арену, а не гаснет в 800 px за королём: от неё больше не убегают,
        // решение одно — брешь
        private const int TideWallTravelTicks = (int)((TideWallStartDist + 1700f) / TideWallSpeed);

        private int PickTideGap() => Main.rand.Next(Desperate ? 1 : 0, TideGapMaxReachable + 1);

        private int TideGapIndex() => (int)StateData % (int)TideWaveFlagStep;
        private bool IsSecondTideWave => StateData >= TideWaveFlagStep;

        // TSUNAMI CLAP: хлопок обеими клешнями, две волны расходятся по земле
        private void AITsunamiClap()
        {
            ApplyGravity();
            Brake();

            if (SubState == 0f)
            {
                // Клип бьёт метку clap_release на 47-м тике — совмещаем с ним выпуск волн
                if (TsunamiWindupTicks - Timer >= 47f)
                {
                    ClapRelease();
                    EnterSubState(1f, RecoverTicks);
                }
                return;
            }

            if (Timer <= 0f)
                ReturnToScuttle(heavyAttack: true);
        }

        private void ClapRelease()
        {
            // Вспышка, кольцо и брызги — на метке clap_release
            SoundEngine.PlaySound(CrabSounds.KingClawSwing, NPC.Center);

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            for (int side = -1; side <= 1; side += 2)
            {
                Projectile.NewProjectile(NPC.GetSource_FromAI(), NPC.Bottom,
                    new Vector2(side * 7.5f, 0f), ModContent.ProjectileType<KingCrabWave>(),
                    ProjDamage(TsunamiWaveDamage), 6f, Main.myPlayer, 0f, 0f, AttackTag);
            }
        }

        // ROYAL ROAR: отбрасывает игрока и перенацеливает висящие в воздухе пузыри
        private void AIRoyalRoar(Player target)
        {
            ApplyGravity();
            Brake();
            FaceTarget(target);

            if (Timer > 0f)
                return;

            SoundEngine.PlaySound(CrabSounds.KingRoar, NPC.Center);
            // Выпуск рёва: клип и его метка roar_release (свет, волна, дуги звука, пыль).
            // Раньше клип нигде не запускался, и все эффекты выпуска молчали
            if (!Main.dedServ)
                PlayClip("roar_release", once: true);

            foreach (Player p in Main.ActivePlayers)
            {
                if (p.dead || p.Distance(NPC.Center) > 900f)
                    continue;
                Vector2 away = (p.Center - NPC.Center).SafeNormalize(-Vector2.UnitY);
                ShovePlayer(p, away * RoarPushSpeed + new Vector2(0f, -2f));
            }

            // Пузыри взводятся: замирают, вспыхивают, тянут луч к цели — и только потом летят
            // (KingCrabBubble, режим «взвод»). Раньше все разворачивались мгновенно, без предупреждения
            int bubbleType = ModContent.ProjectileType<KingCrabBubble>();
            foreach (Projectile proj in Main.ActiveProjectiles)
            {
                if (proj.type != bubbleType || !proj.hostile)
                    continue;

                proj.ai[0] = KingCrabBubble.ModeArm;
                proj.ai[1] = 0f;  // таймер взвода
                proj.ai[2] = AttackTag; // теперь это снаряд рёва
                proj.netUpdate = true;
            }

            ReturnToScuttle();
        }

        #endregion

        #region Атаки: перемещение

        // JUMP CRUSH: присед → прыжок → приземление с шоквейвом в обе стороны и кольцом пузырей
        private void AIJumpCrush(Player target)
        {
            if (SubState == 0f)
            {
                ApplyGravity();
                Brake();
                FaceTarget(target);
                if (Timer <= 0f)
                {
                    // Горизонталь — под настоящее время полёта: раньше dx/26 считалось на 26 тиков,
                    // а полёт длится ~66 — король перелетал игрока и подруливанием тянулся назад,
                    // а зона приземления ползла за игроком. Точка посадки на взлёте — в StateData
                    float air = TicksToLand(-JumpLaunchSpeed, target.Bottom.Y - NPC.Bottom.Y);
                    float dx = target.Center.X - NPC.Center.X;
                    NPC.velocity.X = MathHelper.Clamp(dx / air, -JumpArcSpeed, JumpArcSpeed);
                    NPC.velocity.Y = -JumpLaunchSpeed;
                    StateData = NPC.Center.X + NPC.velocity.X * air;
                    SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = -0.3f }, NPC.Center);
                    if (!Main.dedServ)
                    {
                        // Толчок: грунт отдаёт под лапами
                        SandImpact(NPC.Bottom, Tier.Medium, NPC.velocity.X * -0.1f, hot: false);
                    }
                    EnterSubState(1f, 200f); // сверху висит предохранитель по времени
                }
                return;
            }

            ApplyGravity();

            if (SubState == 1f)
            {
                JumpDescentFx();
                // В полёте — только поправка: посадка не дальше JumpSteerReach от точки, показанной
                // на взлёте. От прыжка уходят, выйдя из зоны или пробежав под вершиной
                float goalX = MathHelper.Clamp(target.Center.X, StateData - JumpSteerReach, StateData + JumpSteerReach);
                float left = TicksToLand(NPC.velocity.Y, target.Bottom.Y - NPC.Bottom.Y);
                float wantVx = MathHelper.Clamp((goalX - NPC.Center.X) / Math.Max(left, 8f), -JumpArcSpeed, JumpArcSpeed);
                NPC.velocity.X = MathHelper.Lerp(NPC.velocity.X, wantVx, JumpSteerRate);

                bool landed = Landed();
                if (landed || Timer <= 0f)
                {
                    JumpImpact();
                    EnterSubState(2f, RecoverTicks);
                }
                return;
            }

            Brake();
            if (Timer <= 0f)
                ReturnToScuttle(heavyAttack: true);
        }

        private const float JumpSteerReach = 70f;  // насколько король может поправить посадку в полёте
        private const float JumpSteerRate = 0.08f;

        // Тиков до земли при вертикальной скорости vy и перепаде height (плюс — земля ниже)
        private static float TicksToLand(float vy, float height)
        {
            float disc = vy * vy + 2f * Gravity * Math.Max(height, -vy * vy / (2f * Gravity) + 1f);
            return Math.Max(1f, (-vy + (float)Math.Sqrt(Math.Max(0f, disc))) / Gravity);
        }

        private void JumpImpact()
        {
            NPC.velocity.X = 0f;
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.1f }, NPC.Center);
            // Тряска, кольца и выброс грунта — на метке jump_impact клипа посадки

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            // По одной ударной волне в каждую сторону (было по две) + кольцо пузырей
            for (int side = -1; side <= 1; side += 2)
            {
                Projectile.NewProjectile(NPC.GetSource_FromAI(), NPC.Bottom,
                    new Vector2(side * 7.5f, 0f), ModContent.ProjectileType<KingCrabShockwave>(),
                    ProjDamage(ShockwaveDamage), 4f, Main.myPlayer, 0f, 0f, AttackTag);
            }

            int ringCount = Desperate ? 10 : 8;
            for (int i = 0; i < ringCount; i++)
            {
                Vector2 dir = Vector2.UnitX.RotatedBy(MathHelper.TwoPi * i / ringCount);
                Projectile.NewProjectile(NPC.GetSource_FromAI(), NPC.Center, dir * 5.5f,
                    ModContent.ProjectileType<KingCrabBubble>(), ProjDamage(BubbleDamage), 2f, Main.myPlayer, 0f, 0f, AttackTag);
            }
        }

        // BURROW: присед → провал сквозь грунт → подземный ход к игроку → бугор → выпрыгивание.
        // Никаких телепортов: каждую стадию король проходит своей скоростью, а игроку её
        // показывают пыль на поверхности и нарастающая тряска камеры.
        private void AIBurrow(Player target)
        {
            switch (SubState)
            {
                case BurrowSubPrep: BurrowPrep(target); break;
                case BurrowSubSink: BurrowSink(); break;
                case BurrowSubTravel: BurrowTravel(target); break;
                case BurrowSubClaws: BurrowClaws(target); break;
                case BurrowSubFeint: BurrowFeint(target); break;
                case BurrowSubWarn: BurrowWarn(); break;
                case BurrowSubDash: WaterDash(); break;     // King_crab.WaterDash.cs
                case BurrowSubBreach: WaterBreach(); break;
                default: BurrowErupt(); break;
            }
        }

        // 1. Подготовка: тормозит, приседает (клип jump_crouch), скребёт лапами грунт
        private void BurrowPrep(Player target)
        {
            ApplyGravity();
            Brake();
            FaceTarget(target);

            if (Timer > 0f)
                return;

            BeginSink();
            EnterSubState(BurrowSubSink, BurrowSinkTicks);
        }

        // Нырок: с этого мига грунт ему не помеха, но сам он ещё на виду.
        // Общий для подкопа, «королевской гвардии» и боя свиты — раньше в двух последних
        // король просто исчезал на месте, будто телепортировался под землю
        private void BeginSink()
        {
            NPC.noTileCollide = true;
            NPC.velocity = new Vector2(0f, BurrowSinkSpeed);
            _burrowSurfaceY = NPC.Bottom.Y; // кромка ямы — по ней сыплется земля, пока проваливается

            SoundEngine.PlaySound(CrabSounds.KingBurrow, NPC.Center);
            TriggerBurrowBurst(NPC.Bottom, 170f, 95f, 32f);
            ScreenPunch(2.5f, 12);
            if (!Main.dedServ)
                SoAImpactFx.Dust(NPC.Bottom, 460f, 40f, DustTone(NPC.Bottom), DustShade(NPC.Bottom), 50);
        }

        // 2. Провал: разгоняется вниз и уходит в толщу грунта, осыпая кромку ямы
        private void BurrowSink()
        {
            SinkTick();

            if (Timer > 0f)
                return;

            FinishSink();
            EnterSubState(BurrowSubTravel, BurrowTravelMaxTicks);
        }

        // Тик провала: разгоняется вниз, осыпая кромку ямы
        private void SinkTick()
        {
            NPC.noTileCollide = true;

            // Клиент мог получить синхронизацию уже посреди провала и пропустить тик нырка
            if (_burrowSurfaceY <= 0f)
                _burrowSurfaceY = NPC.Bottom.Y;
            NPC.velocity.X *= 0.8f;
            NPC.velocity.Y = Math.Min(NPC.velocity.Y + BurrowSinkAccel, BurrowSinkSpeedMax);

            // Земля и камни осыпаются по краю ямы, а не там, куда уже провалился корпус
            Vector2 rim = new Vector2(NPC.Center.X - 80f, _burrowSurfaceY - 8f);
            if (EveryTicks(2))
                SpawnSandBurst(rim, 160, 10, 5, 3.5f, 1f, 5f);
            if (EveryTicks(5))
                SpawnSandBurst(rim, 160, 10, 2, 2.5f, 2f, 6f, 0.9f, 1.4f, DustID.Stone);

            ScreenRumble(BurrowRumbleMin);
        }

        // Скрылся целиком: дальше его не рисуют и не бьют
        private void FinishSink()
        {
            Vector2 rim = new(NPC.Center.X, _burrowSurfaceY);
            TriggerBurrowBurst(rim, 150f, 80f, 34f);
            if (Main.dedServ)
                return;
            // Яма схлопывается: грунт выдыхает столбом и валом пыли
            SoAImpactFx.Plume(rim, 150f, 170f, DustTone(rim), DustShade(rim), 36);
            SoAImpactFx.Dust(rim, 520f, 48f, DustTone(rim), DustShade(rim), 70);
        }

        // 3. Подземный ход: плавно идёт к игроку. Тряска и пыль над крабом — единственное,
        // по чему игрок читает, где он сейчас
        private void BurrowTravel(Player target)
        {
            NPC.noTileCollide = true;

            // Глубину меряем от ГРУНТА под игроком, а не от его ног: иначе стоит взлететь на
            // крыльях, и «подземный» ход уводит короля в открытый воздух
            float goalY = SurfaceAbove(target.Center.X, target.Bottom.Y) + BurrowDepth;
            Vector2 goal = new Vector2(target.Center.X, goalY);
            Vector2 desired = (goal - NPC.Center).SafeNormalize(Vector2.UnitY) * BurrowTravelSpeed;
            NPC.velocity = Vector2.Lerp(NPC.velocity, desired, BurrowTravelTurn);

            float distX = Math.Abs(goal.X - NPC.Center.X);

            // Чем ближе к точке выхода, тем сильнее трясёт
            float closeness = 1f - MathHelper.Clamp(distX / BurrowRumbleRange, 0f, 1f);
            if (EveryTicks(BurrowRumbleInterval))
                ScreenRumble(MathHelper.Lerp(BurrowRumbleMin, BurrowRumbleMax, closeness));

            if (EveryTicks(BurrowTrailInterval))
                SpawnSurfaceTrail(NPC.Center.X, target.Center.Y, closeness);

            if (distX > BurrowExitTolerance && Timer > 0f)
                return;

            // Ложный выход съел залп: сразу настоящий выход под игроком
            if (_burrowSkipClaws)
            {
                if (Main.netMode == NetmodeID.MultiplayerClient)
                    return;
                StateData = NPC.Center.X;
                _burrowSkipClaws = false;
                EnterSubState(BurrowSubWarn, BurrowWarnTicks);
                return;
            }

            // Дошёл — сначала клешни из песка (King_crab.SandClaw.cs), потом выход. Под землёй
            // короля не видно: клиенту незачем угадывать, когда сервер решит, что дошёл
            if (Sync.AwaitServer())
                return;
            StartClawVolley(SandClawCount);
            EnterSubState(BurrowSubClaws, ClawVolleyTicks(SandClawCount));
        }

        // 4a. Телеграф: подтягивается под самую поверхность. Кочку, трещины и тремор рисует
        // клиент (EmergenceTick, King_crab.Underground.cs) — сервер только ведёт тушу и считает время
        private void BurrowWarn()
        {
            NPC.noTileCollide = true;

            float surfaceY = SurfaceAbove(StateData, NPC.Center.Y);
            Vector2 goal = new Vector2(StateData, surfaceY + BurrowWarnDepth);
            NPC.velocity = Vector2.Lerp(NPC.velocity, (goal - NPC.Center) * 0.12f, 0.3f);

            if (Timer > 0f)
                return;

            // Над точкой выхода море — рвётся сквозь него (King_crab.WaterDash.cs)
            if (WaterDashTop(StateData, surfaceY, out float top, out _))
            {
                BeginWaterDash(new Vector2(StateData, surfaceY), top);
                return;
            }

            EruptFromGround(new Vector2(StateData, surfaceY));
            EnterSubState(BurrowSubErupt, BurrowMaxAir);
        }

        // 4b. Выброс наружу: земля, камни, кольцо удара и тяжёлый удар камеры
        // Скорость вылета: выбраться из толщи под грунтом + подняться до игрока
        private float EruptSpeed(float surfaceY)
        {
            Player target = Main.player[NPC.target];
            float depth = Math.Max(0f, NPC.Bottom.Y - surfaceY);
            // Мелководье, грот или возвращение после свиты: только выбраться из дна.
            // Подкоп под глубокой водой сюда не доходит — у него рывок (King_crab.WaterDash.cs)
            if (WaterAt(new Vector2(NPC.Center.X, surfaceY - 24f)))
                return (float)Math.Sqrt(2f * Gravity * EruptGravityShare * (depth + EruptUnderwaterClearance));
            float playerAbove = Math.Max(0f, surfaceY - target.Bottom.Y);
            float clearance = MathHelper.Clamp(playerAbove + EruptClearanceMargin, EruptMinClearance, EruptMaxClearance);
            return (float)Math.Sqrt(2f * Gravity * EruptGravityShare * (depth + clearance));
        }

        // Разрыв: удар снизу → блоки и комья → столб грунта → всё оседает уже вокруг вылетевшей туши.
        // breach — всплытие в бою свиты: скорость уже задана, удар слабее, это не кульминация
        private void EruptFromGround(Vector2 surface, bool breach = false)
        {
            if (!breach)
                NPC.velocity = new Vector2(0f, -EruptSpeed(surface.Y));

            TriggerBurrowBurst(surface, 260f, 150f, 34f);
            SoundEngine.PlaySound(CrabSounds.GroundRupture, surface);
            if (!Main.dedServ)
            {
                ScheduleFx(3, () => SoundEngine.PlaySound(CrabSounds.ShellEmerge, NPC.Center)); // панцирь вслед за грунтом
                Feel(breach ? Tier.Heavy : Tier.Climax, -Vector2.UnitY);
                RuptureGround(surface, NPC.width);
                ImpactLight(surface, ImpactLightColor, 1.8f, 22);
                if (!breach)
                    ScreenWave(surface, 0.7f, 34f);
            }
        }

        // 5. Полёт и приземление — дальше обычный AI
        private void BurrowErupt()
        {
            // Выбрался из дна в воду: вода гасит вылет, дальше — плавание (UpdateSwimming)
            if (NPC.velocity.Y < 0f && WaterAt(NPC.Center) && !Collision.SolidCollision(NPC.position, NPC.width, NPC.height))
            {
                NPC.velocity *= EruptUnderwaterDrag;
                if (NPC.velocity.Y > -2.5f)
                {
                    NPC.noTileCollide = false;
                    ReturnToScuttle(heavyAttack: true);
                    return;
                }
            }

            NPC.velocity.Y += Gravity * EruptGravityShare;
            CatchGround();

            EmergeSpray();

            if (!Landed() && Timer > 0f)
                return;

            LandFromEruption();
            ReturnToScuttle(heavyAttack: true); // вынырнул мимо игрока — оглушён
        }

        // На спуске снова ловим землю. Пока столкновения выключены, ваниль collideY не трогает: в нём остался ответ
        // от стойки перед нырком, и король «приземлялся» прямо в верхней точке вылета
        private void CatchGround()
        {
            if (NPC.velocity.Y <= 0f || !NPC.noTileCollide)
                return;
            NPC.noTileCollide = false;
            NPC.collideY = false;
        }

        // Падает с большей высоты, чем в прыжке, — и приземление обязано быть тяжелее
        private void LandFromEruption()
        {
            NPC.noTileCollide = false;
            TriggerImpactRing(NPC.Bottom, 340f, 28f);
            if (!Main.dedServ)
            {
                SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.2f }, NPC.Bottom);
                PlayClip("burrow_land", once: true); // иначе садился с поджатыми клешнями
                Feel(Tier.Heavy, Vector2.UnitY);
                SandImpact(NPC.Bottom, Tier.Heavy);
            }
        }

        // Пыль над крабом: показывает, что под грунтом кто-то идёт
        private void SpawnSurfaceTrail(float worldX, float aboveY, float closeness)
        {
            float surfaceY = SurfaceAbove(worldX, aboveY);
            SpawnSandBurst(new Vector2(worldX - 35f, surfaceY - 4f), 70, 8,
                3 + (int)(5f * closeness), 2.5f, 2f, 5f + 4f * closeness);
        }

        // Поверхность грунта над точкой. Ищем сверху вниз: сам король уже в толще,
        // из-под него первого солида не найти
        private float SurfaceAbove(float worldX, float belowY)
        {
            float found = FindGroundY(worldX, belowY - 600f, 1200f, false);
            if (float.IsNaN(found)) // игрок у поверхности глубокого моря: дно дальше
                found = FindGroundY(worldX, belowY + 600f, 1800f, false);
            return float.IsNaN(found) ? belowY : found;
        }

        #endregion

        #region Атаки: свита

        private int CountBubbles()
        {
            int type = ModContent.ProjectileType<KingCrabBubble>();
            int count = 0;
            foreach (Projectile proj in Main.ActiveProjectiles)
            {
                if (proj.type == type)
                    count++;
            }
            return count;
        }

        #endregion

        #region Смена фазы

        // Кат-сцена на 130 тиков. Без неё клип phase2_transition играл ПОВЕРХ боевого:
        // король продолжал драться посреди собственной постановки, и его можно было
        // добить, не увидев сцену вообще.
        private void BeginPhase2Transition()
        {
            _phase2Announced = true;

            // Под землёй сюда не попадаем (см. PassingThroughTiles в AI), так что столкновения
            // уже на месте; строка — страховка на случай нового стейта, забывшего о них
            NPC.noTileCollide = false;
            NPC.velocity.X = 0f;
            EnterState(CrabState.Phase2Transition, Phase2TransitionTicks);
        }

        private void AIPhase2Transition(Player target)
        {
            ApplyGravity();
            Brake();
            FaceTarget(target);

            // Места выхода свиты предупреждаются раньше самой свиты: бугор вспучивается,
            // и у игрока есть время отойти
            if (TimerPassed(EscortWarnTicks))
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector2 spot = NPC.Bottom + new Vector2(side * EscortSpawnOffsetX, 0f);
                    TriggerBurrowBurst(spot, 70f, 34f, 24f);
                    SoundEngine.PlaySound(CrabSounds.GroundHeave, spot);
                    SpawnSandBurst(spot - new Vector2(30f, 6f), 70, 9, 5, 2.5f, 1f, 4f);
                }
            }

            if (TimerPassed(EscortSpawnTicks))
                SummonCourt();

            // Не через ReturnToScuttle: у кат-сцены нет «промаха», и король не должен
            // выходить из собственной постановки в позе недовольства.
            // И не в Scuttle: пока жива свита, короля в бою нет вообще
            if (Timer <= 0f)
                EnterState(CrabState.CourtDuel, BurrowDigTicks);
        }

        // Паладин слева, маг справа: разные роли обязаны занимать разные стороны,
        // иначе игрок с первой секунды зажат в один угол
        private void SummonCourt()
        {
            SoundEngine.PlaySound(CrabSounds.KingBark with { Pitch = -0.1f }, NPC.Center);

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            // Выход у каждого свой (сцена Entrance): паладин вырывается из грунта в такт рёву короля,
            // маг поднимается следом на столбе воды
            SpawnEscort(ModContent.NPCType<CrabKnight>(), -EscortSpawnOffsetX, CrabKnight.EntranceAi, CrabKnight.EntranceTotalTicks);
            SpawnEscort(ModContent.NPCType<CrabMage>(), EscortSpawnOffsetX, CrabMage.EntranceAi, CrabMage.EntranceTotalTicks);
        }

        private void SpawnEscort(int type, float offsetX, float entranceAi, int entranceTicks)
        {
            Vector2 spawn = NPC.Bottom + new Vector2(offsetX, -24f);
            int index = NPC.NewNPC(NPC.GetSource_FromAI(), (int)spawn.X, (int)spawn.Y, type, 0, entranceAi, entranceTicks);
            if (index < Main.maxNPCs && Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.SyncNPC, number: index);
        }

        // COURT DUEL: король уходит под песок и на время боя со свитой исчезает.
        // Он не бьёт сам (кроме клешней из песка), его не видно и по нему нельзя попасть,
        // пока паладин или маг живы, но связками свиты дирижирует он (King_crab.Court.cs)
        private void AICourtDuel(Player target)
        {
            if (SubState == 0f) // зарывается
            {
                // Кат-сцена застала на плаву: сперва ложится на дно и роет яму уже в нём
                if (NPC.noTileCollide)
                {
                    NPC.noTileCollide = false;
                    NPC.collideY = false; // осталось от последней стойки: на плаву ваниль его не трогает
                    UnstickFromTiles();
                }
                ApplyGravity();
                Brake();
                if (Landed())
                    SpawnSandBurst(NPC.Bottom - new Vector2(80f, 6f), 160, 10, 6, 3f, 2f, 6f);
                if (Timer <= 0f && Landed())
                {
                    BeginSink();
                    EnterSubState(CourtSubSink, BurrowSinkTicks);
                }
                return;
            }

            if (SubState == CourtSubSink) // проваливается сквозь грунт — на виду
            {
                SinkTick();
                if (Timer <= 0f)
                {
                    FinishSink();
                    ResetCourtStrikes();
                    ResetCourtDirector();
                    EnterSubState(1f, CourtDuelMaxTicks);
                }
                return;
            }

            if (SubState == 1f) // ждёт глубоко под ареной
            {
                NPC.noTileCollide = true;
                // Кружит под ареной, а не сидит под игроком: след на поверхности то подходит,
                // то уходит. Фаза по Timer — он синхронизирован, клиент считает то же самое
                float patrolX = target.Center.X + (float)Math.Sin(Timer * CourtPatrolRate) * CourtPatrolRadius;
                NPC.velocity = new Vector2(
                    MathHelper.Clamp((patrolX - NPC.Center.X) * 0.03f, -CourtPatrolSpeed, CourtPatrolSpeed),
                    MathHelper.Clamp((target.Bottom.Y + CourtDuelDepth - NPC.Center.Y) * 0.05f, -8f, 8f));

                // Король дирижирует свитой снизу; пока идёт её связка, сам не вмешивается
                if (!CourtDirectorTick(target))
                    CourtStrikeTick(target);
                CourtHealTick(target);

                // Свита пала (или не заспавнилась вовсе): король поднимается сам
                if (Main.netMode != NetmodeID.MultiplayerClient && (EscortsAlive() == 0 || Timer <= 0f))
                    BeginCourtReturn(target);
                return;
            }

            if (SubState == CourtSubReturn) // свита пала: король поднимается, телеграф выхода
            {
                CourtReturnTick(target);
                return;
            }

            if (SubState == CourtSubBreachWarn) // всплытие: кочка и зона выхода
            {
                BreachWarnTick(target);
                return;
            }

            if (SubState == CourtSubBreach) // всплытие: дуга над ареной, можно бить
            {
                BreachFlightTick();
                return;
            }

            if (InWaterDash)
            {
                WaterDash();
                return;
            }

            if (InWaterBreach)
            {
                WaterBreach();
                return;
            }

            // Возвращается в бой ударом о грунт
            EmergeSpray();
            NPC.velocity.Y += Gravity * EruptGravityShare;
            CatchGround();

            if (Landed() || Timer <= 0f)
            {
                NPC.noTileCollide = false;
                TriggerImpactRing(NPC.Bottom, 340f, 30f, 0.45f);
                ScreenPunch(6f, 18, Vector2.UnitY);
                if (!Main.dedServ)
                {
                    SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.2f }, NPC.Bottom);
                    PlayClip("burrow_land", once: true);
                }
                EnterState(CrabState.Scuttle, PauseBetweenAttacks());
            }
        }

        private int EscortsAlive()
            => NPC.CountNPCS(ModContent.NPCType<CrabKnight>()) + NPC.CountNPCS(ModContent.NPCType<CrabMage>());

        #endregion

        #region Смерть

        // Смерть отыгрывается стадией Dying: сервер только ждёт DyingTicks и роняет добычу,
        // вся сцена — косметика клиента по тому же Timer (King_crab.Cinematics.cs)
        private void AIDying(Player target)
        {
            if (TideDeath) // унесло волной: у клиента эти поля остались от кувырка
            {
                NPC.noTileCollide = false;
                NPC.rotation = 0f;
            }
            ApplyGravity();
            if (TideDeath && DeathElapsed < TideBounceTick)
                NPC.velocity.X *= 0.94f; // проезжает по мокрому песку
            else
                Brake();

            // «Последний взгляд» — на игрока (реф)
            int look = Math.Sign(target.Center.X - NPC.Center.X);
            if (look != 0)
            {
                NPC.direction = look;
                NPC.spriteDirection = look;
            }

            // Добыча ванильно падает в случайную точку хитбокса. У туши 260×200 мешок
            // вываливался бы где попало — сжимаем хитбокс в точку под тушей
            // Куда ляжет выплюнутый ключ — и настоящий тоже (King_crab.KeySpit.cs). Не на входе в
            // смерть, а перед плевком: игрок за это время мог отойти
            if (Main.netMode != NetmodeID.MultiplayerClient && _keyLand == Vector2.Zero && DeathElapsed >= DeathChokeTick)
                ChooseKeyLand();

            if (Timer <= DeathLootShrinkTick && NPC.width > DeathLootBox)
                ShrinkHitbox(DeathLootBox);

            if (Timer > 0f)
                return;

            // Ванильный checkDead играет DeathSound — обычный хлюп моба в тишине, когда ключ уже
            // лежит и светит. Звук смерти отыгран в последнем ударе (OnFinalBlow)
            NPC.DeathSound = null;
            NPC.life = 0;
            NPC.HitEffect();
            NPC.checkDead();
        }

        public override bool CheckDead()
        {
            if (State == CrabState.Dying)
                return true;

            // До финала король не умирает, а в борьбе за корону его добивает только волна
            if (!_finaleBegun || InCrownWar)
            {
                NPC.life = 1;
                return false;
            }

            BeginDying();
            return false;
        }

        // Уходим в предсмертную сцену вместо мгновенной гибели
        private void BeginDying()
        {
            NPC.life = 1;
            NPC.dontTakeDamage = true;
            NPC.velocity.X = 0f;
            NPC.noTileCollide = false;
            _keyLand = Vector2.Zero; // точку ключа выберем, когда король начнёт давиться (AIDying)
            EnterState(CrabState.Dying, DyingTicks);
            // Звук, пауза и вспышка последнего удара — OnFinalBlow на клиентах (Cinematics):
            // в сетевой игре CheckDead зовётся на сервере, где звуков нет
        }

        #endregion

        #region Урон и слабое место

        // Зона короны: тот же анкер, по которому она рисуется (Rig: CrownOffsetX/Y)
        private Rectangle CrownZone()
        {
            Vector2 seat = FacingToWorld(new Vector2(CrownOffsetX, CrownOffsetY));
            int half = CrownHitboxSize / 2;
            return new Rectangle((int)seat.X - half, (int)seat.Y - half, CrownHitboxSize, CrownHitboxSize);
        }

        // Корона открыта как слабое место с фазы 2 — и только пока король её не придерживает
        private bool CrownExposed => Phase2 && _crownCareTimer <= 0 && (!InCrownWar || WarCrownWorn);

        private void ApplyWeakSpot(ref NPC.HitModifiers modifiers, bool hitCrown)
        {
            // Ниже порога финала здоровье не сбить: сколько бы ни били, борьба за корону начнётся с него
            if (!_finaleBegun)
                modifiers.SetMaxDamage(Math.Max(1, NPC.life - FinaleLife));
            else if (InCrownWar)
                modifiers.SetMaxDamage(Math.Max(1, NPC.life - 1));
            if (hitCrown && CrownExposed)
            {
                modifiers.FinalDamage *= CrownWeakMult;
                _crownStruck = true; // отклик — в OnHitBy*: число ×2 само по себе слабым местом не читалось
            }
            if (WarShieldUp)
                modifiers.HideCombatText(); // число рисует щит (King_crab.CrownWar.cs)
            if (_vulnerableTimer > 0)
                modifiers.FinalDamage *= ShellCrackMult; // окно после тяжёлой атаки
        }

        public override void ModifyHitByItem(Player player, Item item, ref NPC.HitModifiers modifiers)
        {
            Rectangle crown = CrownZone();
            crown.Inflate(CrownMeleeReachX, CrownMeleeReachY); // ближнему бою нужен допуск по замаху
            ApplyWeakSpot(ref modifiers, crown.Intersects(player.Hitbox));
        }

        public override void ModifyHitByProjectile(Projectile projectile, ref NPC.HitModifiers modifiers)
        {
            ApplyWeakSpot(ref modifiers, CrownZone().Intersects(projectile.Hitbox));
        }

        public override void OnHitByItem(Player player, Item item, NPC.HitInfo hit, int damageDone)
        {
            NoteHitPoint(player.Center);
            ConsumeCrownStrike();
        }

        public override void OnHitByProjectile(Projectile projectile, NPC.HitInfo hit, int damageDone)
        {
            NoteHitPoint(projectile.Center);
            ConsumeCrownStrike();
        }

        // Попадание в корону: золотой звон, искры и вспышка на ней — у того, кто попал
        private bool _crownStruck;

        private void ConsumeCrownStrike()
        {
            if (!_crownStruck)
                return;
            _crownStruck = false;
            if (Main.dedServ)
                return;
            Vector2 crown = CrownSeatWorld(out _);
            SoundEngine.PlaySound(SoundID.Item35 with { Pitch = 0.5f, Volume = 0.6f, MaxInstances = 3 }, crown);
            // Слабое место отвечает золотом: звезда, кольцо и искры, которые падают по дуге
            RoyalBurst(crown, 8, 4.5f);
            for (int i = 0; i < 7; i++)
            {
                Vector2 velocity = new(Main.rand.NextFloatDirection() * 5f, -Main.rand.NextFloat(2f, 7f));
                SoAParticles.SpawnStreak(crown, velocity, RoyalCore, 2f, gravity: 0.3f, life: Main.rand.Next(16, 28), lengthPerSpeed: 2f);
            }
            ImpactLight(crown, RoyalLightColor, 1.4f, 8);
            _hitFlash = HitFlashTicks;
        }

        // Реакции характера на полученный урон (реф: «забота о короне», «ярость от урона»).
        // Из HitEffect: он приходит на каждую машину. Раньше реакцию запускал OnHitBy* — только у того,
        // кто ударил, и остальные игроки не видели ни ярости, ни руки на короне
        private void ReactToDamage(int damageDone)
        {
            if (State == CrabState.Dying)
                return;

            _lastHurtAmount = damageDone; // градацию клипа hurt выбирает анимация

            if (damageDone >= RageDamage)
            {
                _rageTimer = RageTicks;
                // Кольцо, пыль и звук ушли на метку rage_slam: раньше они срабатывали
                // мгновенно — за 16 тиков до того, как клешня доходила до земли
                NPC.netUpdate = true;
            }
            else if (damageDone >= CrownCareDamage && State == CrabState.Scuttle)
            {
                _crownCareTimer = CrownCareTicks;
                NPC.netUpdate = true;
            }
        }

        public override void OnHitPlayer(Player target, Player.HurtInfo hurtInfo)
        {
            ReportAttackLanded(); // достал — ни «недовольства», ни оглушения
            // В ярости этот хук не срабатывает вовсе: контактного урона там нет,
            // а значит нет и ванильного столкновения. Толчок к воде делает RageContactCheck
        }

        // Номер атаки — метка её снарядов (ai[2]). Раньше любое попадание засчитывало текущую атаку:
        // залётный пузырь прошлого залпа во время слэма — и за промах слэмом оглушения не было.
        // Только сервер
        private int _attackSerial;
        private float AttackTag => _attackSerial;

        // Атака короля достала игрока — тушей (tag 0) или снарядом (tag — его ai[2]). Попадание ловит
        // клиент того игрока, а решает об оглушении сервер, поэтому в мультиплеере — пакетом
        internal static void ReportAttackLanded(int tag = 0)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
                packet.Write((byte)SoAPacketType.CrabAttackLanded);
                packet.Write((byte)tag);
                packet.Send();
                return;
            }

            int index = NPC.FindFirstNPC(ModContent.NPCType<King_crab>());
            if (index >= 0 && Main.npc[index].ModNPC is King_crab king)
                king.OnAttackLanded(tag);
        }

        private void OnAttackLanded(int tag)
        {
            if (tag != 0 && tag != _attackSerial)
                return; // снаряд прошлой атаки — текущую он не засчитывает
            _attackConnected = true;
            // Волна достала игрока уже после того, как король «промахнулся», — оглушение обрывается
            if (State == CrabState.Stagger && Timer > StaggerHitCut)
            {
                Timer = StaggerHitCut;
                NPC.netUpdate = true;
            }
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (NPC.life > 0)
                ReactToDamage(hit.Damage);
            if (Main.netMode == NetmodeID.Server)
                return;

            if (WarShieldUp)
            {
                WarShieldHitFx(hit);
                return;
            }

            _hitFlash = Math.Max(_hitFlash, HitFlashTicks - 1); // туша вспыхивает — попадание видно
            // Импульс — в сторону удара: HitEffect приходит на всех клиентах с одним направлением
            ApplyHitImpulse(new Vector2(hit.HitDirection, -0.25f), HitPower(hit.Damage));

            // Смерть: туша к этому моменту уже рассыпалась в песок (Cinematics) — кровь неуместна
            if (NPC.life <= 0)
            {
                SpawnDustCloud(NPC.Bottom, 160f, 6, 0.6f);
                return;
            }

            SpawnHitChips(hit);
        }

        #endregion

        #region Физика и мелкие хелперы

        // Спуск сквозь настил: тайлы игнорируем, но гравитацию продолжаем считать сами —
        // иначе король повиснет в воздухе (обычная ветка ниже при noTileCollide выходит сразу).
        // Окно короткое и всегда конечное, поэтому провалиться сквозь толщу мира он не может.
        private bool DropThroughTick()
        {
            if (_dropThrough <= 0)
                return false;

            _dropThrough--;
            NPC.noTileCollide = true;
            NPC.velocity.Y = Math.Min(NPC.velocity.Y + Gravity, MaxFallSpeed);
            if (_dropThrough == 0)
                NPC.noTileCollide = false;
            return true;
        }

        // Король выше игрока: сквозь платформу проваливается, с твёрдого уступа — спрыгивает
        // в сторону игрока. Сквозь сплошной грунт не проваливается никогда.
        private void TryDropToTarget(float targetX, float targetBottomY)
        {
            if (_dropThrough > 0 || !Landed())
                return;
            if (targetBottomY - NPC.Bottom.Y < DropDownHeight)
                return;

            int dir = Math.Sign(targetX - NPC.Center.X);
            if (dir == 0)
                dir = NPC.spriteDirection;

            if (StandingOnPlatform())
            {
                _dropThrough = DropThroughTicks;
                NPC.velocity.Y = 1f;
            }
            else
            {
                NPC.velocity.Y = -DropHopLift; // подскок, чтобы сойти с кромки, а не тереться о неё
            }

            NPC.velocity.X = dir * DropHopSpeed;
            NPC.netUpdate = true;
        }

        // Под тушей настил, а не грунт? Пробуем под центром и под обоими краями: хотя бы один
        // сплошной блок — значит стоим на земле, и проваливаться нельзя.
        private bool StandingOnPlatform()
        {
            int ty = (int)((NPC.Bottom.Y + 2f) / 16f);
            bool platform = false;

            for (int i = -1; i <= 1; i++)
            {
                int tx = (int)((NPC.Center.X + i * NPC.width * 0.4f) / 16f);
                Tile tile = Framing.GetTileSafely(tx, ty);
                if (!tile.HasUnactuatedTile)
                    continue;
                if (Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType])
                    return false;
                if (Main.tileSolidTop[tile.TileType])
                    platform = true;
            }
            return platform;
        }

        private void ApplyGravity()
        {
            if (DropThroughTick())
                return;
            if (_swimming)
            {
                WaterDrift(); // в воде не тонет камнем, а медленно опускается
                return;
            }
            if (NPC.noTileCollide)
                return;

            NPC.velocity.Y += Gravity;
            if (NPC.velocity.Y > MaxFallSpeed)
                NPC.velocity.Y = MaxFallSpeed;

            // Упёрся в уступ — подпрыгивает: пошаговой физики (step up) у краба нет
            if (NPC.collideX && NPC.velocity.Y == 0f && Math.Abs(NPC.velocity.X) < 0.5f)
                NPC.velocity.Y = -ObstacleHopSpeed;
        }

        // Удар о потолок ваниль тоже отмечает collideY. oldVelocity — скорость до столкновения: летел вверх — это не посадка
        private bool Landed() => NPC.velocity.Y >= 0f && NPC.oldVelocity.Y >= 0f
            && (NPC.collideY || NPC.velocity.Y == 0f || _stoppedByGround);

        // Углом на скошенном блоке: ваниль гасит скорость, а collideY не ставит, и после гравитации этого тика
        // стоящего уже не отличить от падающего. Поэтому запоминаем в начале AI
        private bool _stoppedByGround;

        private void WalkToward(float targetX, float maxSpeed)
        {
            float dx = targetX - NPC.Center.X;
            if (Math.Abs(dx) < KeepDistance)
            {
                Brake();
                return;
            }

            int dir = Math.Sign(dx);
            NPC.velocity.X = MathHelper.Clamp(NPC.velocity.X + dir * WalkAccel, -maxSpeed, maxSpeed);
        }

        private void Brake()
        {
            NPC.velocity.X *= 0.82f;
            if (Math.Abs(NPC.velocity.X) < 0.1f)
                NPC.velocity.X = 0f;
        }

        // Разворот к цели. Дёргать можно только вне выпадов: смена направления
        // запускает клип «turn» и зеркалит весь риг
        private void FaceTarget(Player target)
        {
            float dx = target.Center.X - NPC.Center.X;
            int dir = Math.Sign(dx);
            if (dir == 0)
                return;
            // Мёртвая зона: игрок над королём или прыгает через его центр — туша не
            // дёргается разворотом туда-обратно каждые несколько тиков
            if (dir != NPC.spriteDirection && NPC.spriteDirection != 0 && Math.Abs(dx) < TurnDeadzone)
                return;
            NPC.direction = dir;
            NPC.spriteDirection = dir;
        }

        // Урон снарядов: масштабирование по сложности берёт на себя tML
        private int ProjDamage(int normalDamage)
            => NPC.GetAttackDamage_ForProjectiles(normalDamage, normalDamage * 0.75f);

        // direction не задан — бьём вверх, как раньше. Для ударов в землю нужен +UnitY,
        // для выпадов и рывков — вдоль движения: направление толчка камеры обязано
        // совпадать с направлением удара, иначе вес не читается.
        private void ScreenPunch(float strength, int duration, Vector2? direction = null)
        {
            if (Main.dedServ)
                return;
            Vector2 dir = direction ?? -Vector2.UnitY;
            ScreenShake.Punch(
                NPC.Center, dir.SafeNormalize(-Vector2.UnitY), strength, 6f, duration, 1200f, FullName);
        }

        // Непрерывный гул: короткие толчки в случайные стороны, подновляемые каждые
        // BurrowRumbleInterval тиков с растущей силой. uniqueId свой, чтобы гул не путался
        // с ударными ScreenPunch. Длительность толчка чуть больше интервала — гул без провалов
        private void ScreenRumble(float strength)
        {
            if (Main.dedServ)
                return;
            ScreenShake.Punch(
                NPC.Center, Main.rand.NextVector2Unit(), strength, 8f,
                BurrowRumbleInterval + 4, 2400f, FullName + "_rumble");
        }

        #endregion

        #region Неткод

        // ai[0..3] ванилла шлёт сама. Здесь — настроение и окна уязвимости:
        // их читают анимация (клипы) и Vfx (аура ShellCrack) на каждом клиенте
        public override void SendExtraAI(BinaryWriter writer)
        {
            Sync.Write(writer);
            CrabPlayerScaling.Write(NPC, writer);
            writer.Write((byte)_dropThrough);  // спуск сквозь настил и прыжок из воды: столкновений нет
            writer.Write((byte)((_swimLeap ? 1 : 0) | (_burrowSkipClaws ? 2 : 0)));
            writer.Write((short)_rageTimer);
            writer.Write((short)_sulkTimer);
            writer.Write((short)_crownCareTimer);
            writer.Write((short)_vulnerableTimer);
            writer.Write(_proudPose);
            writer.Write((short)_territoryWarnTimer); // клиенту нужен для пульса виньетки
            writer.Write(_homeX); // клиенту нужен, чтобы знать, в какую сторону вода
            writer.Write(_feastPearl.X); // клешне нужна чаша, к которой тянуться
            writer.Write(_feastPearl.Y);
            writer.Write(_finaleBegun); // клиент, который бьёт, должен знать, можно ли добить
            writer.Write(_introFromWater); // появление из воды: корона всплывает из воды, пузыри вместо песка
            writer.Write(_introWaterY);
            writer.Write(_introShort); // длины стадий появления решены на спавне
            writer.Write(_introToss);  // во вступлении хватает и бросает игрока
            writer.Write((sbyte)_breachDir); // куда нырнёт на всплытии: зона показывается заранее
            writer.Write(_keyLand.X); // куда ляжет выплюнутый ключ: сцена кладёт его туда же, где выпадет добыча
            writer.Write(_keyLand.Y);
            writer.Write(_phase2Announced); // фаза 2 после хила в бою свиты — по флагу, клиенту он тоже нужен
            writer.Write(_lessonAttack);    // урок фазы 2: телеграф медленнее на всех машинах
            writer.Write(_songIn);          // смена музыки назначена (King_crab.Song.cs)
            writer.Write(_songWar);
            SendWar(writer);                // борьба за корону (King_crab.CrownWar.cs)
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            Sync.Read(reader);
            CrabPlayerScaling.Read(NPC, reader);
            ReceiveMotionFlags(reader.ReadByte(), reader.ReadByte());
            _rageTimer = SoftTimer(_rageTimer, reader.ReadInt16());
            _sulkTimer = SoftTimer(_sulkTimer, reader.ReadInt16());
            _crownCareTimer = SoftTimer(_crownCareTimer, reader.ReadInt16());
            _vulnerableTimer = SoftTimer(_vulnerableTimer, reader.ReadInt16());
            _proudPose = reader.ReadBoolean();
            _territoryWarnTimer = SoftTimer(_territoryWarnTimer, reader.ReadInt16());
            _homeX = reader.ReadSingle();
            _feastPearl = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            _finaleBegun = reader.ReadBoolean();
            _introFromWater = reader.ReadBoolean();
            _introWaterY = reader.ReadSingle();
            _introShort = reader.ReadBoolean();
            _introToss = reader.ReadBoolean();
            _breachDir = reader.ReadSByte();
            _keyLand = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            _phase2Announced = reader.ReadBoolean();
            _lessonAttack = reader.ReadBoolean();
            _songIn = reader.ReadByte();
            _songWar = reader.ReadBoolean();
            ReceiveWar(reader);
            Sync.Resolve();
        }

        #endregion
    }
}
