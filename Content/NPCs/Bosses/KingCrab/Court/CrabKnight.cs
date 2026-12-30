using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Animation;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Content.Buffs;
using SoADev.Content.Projectiles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{

    public class CrabKnight : ModNPC, IStunReactive, IStagedNpc
    {
        // Спрайт лежит в Court/ рядом с кодом, а неймспейс общий с королём — см. STRUCTURE.md
        public override string Texture => "SoADev/Content/NPCs/Bosses/KingCrab/Court/CrabKnight";

        private enum PaladinState
        {
            March,         // наступление за щитом
            ShieldBash,    // короткий удар щитом в упор
            ChargeWindup,  // роет грунт перед разгоном
            Charge,        // таран
            Stagger,       // застрял после тарана или щит пробит: щита нет, урон повышенный
            Slam,          // прыжок с накрытием и волнами по земле
            WarCry,        // переход во вторую фазу: клич и волны в обе стороны, щит опущен
            Entrance,      // выход на арену: вырывается из грунта, щит в песок, клич
            Brace          // стойка под приказ короля: щит вперёд, ждёт мага
        }

        internal const float EntranceAi = (float)PaladinState.Entrance;

        // ---------- Статы ----------
        private const int LifeMax = 480;
        private const int DefenseNormal = 10;
        private const int ContactDamage = 18;
        private const int ChargeContactDamage = 28;
        private const int BashContactDamage = 24;

        // ---------- Движение ----------
        private const float MarchSpeed = 1.7f;
        private const float BashSpeed = 7f;
        private const float ChargeSpeed = 9.5f;
        private const float Gravity = 0.4f;
        private const float MaxFallSpeed = 12f;
        private const float StepUpSpeed = 6.2f;   // подскок через стену выше MaxStepUp
        private const float MaxStepUp = 36f;      // уступ до двух блоков проходит шагом, не упираясь
        private const float StepVisualDecay = 0.65f; // как быстро картинка догоняет шаг вверх

        // ---------- Тайминги ----------
        private const int MarchMinTicks = 60;
        private const int MarchMaxTicks = 130;
        private const int BashWindupTicks = 22;
        private const int BashLungeTicks = 12;
        private const int BashRecoverTicks = 18;
        private const int ChargeWindupTicks = 28;
        private const int ChargeMaxTicks = 75;
        private const int StaggerTicks = 180;
        private const int SlamCrouchTicks = 16;
        private const int SlamMaxAirTicks = 120;

        // ---------- Щит ----------
        private const float GuardDamageMult = 0.3f;    // лобовой урон режется втрое
        private const float StaggerDamageMult = 1.6f;  // зато в оглушении бьют больнее
        private const int GuardBreakThreshold = 45;    // сильный лобовой удар всё же качает щит

        // ---------- Стойкость щита ----------
        // Каждый удар в щит копит стойкость (по урону до блока). Переполнил — щит пробит:
        // долгое оглушение. Давить в лоб можно, но это гонка с контратакой
        private const float PoiseMax = 100f;
        private const float PoiseDecay = 0.8f;         // в тик, после паузы без ударов
        private const int PoiseDecayDelay = 90;
        private const int GuardBreakTicks = 240;

        // ---------- Контратака ----------
        // Бьют в щит в упор — мгновенный ответ щитом. Кулдаун, чтобы это было окно, а не стена
        private const float RiposteRange = 150f;
        private const int RiposteWindupTicks = 8;
        private const int RiposteCooldownTicks = 150;
        private const float RiposteBashSpeed = 9.5f;

        // ---------- Отражение ----------
        // Снаряд, влетевший в щит спереди, рикошетит в стрелка (ванильный NPC.ReflectProjectile:
        // урон вчетверо меньше). Стрелку приходится заходить сверху или со спины
        private const int ShieldReach = 22;            // насколько щит выступает перед корпусом

        // ---------- Вторая фаза ----------
        private const float EnrageLifeFraction = 0.5f;
        private const float EnrageMarchMult = 1.25f;
        private const int WarCryTicks = 44;
        private const int WarCryBlastTick = 22;        // на каком тике клича бьют волны
        private const int SkidTurnTicks = 16;          // разворот с заносом перед вторым тараном
        private const int SecondSlamCrouchTicks = 6;
        private const float SecondSlamPower = 0.65f;

        // ---------- Выбор действия ----------
        private const float BashRange = 110f;
        private const float ChargeRangeMin = 150f;
        private const float ChargeRangeMax = 620f;
        private const float SlamRangeMin = 170f;
        private const float RepeatWeightMult = 0.2f;   // повтор не запрещён, а сильно ослаблен
        private const int FeintChancePercent = 25;     // разгон, который окажется прыжком

        // ---------- Выход на арену ----------
        // Король вызывает его на такте перед рёвом: EruptTick совпадает с рёвом в кат-сцене
        public const int EntranceTicks = 100;
        // Построение: сцена выхода кончилась, а в бой свита идёт не сразу — стоит неуязвимая и не бьёт,
        // чтобы игрок успел разглядеть, кто вышел и где: 1.5 с (всего ~3.2 с от появления)
        public const int MusterTicks = 90;
        public const int EntranceTotalTicks = EntranceTicks + MusterTicks;
        private const int EntranceEruptTick = 25;
        private const int EntranceRiseEnd = 33;
        private const int EntranceThumpTick = 40;   // щит вбит в грунт
        private const int EntranceCryTick = 54;
        private const float EntranceBuriedPx = 58f;
        private const float EntranceOvershootPx = 14f;

        // ---------- Связки с магом ----------
        private const float BlessedChargeMult = 1.4f;
        private const int BlessedWakeInterval = 8;  // столбики воды за благословлённым тараном
        private const int BlessedWakeDamage = 14;
        private const float BlessedWakeSpeed = 7f;
        private const int BlessedWakeLife = 42;
        private const float LaunchLiftSpeed = 15f;
        private const float LaunchAirTicks = 75f;   // = 2 * скорость / Gravity на ровном грунте
        private const float LaunchMaxSpeedX = 14f;
        private const int LaunchRingBubbles = 8;
        private const int LaunchRingDamage = 15;
        private const int InterceptWindupTicks = 16;
        private const int LaunchWindedTicks = 70;   // посадка на столбе воды: сел, щит опущен — окно ответить

        // ---------- Телеграфы ----------
        private const int ChargeLockTicks = 8;      // за столько тиков разворот заперт: полоса больше не двигается
        private const int FeintTellTicks = 12;      // обманка: полоса гаснет, щит вверх — видно, если смотреть
        private const float ChargeLaneHeight = 52f;
        private const float BashLaneLength = 120f;
        private const float StepDistance = 34f;     // шаг — на столько пройденных px
        private const float BereftMarchMult = 1.5f;
        private const float BereftPauseMult = 0.55f;

        // ---------- Лист ----------
        private const int FrameHeight = 48;
        private const int LegacySheetFrames = 6;   // текущий лист: 0 стойка, 1-5 ход
        private const int FullSheetFrames = 24;    // полный лист с анимациями атак

        // Раскладка полного листа. Порядок кадров описан в Docs/SpriteSpecs.md;
        // пока лист короткий, работает запасная ветка LegacyFrame
        private static readonly SheetClip ClipIdle = new(0, 2, 14);
        private static readonly SheetClip ClipWalk = new(2, 6, 6);
        private static readonly SheetClip ClipBashWindup = new(8, 2, 11, loop: false);
        private static readonly SheetClip ClipBashHit = new(10, 2, 6, loop: false);
        private static readonly SheetClip ClipChargeWindup = new(12, 3, 9, loop: false);
        private static readonly SheetClip ClipCharge = new(15, 3, 4);
        private static readonly SheetClip ClipStagger = new(18, 3, 10);
        private static readonly SheetClip ClipRise = new(21, 1, 6, loop: false);
        private static readonly SheetClip ClipFall = new(22, 1, 6, loop: false);
        private static readonly SheetClip ClipLand = new(23, 1, 6, loop: false);

        private int _clipStart = -1;

        private PaladinState State
        {
            get => (PaladinState)(int)NPC.ai[0];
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

        // Ложный замах: разгон, который на последнем тике превратится в прыжок
        private bool Feint
        {
            get => NPC.ai[3] > 0.5f;
            set => NPC.ai[3] = value ? 1f : 0f;
        }

        private PaladinState _lastAction = PaladinState.March;

        // Решает сервер, по сети — в SendExtraAI
        private bool _enraged;        // вторая фаза
        private bool _followUp;       // идёт второй таран / второй прыжок связки
        private bool _riposting;      // текущий удар щитом — контратака
        private bool _guardBroken;    // текущее оглушение — от пробитого щита

        // Стойкость копится в HitEffect, который зовётся на всех сторонах с одним и тем же
        // ударом, — поэтому у сервера и клиентов она одинаковая без отдельной синхронизации
        private float _poise;
        private int _poiseIdle;
        private int _riposteCooldown;

        // Связки: решает сервер, флаги и точка посадки — в SendExtraAI
        private bool _ordered;        // сейчас выполняет приказ короля
        private bool _blessed;        // таран заряжен магом
        private bool _launched;       // летит на столбе воды мага
        private bool _bereft;         // маг погиб: паладин в ярости до конца боя
        private float _landingX;
        private float _landingY;
        private int _holdTicks;       // король готовит связку: своих атак не начинать
        private float _windupTotal;   // косметика: длина текущего замаха, клиент берёт её из первого Timer
        private float _laneReach;     // косметика: длина полосы тарана, замирает с фиксацией
        private float _stepTravel;    // косметика: пройдено с прошлого шага
        private bool _braceThenCharge;
        private bool _hadPartner;
        private bool _clipDraw;
        private Vector3 _sandTint = Vector3.One;

        // Щит держится всегда, кроме разгона, оглушения, клича и полёта в прыжке:
        // именно эти окна и есть ответ игрока на «непробиваемого» паладина
        private bool GuardUp => State is PaladinState.March or PaladinState.ShieldBash or PaladinState.ChargeWindup or PaladinState.Brace;

        private bool Server => Main.netMode != NetmodeID.MultiplayerClient;

        public override void SetStaticDefaults()
        {
            // Число кадров берём из самого файла: как только нарисуется полный лист,
            // анимации атак включатся сами, править код не придётся
            Main.npcFrameCount[Type] = CountSheetFrames(Texture);
            NPCID.Sets.NPCBestiaryDrawModifiers hide = new() { Hide = true };
            NPCID.Sets.NPCBestiaryDrawOffset.Add(Type, hide);
        }

        internal static int CountSheetFrames(string texturePath)
        {
            if (Main.dedServ)
                return FullSheetFrames;   // на сервере кадры не рисуются, число не важно

            Asset<Texture2D> sheet = ModContent.Request<Texture2D>(texturePath, AssetRequestMode.ImmediateLoad);
            return Math.Max(1, sheet.Value.Height / FrameHeight);
        }

        public override void SetDefaults()
        {
            // Хитбокс под корпус, а не под весь кадр: рисунок занимает 66x46,
            // но по краям это разведённые ноги и клешня — по ним попадать нечестно
            NPC.width = 52;
            NPC.height = 36;
            // Ванильная отрисовка опускает спрайт на 4 px ниже коробки; возвращаем обратно,
            // иначе краб стоит утопленным в грунт
            DrawOffsetY = -4f;

            NPC.damage = ContactDamage;
            NPC.defense = DefenseNormal;
            NPC.lifeMax = LifeMax;
            NPC.knockBackResist = 0f;   // сбить с ноги паладина нельзя, это его суть
            NPC.aiStyle = -1;           // весь ИИ свой
            NPC.noGravity = true;       // гравитацию считаем сами: ванильная тут не нужна
            NPC.HitSound = CrabSounds.KingHit with { Pitch = 0.3f };
            NPC.DeathSound = SoundID.NPCDeath1;
            NPC.value = Item.buyPrice(silver: 12);
            NPC.lavaImmune = true;
        }

        public override void OnSpawn(Terraria.DataStructures.IEntitySource source) => CrabPlayerScaling.Apply(NPC);

        public override void AI()
        {
            Sync.Tick(); // стадия, которую прислал сервер
            // faceTarget: false обязателен. Ванильный TargetClosest() каждый тик ставит
            // spriteDirection = direction по своему правилу и затирает нашу инверсию —
            // паладин разворачивался лицом к игроку прямо посреди тарана
            NPC.TargetClosest(false);
            Player target = Main.player[NPC.target];
            if (!target.active || target.dead)
            {
                NPC.EncourageDespawn(30);
                Walk(0f);
                ApplyGravity();
                return;
            }

            // Без короля гвардии незачем сражаться — но ИИ на этом не обрывается.
            // Раньше здесь стоял return до гравитации, и паладин, призванный отдельно
            // (из консоли или чит-меню), висел в воздухе бревном до самого деспавна
            if (!NPC.AnyNPCs(ModContent.NPCType<King_crab>()))
                NPC.EncourageDespawn(30);

            NPC.dontTakeDamage = State == PaladinState.Entrance;
            if (State == PaladinState.Entrance)
            {
                AIEntrance(target);
                return;
            }

            if (_holdTicks > 0)
                _holdTicks--;
            WatchPartner();
            PlayOrderCue();

            UpdateStats();
            ApplyGravity();
            UpdatePoise();

            if (Timer > 0f)
                Timer--;

            // Половина здоровья — клич и вторая фаза. Только с земли и не посреди атаки
            if (Server && !_enraged && NPC.life < NPC.lifeMax * EnrageLifeFraction
                && State == PaladinState.March && OnGround)
            {
                _enraged = true;
                EnterState(PaladinState.WarCry, WarCryTicks);
            }

            if (GuardUp)
                ReflectShots();

            if (Sync.Awaiting)
                Walk(0f); // клиент доиграл стадию и ждёт, что назовёт сервер
            else
                RunStage(target);

            // Ступенька по ходу — шагом вверх, а не упором: иначе таран об один блок
            // засчитывался как «влетел в стену» и паладин оглушался на три секунды
            NPC.gfxOffY *= StepVisualDecay;
            NPC.gfxOffY += SoAPhysics.TryStepUp(NPC, MaxStepUp);
        }

        private void RunStage(Player target)
        {
            switch (State)
            {
                case PaladinState.WarCry: AIWarCry(target); break;
                case PaladinState.ShieldBash: AIShieldBash(target); break;
                case PaladinState.ChargeWindup: AIChargeWindup(target); break;
                case PaladinState.Charge: AICharge(target); break;
                case PaladinState.Stagger: AIStagger(); break;
                case PaladinState.Slam: AISlam(target); break;
                case PaladinState.Brace: AIBrace(target); break;
                default: AIMarch(target); break;
            }
        }

        // --- Мультиплеер (Common/Systems/StageSync.cs) ---

        private StageSync _sync;
        public StageSync Sync => _sync ??= new StageSync(NPC, this);

        float IStagedNpc.StageRate { get => 1f; set { } }
        float IStagedNpc.StageStep => 1f;
        bool IStagedNpc.StageTimerLast => false;
        bool IStagedNpc.StageHidden => false;
        bool IStagedNpc.StageEndsByEvent => State == PaladinState.Charge || State == PaladinState.Slam && SubState == 1f;
        bool IStagedNpc.StageNothingToFinish => State is PaladinState.March or PaladinState.Brace or PaladinState.Stagger;
        bool IStagedNpc.StageInterrupts(float state, float subState) => false;

        void IStagedNpc.FinishStage()
        {
            // Врезался в стену на сервере, а у нас ещё бежит: звон и искры всё равно нужны
            if (State == PaladinState.Charge && Sync.NextState == (float)PaladinState.Stagger)
            {
                Stagger();
                return;
            }
            Timer = 0f;
            RunStage(Main.player[NPC.target]);
        }

        void IStagedNpc.StageAdopted() { }
        void IStagedNpc.StageSkipped(float timer) { }
        void IStagedNpc.VelocityCorrected(Vector2 delta) { }
        float IStagedNpc.MergeStageData(float local, float server) => server;

        private void UpdatePoise()
        {
            if (_riposteCooldown > 0)
                _riposteCooldown--;
            if (++_poiseIdle > PoiseDecayDelay)
                _poise = Math.Max(0f, _poise - PoiseDecay);

            // Щит на пределе — панцирь трещит: видно, что ещё чуть-чуть
            float strain = _poise / PoiseMax;
            if (!Main.dedServ && GuardUp && strain > 0.5f && Main.rand.NextFloat() < (strain - 0.5f) * 0.5f)
            {
                Dust chip = Dust.NewDustDirect(NPC.Center + new Vector2(NPC.direction * 14f - 6f, -12f), 12, 20, DustID.Stone);
                chip.velocity = new Vector2(NPC.direction * Main.rand.NextFloat(0.5f, 2f), -Main.rand.NextFloat(0.5f, 2f));
                chip.scale = 0.8f;
            }
        }

        private void UpdateStats()
        {
            NPC.defense = State == PaladinState.Stagger ? 0 : DefenseNormal;
            // Через ScaledByStrength: ваниль умножает урон на сложность один раз в SetDefaults,
            // и сырая константа каждый тик стирала бы множитель Expert/Master
            NPC.damage = NPC.GetAttackDamage_ScaledByStrength(State switch
            {
                PaladinState.Charge => ChargeContactDamage,
                PaladinState.ShieldBash when SubState >= 1f => BashContactDamage,
                PaladinState.Slam when SubState >= 1f => BashContactDamage,
                _ => ContactDamage
            });
        }

        private void ApplyGravity()
        {
            NPC.velocity.Y += Gravity;
            if (NPC.velocity.Y > MaxFallSpeed)
                NPC.velocity.Y = MaxFallSpeed;
        }

        private bool OnGround => NPC.velocity.Y == 0f || NPC.collideY;

        private void FaceTarget(Player target)
        {
            int look = Math.Sign(target.Center.X - NPC.Center.X);
            if (look == 0)
                return;
            NPC.direction = look;
            // Лист нарисован мордой ВПРАВО, а ваниль отражает спрайт при spriteDirection == 1.
            // Инверсия и есть тот самый разворот: без неё краб идёт спиной вперёд
            NPC.spriteDirection = -look;
        }

        // Ход с подскоком через уступ: свой ИИ не умеет карабкаться, а застрять
        // на первом же камне для «прёт напролом» — приговор
        private void Walk(float speed)
        {
            NPC.velocity.X = MathHelper.Lerp(NPC.velocity.X, speed, 0.2f);
            if (speed != 0f && NPC.collideX && OnGround)
                NPC.velocity.Y = -StepUpSpeed;
        }

        // --- Наступление ---

        private void AIMarch(Player target)
        {
            FaceTarget(target);
            Walk(NPC.direction * MarchSpeed * (_bereft ? BereftMarchMult : _enraged ? EnrageMarchMult : 1f));
            MarchFootsteps();

            if (Timer > 0f || _holdTicks > 0 || Main.netMode == NetmodeID.MultiplayerClient)
                return;

            ChooseAction(target);
        }

        // Веса, а не рулетка по кругу: близко — щит в лицо, средняя дистанция — таран,
        // игрок выше или далеко — прыжок. Повтор последнего действия не запрещён,
        // а ослаблен: полный запрет читается игроком так же легко, как порядок по кругу
        private void ChooseAction(Player target)
        {
            float dx = Math.Abs(target.Center.X - NPC.Center.X);
            float dy = target.Center.Y - NPC.Center.Y;
            float wounded = 1f - NPC.life / (float)NPC.lifeMax;

            float bash = dx < BashRange ? 3.2f : 0.15f;
            float charge = dx > ChargeRangeMin && dx < ChargeRangeMax && Math.Abs(dy) < 140f
                ? 2.6f + wounded * 1.6f
                : 0.4f;
            float slam = dy < -60f || dx > SlamRangeMin ? 2.2f : 0.7f;
            float march = 1f;

            if (!OnGround)
            {
                // В воздухе решать нечего — доводим шаг до земли
                EnterState(PaladinState.March, 12f);
                return;
            }

            bash *= WeightFor(PaladinState.ShieldBash);
            charge *= WeightFor(PaladinState.ChargeWindup);
            slam *= WeightFor(PaladinState.Slam);

            float roll = Main.rand.NextFloat(bash + charge + slam + march);
            if ((roll -= bash) < 0f)
                BeginBash();
            else if ((roll -= charge) < 0f)
                BeginCharge();
            else if (roll - slam < 0f)
                BeginSlam();
            else
                EnterState(PaladinState.March, MarchPause());
        }

        private int MarchPause()
        {
            int pause = Main.rand.Next(MarchMinTicks, MarchMaxTicks);
            return _bereft ? (int)(pause * BereftPauseMult) : pause;
        }

        private float WeightFor(PaladinState action) => _lastAction == action ? RepeatWeightMult : 1f;

        private void BeginBash()
        {
            _lastAction = PaladinState.ShieldBash;
            EnterState(PaladinState.ShieldBash, BashWindupTicks);
        }

        private void BeginCharge()
        {
            _lastAction = PaladinState.ChargeWindup;
            Feint = Main.rand.Next(100) < FeintChancePercent;
            EnterState(PaladinState.ChargeWindup, ChargeWindupTicks);
        }

        private void BeginSlam()
        {
            _lastAction = PaladinState.Slam;
            EnterState(PaladinState.Slam, SlamCrouchTicks);
        }

        // --- Удар щитом ---

        private void AIShieldBash(Player target)
        {
            if (SubState == 0f)
            {
                FaceTarget(target);
                Walk(NPC.direction * -0.6f);   // короткий замах назад
                if (!Main.dedServ && Timer % 6f == 0f)
                    GuardDust(2);

                if (Timer <= 0f)
                {
                    SoundEngine.PlaySound(SoundID.Item14 with { Pitch = 0.4f, Volume = 0.5f }, NPC.Center);
                    NPC.velocity.X = NPC.direction * (_riposting ? RiposteBashSpeed : BashSpeed);
                    EnterSubState(1f, BashLungeTicks);
                }
                return;
            }

            if (SubState == 1f)
            {
                if (Timer <= 0f)
                    EnterSubState(2f, BashRecoverTicks);
                return;
            }

            Walk(0f);
            if (Timer <= 0f)
            {
                _riposting = false;
                EnterState(PaladinState.March, MarchPause());
            }
        }

        // Контратака: бьют в щит в упор — короткий замах и удар щитом быстрее обычного
        private void Riposte()
        {
            _riposteCooldown = RiposteCooldownTicks;
            _riposting = true;
            _lastAction = PaladinState.ShieldBash;
            EnterState(PaladinState.ShieldBash, RiposteWindupTicks);
        }

        // --- Таран ---

        private void AIChargeWindup(Player target)
        {
            // Последние тики разворот заперт: полоса перестаёт двигаться, из неё можно уйти
            if (Timer > ChargeLockTicks)
                FaceTarget(target);
            Walk(0f);

            if (!Main.dedServ)
                ChargeWindupFx();

            if (Timer > 0f)
                return;

            // Обманка: замах был на таран, а вышел прыжок. Именно она не даёт
            // выучить «увидел рытьё — отошёл вбок»
            if (Feint)
            {
                Feint = false;
                BeginSlam();
                return;
            }

            SoundEngine.PlaySound(CrabSounds.KnightRush, NPC.Center);
            NPC.velocity.X = NPC.direction * CurrentChargeSpeed;
            EnterState(PaladinState.Charge, ChargeMaxTicks);
        }

        private float CurrentChargeSpeed => ChargeSpeed * (_blessed ? BlessedChargeMult : 1f);

        private void AICharge(Player target)
        {
            NPC.velocity.X = NPC.direction * CurrentChargeSpeed;
            if (_blessed)
                BlessedWake();

            if (!Main.dedServ)
                ChargeFx();

            // Влетел в стену — застрял. Это единственное окно, где паладин открыт целиком
            if (NPC.collideX)
            {
                Stagger();
                return;
            }

            // Проскочил мимо — тормозит сам, без наказания. Во второй фазе — разворот
            // с заносом и второй таран: увернулся от первого — не значит, что всё
            bool overshot = Math.Sign(target.Center.X - NPC.Center.X) != NPC.direction
                            && Math.Abs(target.Center.X - NPC.Center.X) > 220f;
            if (overshot || Timer <= 0f)
            {
                NPC.velocity.X *= 0.4f;
                if (Server && _enraged && !_followUp)
                {
                    _followUp = true;
                    Feint = false;
                    EnterState(PaladinState.ChargeWindup, SkidTurnTicks);
                    return;
                }
                _followUp = false;
                EnterState(PaladinState.March, MarchPause());
            }
        }

        private void Stagger()
        {
            _followUp = false;
            NPC.velocity.X = 0f;
            SoundEngine.PlaySound(CrabSounds.KnightWallHit, NPC.Center);
            if (!Main.dedServ)
                WallHitFx();
            EnterState(PaladinState.Stagger, StaggerTicks);
        }

        private void AIStagger()
        {
            Walk(0f);
            if (!Main.dedServ && Timer % 8f == 0f)
            {
                Dust daze = Dust.NewDustDirect(NPC.Top - new Vector2(NPC.width / 2f, 8f), NPC.width, 8,
                    DustID.GoldCoin);
                daze.noGravity = true;
                daze.velocity = new Vector2(Main.rand.NextFloatDirection(), -0.6f);
            }

            if (Timer <= 0f)
            {
                _guardBroken = false;
                _poise = 0f;
                EnterState(PaladinState.March, MarchPause());
            }
        }

        // Щит пробит: звон, осколки панциря, долгое оглушение
        private void GuardBreak()
        {
            _poise = 0f;
            if (!Main.dedServ)
            {
                SoundEngine.PlaySound(SoundID.Shatter with { Pitch = -0.3f }, NPC.Center);
                SoundEngine.PlaySound(SoundID.NPCHit4 with { Pitch = -0.6f, Volume = 1.2f }, NPC.Center);
                for (int i = 0; i < 26; i++)
                {
                    Dust shard = Dust.NewDustDirect(NPC.Center + new Vector2(NPC.direction * 12f - 10f, -14f), 20, 24,
                        i % 3 == 0 ? DustID.Silver : King_crab.GroundDustType(NPC.Bottom));
                    shard.velocity = new Vector2(NPC.direction * Main.rand.NextFloat(-1f, 5f), -Main.rand.NextFloat(1f, 6f));
                    shard.scale = Main.rand.NextFloat(1f, 1.8f);
                }
                ScreenShake.Punch(NPC.Center, new Vector2(NPC.direction, 0f), 5f, 8f, 14, 900f);
            }

            if (!Server)
                return;
            _guardBroken = true;
            _riposting = false;
            _followUp = false;
            NPC.velocity.X = -NPC.direction * 3f;
            EnterState(PaladinState.Stagger, GuardBreakTicks);
        }

        // Оглушение молотом — то же оглушение, что после тарана в стену: щита нет
        public bool TryEnterStun(int ticks)
        {
            _followUp = false;
            _riposting = false;
            EnterState(PaladinState.Stagger, ticks);
            return true;
        }

        // --- Клич ---

        // Вторая фаза: щит опущен (окно), клич, на середине — волны в обе стороны
        private void AIWarCry(Player target)
        {
            FaceTarget(target);
            Walk(0f);

            float elapsed = WarCryTicks - Timer;
            if (elapsed == 1f)
                SoundEngine.PlaySound(CrabSounds.KnightWarCry, NPC.Center);

            if (elapsed == WarCryBlastTick)
            {
                SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = 0.2f }, NPC.Center);
                if (!Main.dedServ)
                {
                    ScreenShake.Punch(NPC.Center, -Vector2.UnitY, 6f, 7f, 18, 1000f);
                    for (int i = 0; i < 30; i++)
                    {
                        Dust burst = Dust.NewDustDirect(NPC.Bottom - new Vector2(NPC.width, 4f), NPC.width * 2, 6, King_crab.GroundDustType(NPC.Bottom));
                        burst.velocity = new Vector2(Main.rand.NextFloatDirection() * 6f, -Main.rand.NextFloat(2f, 6f));
                        burst.scale = Main.rand.NextFloat(1.2f, 2f);
                    }
                }
                SpawnShockwaves();
            }

            if (Timer <= 0f)
                EnterState(PaladinState.March, MarchMinTicks);
        }

        private void SpawnShockwaves()
        {
            if (!Server)
                return;
            for (int side = -1; side <= 1; side += 2)
            {
                int wave = Projectile.NewProjectile(NPC.GetSource_FromAI(),
                    NPC.Bottom + new Vector2(side * 20f, -8f), new Vector2(side * 5.5f, 0f),
                    ModContent.ProjectileType<KingCrabShockwave>(), BashContactDamage / 2, 3f, Main.myPlayer);
                if (wave < Main.maxProjectiles && Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.SyncProjectile, number: wave);
            }
        }

        // --- Прыжок с накрытием ---

        private void AISlam(Player target)
        {
            if (SubState == 0f)
            {
                FaceTarget(target);
                Walk(0f);
                if (Timer > 0f)
                    return;

                // Второй прыжок связки — ниже и короче: добивание, а не новый заход
                float power = _followUp ? SecondSlamPower : 1f;
                float toTarget = target.Center.X - NPC.Center.X;
                NPC.velocity = new Vector2(MathHelper.Clamp(toTarget * 0.035f, -9f, 9f), -11f * power);
                SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = 0.2f }, NPC.Center);
                EnterSubState(1f, SlamMaxAirTicks);
                return;
            }

            // В воздухе управления нет: прыжок читается заранее и по нему уходят вбок
            // oldVelocity — скорость до столкновения: удар о потолок — не посадка
            if (NPC.velocity.Y >= 0f && NPC.oldVelocity.Y >= 0f && OnGround || Timer <= 0f)
                Land();
        }

        private void Land()
        {
            NPC.velocity.X = 0f;
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = 0.3f, Volume = 0.8f }, NPC.Center);

            SpawnShockwaves();

            if (!Main.dedServ)
                SlamLandFx();

            if (_launched)
            {
                LaunchImpact();
                if (Sync.AwaitServer())
                    return; // раньше удар о грунт повторялся каждый тик, пока не придёт пакет
                // Посадка со столба — окно: щит опущен, он приходит в себя
                if (Server)
                {
                    _followUp = false;
                    EnterState(PaladinState.Stagger, LaunchWindedTicks);
                }
                return;
            }

            // Во второй фазе за приземлением сразу второй, низкий прыжок
            if (Server && _enraged && !_followUp && !_launched)
            {
                _followUp = true;
                EnterState(PaladinState.Slam, SecondSlamCrouchTicks);
                return;
            }

            _followUp = false;
            EnterState(PaladinState.March, MarchPause());
        }

        // --- Выход на арену ---

        private float EntranceElapsed => EntranceTotalTicks - Timer;

        // Вся сцена — функция от Timer: одинакова на всех клиентах, по сети идёт только он
        private void AIEntrance(Player target)
        {
            if (Timer > 0f)
                Timer--;
            NPC.velocity = Vector2.Zero;
            FaceTarget(target);

            int elapsed = (int)EntranceElapsed;
            if (elapsed <= 1)
            {
                float ground = CrabMage.GroundBelow(NPC.Center.X, NPC.Center.Y - 40f);
                if (!float.IsNaN(ground))
                    NPC.Bottom = new Vector2(NPC.Center.X, ground);
                _sandTint = King_crab.GetGroundTint(NPC.Bottom - new Vector2(0f, 8f));
            }

            NPC.gfxOffY = EntranceOffset(elapsed);
            if (!Main.dedServ)
                EntranceFx(elapsed);

            if (Timer <= 0f && Server)
            {
                NPC.gfxOffY = 0f;
                EnterState(PaladinState.March, MarchMinTicks);
            }
        }

        // Пока положительное — под грунтом. Рывок вверх с перелётом и тяжёлая посадка
        private static float EntranceOffset(int t)
        {
            if (t < EntranceEruptTick)
                return EntranceBuriedPx;
            if (t < EntranceRiseEnd)
            {
                float u = (t - EntranceEruptTick) / (float)(EntranceRiseEnd - EntranceEruptTick);
                return MathHelper.Lerp(EntranceBuriedPx, -EntranceOvershootPx, 1f - (1f - u) * (1f - u) * (1f - u));
            }
            if (t < EntranceThumpTick)
            {
                float u = (t - EntranceRiseEnd) / (float)(EntranceThumpTick - EntranceRiseEnd);
                return MathHelper.Lerp(-EntranceOvershootPx, 0f, u * u);
            }
            return 0f;
        }

        private void EntranceFx(int t)
        {
            Vector2 ground = NPC.Bottom;
            Color sand = new(_sandTint);
            Color pale = Color.Lerp(sand, Color.White, 0.2f);
            int tileX = (int)(ground.X / 16f);
            int tileY = (int)(ground.Y / 16f);

            if (t < EntranceEruptTick)
            {
                // Трещины растут, камни подскакивают: там кто-то идёт наверх
                if (t % 5 == 0)
                {
                    int stage = t * 4 / EntranceEruptTick;
                    for (int x = -2; x <= 2; x++)
                        SoAParticles.SpawnTileCrack(tileX + x, tileY, Math.Max(0, stage - Math.Abs(x)), 160);
                    SoAParticles.SpawnClod(ground + new Vector2(Main.rand.NextFloatDirection() * 30f, -4f),
                        new Vector2(Main.rand.NextFloatDirection(), -Main.rand.NextFloat(2f, 4f)),
                        new Color(sand.ToVector3() * 0.8f), 2f + 2f * Main.rand.Next(2), Main.rand.Next(22, 34));
                }
                if (t % 2 == 0)
                    SoAParticles.SpawnGrain(ground + new Vector2(Main.rand.NextFloatDirection() * 26f, -3f),
                        new Vector2(Main.rand.NextFloatDirection(), -Main.rand.NextFloat(2f, 5f)), pale, 22);
                return;
            }

            if (t == EntranceEruptTick)
            {
                SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = 0.3f, Volume = 0.8f }, ground);
                ScreenShake.Punch(ground, -Vector2.UnitY, 5f, 7f, 14, 1100f);
                for (int i = 0; i < 14; i++)
                {
                    float spread = Main.rand.NextFloatDirection();
                    SoAParticles.SpawnClod(ground + new Vector2(spread * 26f, -6f), new Vector2(spread * 4f, -Main.rand.NextFloat(5f, 12f)),
                        new Color(sand.ToVector3() * Main.rand.NextFloat(0.65f, 0.95f)), Main.rand.NextFloat(4f, 10f), Main.rand.Next(50, 80));
                }
                for (int i = 0; i < 28; i++)
                {
                    float spread = Main.rand.NextFloatDirection();
                    SoAParticles.SpawnGrain(ground + new Vector2(spread * 24f, -4f), new Vector2(spread * 6f, -Main.rand.NextFloat(4f, 11f)), pale, Main.rand.Next(24, 42));
                }
                for (int side = -1; side <= 1; side += 2)
                    SoAParticles.SpawnCloud(ground + new Vector2(side * 24f, -14f), new Vector2(side * 2.2f, -0.2f), sand, 4, 0.9f, 38, drag: 0.92f);
            }

            if (t == EntranceThumpTick)
            {
                SoundEngine.PlaySound(CrabSounds.KnightBlock with { Pitch = -0.3f }, NPC.Center);
                SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = 0.4f, Volume = 0.55f }, ground);
                ScreenShake.Punch(ground, Vector2.UnitY, 4f, 8f, 12, 1100f);
                GuardDust(12);
                for (int side = -1; side <= 1; side += 2)
                    SoAParticles.SpawnCloud(ground + new Vector2(side * 20f, -12f), new Vector2(side * 3f, -0.1f), sand, 2, 0.9f, 30, drag: 0.92f);
            }

            if (t == EntranceCryTick)
            {
                SoundEngine.PlaySound(CrabSounds.KnightWarCry, NPC.Center);
                SoAParticles.SpawnGlint(NPC.Center + new Vector2(NPC.direction * 18f, -6f), new Color(255, 240, 215), 120f, 16);
                ScreenShake.Punch(NPC.Center, -Vector2.UnitY, 2.5f, 8f, 10, 1100f);
            }

            // Песок ссыпается с панциря, пока стоит
            if (t > EntranceRiseEnd && t < EntranceTicks - 16 && t % 2 == 0)
                SoAParticles.SpawnGrain(NPC.Top + new Vector2(Main.rand.NextFloatDirection() * 24f, 2f),
                    new Vector2(Main.rand.NextFloatDirection() * 0.5f, Main.rand.NextFloat(0.5f, 2f)), pale, Main.rand.Next(20, 32));
        }

        // Пока идёт выход, снизу туша срезается по линии грунта
        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            DrawTelegraphs(spriteBatch);
            if (State != PaladinState.Entrance)
                return true;
            if (EntranceElapsed < EntranceEruptTick)
                return false;
            if (NPC.gfxOffY > 0f)
            {
                SoAVfx.BeginClippedAbove(spriteBatch, NPC.Bottom.Y + 2f);
                _clipDraw = true;
            }
            return true;
        }

        // Глаза и раскалённая клешня светятся сами: маска поверх кадра, без учёта освещения
        private static Asset<Texture2D> _glow;

        public override void PostDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            DrawGlow(spriteBatch, screenPos);
            if (!_clipDraw)
                return;
            _clipDraw = false;
            SoAVfx.EndClipped(spriteBatch);
        }

        // Позиция и отражение — как у ванильной отрисовки кадра (низ кадра на Bottom + 4 + DrawOffsetY)
        private void DrawGlow(SpriteBatch spriteBatch, Vector2 screenPos)
        {
            if (State == PaladinState.Entrance && EntranceElapsed < EntranceEruptTick)
                return;
            _glow ??= ModContent.Request<Texture2D>(Texture + "_Glow");
            Rectangle frame = NPC.frame;
            Vector2 at = new Vector2(NPC.Center.X - frame.Width / 2f, NPC.Bottom.Y - frame.Height + 4f + DrawOffsetY + NPC.gfxOffY) - screenPos;
            SpriteEffects flip = NPC.spriteDirection == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            spriteBatch.Draw(_glow.Value, at, frame, Color.White * (1f - NPC.alpha / 255f), 0f, Vector2.Zero, NPC.scale, flip, 0f);
        }

        public override bool CanHitPlayer(Player target, ref int cooldownSlot) => State != PaladinState.Entrance;

        // --- Связки с магом: приказы отдаёт король (King_crab.Court.cs), только сервер ---

        internal bool CourtFree => State == PaladinState.March && OnGround;
        internal bool Staggered => State == PaladinState.Stagger;

        internal void HoldForOrder(int ticks) => _holdTicks = Math.Max(_holdTicks, ticks);

        // Встать в стойку и ждать мага. thenCharge — по окончании сам уходит в таран
        internal void OrderBrace(int ticks, bool thenCharge = false)
        {
            _ordered = true;
            _braceThenCharge = thenCharge;
            NPC.velocity.X = 0f;
            EnterState(PaladinState.Brace, ticks);
        }

        // Маг закончил благословение: таран быстрее и оставляет за собой воду
        internal void OrderBlessedCharge()
        {
            if (State != PaladinState.Brace)
                return;
            _blessed = true;
            StartOrderedCharge(ChargeWindupTicks / 2);
        }

        // Магу не дали докастовать: обычный таран, чтобы стойка не пропала зря
        internal void OrderPlainCharge()
        {
            if (State == PaladinState.Brace)
                StartOrderedCharge(ChargeWindupTicks / 2);
        }

        // Игрок полез к магу — паладин идёт наперехват, не дожидаясь своей очереди
        internal void OrderIntercept()
        {
            if (CourtFree)
                StartOrderedCharge(InterceptWindupTicks);
        }

        private void StartOrderedCharge(int windup)
        {
            _lastAction = PaladinState.ChargeWindup;
            Feint = false;
            EnterState(PaladinState.ChargeWindup, windup);
        }

        // Столб воды мага вышвыривает паладина: точка посадки видна всё время полёта
        internal void OrderLaunch(float landX, float landY)
        {
            if (State != PaladinState.Brace)
                return;
            _launched = true;
            _landingX = landX;
            _landingY = landY;
            NPC.velocity = new Vector2(MathHelper.Clamp((landX - NPC.Center.X) / LaunchAirTicks, -LaunchMaxSpeedX, LaunchMaxSpeedX), -LaunchLiftSpeed);
            SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = 0.2f }, NPC.Center);
            EnterState(PaladinState.Slam, SlamMaxAirTicks);
            SubState = 1f;
        }

        private void AIBrace(Player target)
        {
            FaceTarget(target);
            Walk(0f);
            if (!Main.dedServ && Timer % 5f == 0f)
                GuardDust(1);

            if (Timer > 0f || !Server)
                return;

            if (_braceThenCharge)
            {
                _braceThenCharge = false;
                StartOrderedCharge(ChargeWindupTicks);
                return;
            }
            EnterState(PaladinState.March, MarchMinTicks);
        }

        // Золотой блик на обоих — знак игроку: сейчас будет связка
        private void PlayOrderCue()
        {
            if (!_ordered)
            {
                NPC.localAI[0] = 0f;
                return;
            }
            if (NPC.localAI[0] != 0f || Main.dedServ)
                return;
            NPC.localAI[0] = 1f;
            SoAParticles.SpawnGlint(NPC.Top - new Vector2(0f, 6f), new Color(255, 215, 120), 110f, 18);
            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.3f, Volume = 0.35f }, NPC.Center);
            // Король отдаёт приказ снизу: под ногами взбрасывает золотой песок
            for (int i = 0; i < 12; i++)
                SoAParticles.SpawnEmber(NPC.Bottom + new Vector2(Main.rand.NextFloatDirection() * 22f, -3f),
                    new Vector2(Main.rand.NextFloatDirection() * 1.4f, -Main.rand.NextFloat(1.5f, 4f)), new Color(255, 205, 110), 2f, Main.rand.Next(28, 48));
        }

        // Погиб маг — паладин больше не сдерживается: клич и ярость до конца боя
        private void WatchPartner()
        {
            if (!Server)
                return;
            bool mageAlive = NPC.AnyNPCs(ModContent.NPCType<CrabMage>());
            if (_hadPartner && !mageAlive && !_bereft && State == PaladinState.March && OnGround)
            {
                _bereft = true;
                _enraged = true;
                EnterState(PaladinState.WarCry, WarCryTicks);
            }
            _hadPartner |= mageAlive;
        }

        // Благословлённый таран: за спиной из грунта бьют столбики воды, развернуться и бежать следом нельзя
        private void BlessedWake()
        {
            if (!Main.dedServ && Timer % 2f == 0f)
                SoAParticles.SpawnDroplet(NPC.Center, new Vector2(-NPC.direction * Main.rand.NextFloat(1f, 4f), -Main.rand.NextFloat(1f, 3f)),
                    new Color(150, 210, 255));

            if (!Server || Timer % BlessedWakeInterval != 0f)
                return;
            int wake = Projectile.NewProjectile(NPC.GetSource_FromAI(), NPC.Bottom - new Vector2(NPC.direction * 30f, 4f),
                new Vector2(0f, -BlessedWakeSpeed), ModContent.ProjectileType<KingCrabBubble>(),
                NPC.GetAttackDamage_ForProjectiles(BlessedWakeDamage, BlessedWakeDamage * 0.75f), 2f, Main.myPlayer, ai0: 2f);
            if (wake < Main.maxProjectiles)
            {
                Main.projectile[wake].timeLeft = BlessedWakeLife;
                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.SyncProjectile, number: wake);
            }
        }

        // Посадка после столба воды: волны, кольцо пузырей, удар всем весом
        private void LaunchImpact()
        {
            if (!Main.dedServ)
            {
                ScreenShake.Punch(NPC.Bottom, Vector2.UnitY, 7f, 7f, 18, 1100f);
                for (int i = 0; i < 26; i++)
                    SoAParticles.SpawnDroplet(NPC.Bottom - new Vector2(0f, 8f),
                        new Vector2(Main.rand.NextFloatDirection() * 7f, -Main.rand.NextFloat(3f, 10f)), new Color(150, 210, 255), 2f, Main.rand.Next(24, 42));
            }
            if (!Server)
                return;
            for (int i = 0; i < LaunchRingBubbles; i++)
            {
                Vector2 direction = -Vector2.UnitY.RotatedBy(MathHelper.Pi * (i / (LaunchRingBubbles - 1f) - 0.5f));
                int bubble = Projectile.NewProjectile(NPC.GetSource_FromAI(), NPC.Center, direction * 5.5f, ModContent.ProjectileType<KingCrabBubble>(),
                    NPC.GetAttackDamage_ForProjectiles(LaunchRingDamage, LaunchRingDamage * 0.75f), 2f, Main.myPlayer);
                if (bubble < Main.maxProjectiles && Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.SyncProjectile, number: bubble);
            }
        }

        // Телеграфы паладина — золотые шевроны вдоль грунта: удар идёт по земле и вперёд
        private void DrawTelegraphs(SpriteBatch spriteBatch)
        {
            bool windup = State == PaladinState.ChargeWindup;
            bool bash = State == PaladinState.ShieldBash && SubState == 0f;
            bool air = State == PaladinState.Slam && SubState >= 1f;
            if (windup && _windupTotal <= 0f)
                _windupTotal = Math.Max(1f, Timer + 1f);
            else if (!windup)
                _windupTotal = 0f;
            // Рамки — только у тарана (рывок) и прыжка; удар щитом читается по замаху
            if (!windup && !air)
                return;

            SoAVfx.BeginAlphaImmediate(spriteBatch);
            if (windup)
                DrawChargeLane(spriteBatch);
            else
                DrawSlamZone(spriteBatch);
            SoAVfx.EndAdditive(spriteBatch);
        }

        // Полоса тарана — от щита до точки за спиной цели. Перед броском замирает
        private void DrawChargeLane(SpriteBatch spriteBatch)
        {
            Player target = Main.player[NPC.target];
            float progress = 1f - Timer / _windupTotal;
            if (Timer > ChargeLockTicks || _laneReach <= 0f)
            {
                float reach = Math.Abs(target.Center.X - NPC.Center.X) + 220f;
                _laneReach = Math.Min(reach, CurrentChargeSpeed * ChargeMaxTicks);
            }
            float front = NPC.width * 0.5f;
            float opacity = Feint && Timer <= FeintTellTicks ? Timer / FeintTellTicks * 0.8f : Timer <= ChargeLockTicks ? 1f : 0.6f;
            SoAVfx.DrawDangerZone(spriteBatch, new Vector2(NPC.Center.X + NPC.direction * (front + _laneReach * 0.5f), NPC.Bottom.Y),
                new Vector2(_laneReach, ChargeLaneHeight), progress, opacity, style: SoAVfx.ZoneStyle.Knight, dir: NPC.direction);
        }

        // Точка посадки: столб воды задаёт её заранее, обычный прыжок считает баллистику
        private void DrawSlamZone(SpriteBatch spriteBatch)
        {
            Vector2 ground;
            float progress;
            if (_launched)
            {
                ground = new Vector2(_landingX, _landingY);
                progress = MathHelper.Clamp((SlamMaxAirTicks - Timer) / LaunchAirTicks, 0f, 1f);
            }
            else
            {
                float top = NPC.Bottom.Y;
                float landY = CrabMage.GroundBelow(NPC.Center.X, top - 8f);
                if (float.IsNaN(landY))
                    return;
                float h = Math.Max(0f, landY - top);
                float v = NPC.velocity.Y;
                float disc = v * v + 2f * Gravity * h;
                float ticks = disc <= 0f ? 0f : (-v + (float)Math.Sqrt(disc)) / Gravity;
                ground = new Vector2(NPC.Center.X + NPC.velocity.X * ticks, landY);
                progress = MathHelper.Clamp(1f - ticks / 48f, 0f, 1f);
            }
            SoAVfx.DrawDangerZone(spriteBatch, ground, new Vector2(_launched ? 170f : 120f, 70f), progress, style: SoAVfx.ZoneStyle.Knight);
        }

        // Шаги латника: ровный тяжёлый ритм, а не немое скольжение
        private void MarchFootsteps()
        {
            if (Main.dedServ || !OnGround)
                return;
            _stepTravel += Math.Abs(NPC.velocity.X);
            if (_stepTravel < StepDistance)
                return;
            _stepTravel = 0f;
            SoundEngine.PlaySound(CrabSounds.KnightStep, NPC.Bottom);
            Color sand = new(King_crab.GetGroundTint(NPC.Bottom - new Vector2(0f, 8f)));
            SoAParticles.SpawnGrain(NPC.Bottom + new Vector2(Main.rand.NextFloatDirection() * 16f, -3f),
                new Vector2(Main.rand.NextFloatDirection() * 0.6f, -Main.rand.NextFloat(0.8f, 2f)), Color.Lerp(sand, Color.White, 0.2f), Main.rand.Next(14, 22));
        }

        // Разгон: щит врезан в грунт, борозда и золотые искры летят назад
        private void ChargeWindupFx()
        {
            int age = (int)(_windupTotal - Timer);
            if (age == 2) // длину замаха запоминает отрисовка, уже после тика входа: единицы здесь не бывает
                SoundEngine.PlaySound(CrabSounds.KnightDrag, NPC.Bottom);
            if (Timer % 2f != 0f)
                return;
            Vector2 at = NPC.Bottom + new Vector2(NPC.direction * 16f, -3f);
            Color sand = new(King_crab.GetGroundTint(NPC.Bottom - new Vector2(0f, 8f)));
            SoAParticles.SpawnGrain(at, new Vector2(-NPC.direction * Main.rand.NextFloat(2f, 6f), -Main.rand.NextFloat(1f, 3f)), Color.Lerp(sand, Color.White, 0.2f), Main.rand.Next(16, 26));
            if (Timer % 4f == 0f)
                SoAParticles.SpawnEmber(at, new Vector2(-NPC.direction * Main.rand.NextFloat(1f, 3f), -Main.rand.NextFloat(0.8f, 2f)), new Color(255, 205, 110), 2f, Main.rand.Next(16, 26));

            // Обманка: щит идёт вверх, полоса гаснет — честный намёк
            if (Feint && Timer <= FeintTellTicks && Timer % 3f == 0f)
                SoAParticles.SpawnGlint(NPC.Top + new Vector2(NPC.direction * 8f, -4f), new Color(255, 225, 140), 60f, 8);
        }

        private void ChargeFx()
        {
            Color sand = new(King_crab.GetGroundTint(NPC.Bottom - new Vector2(0f, 8f)));
            Vector2 front = NPC.Bottom + new Vector2(NPC.direction * 26f, -4f);
            SoAParticles.SpawnGrain(front, new Vector2(NPC.direction * Main.rand.NextFloat(2f, 6f), -Main.rand.NextFloat(2f, 5.5f)), Color.Lerp(sand, Color.White, 0.2f), Main.rand.Next(16, 26));
            if (Timer % 3f == 0f)
                SoAParticles.SpawnCloud(NPC.Bottom + new Vector2(-NPC.direction * 18f, -10f), new Vector2(-NPC.direction * 1.2f, -0.2f), sand, 2, 0.7f, 22);
            if (_blessed || Timer % 2f == 0f)
                SoAParticles.SpawnStreak(NPC.Center + new Vector2(NPC.direction * 28f, Main.rand.NextFloat(-16f, 14f)), new Vector2(NPC.direction * Main.rand.NextFloat(9f, 13f), 0f),
                    _blessed ? new Color(150, 220, 255) : new Color(255, 215, 130), 2.4f, gravity: 0f, life: Main.rand.Next(6, 10), lengthPerSpeed: 2.2f);
        }

        // Удар в стену: звон щита и искры, отлетевшие от точки удара
        private void WallHitFx()
        {
            Vector2 at = NPC.Center + new Vector2(NPC.direction * 28f, -2f);
            ScreenShake.Punch(at, new Vector2(-NPC.direction, 0f), 5f, 8f, 16, 1100f);
            SoAParticles.SpawnGlint(at, new Color(255, 240, 200), 120f, 12);
            for (int i = 0; i < 14; i++)
                SoAParticles.SpawnStreak(at, new Vector2(-NPC.direction * Main.rand.NextFloat(2f, 8f), Main.rand.NextFloatDirection() * 4f), new Color(255, 205, 130), 2.2f,
                    gravity: 0.12f, life: Main.rand.Next(12, 22), lengthPerSpeed: 2.5f);
            Color sand = new(King_crab.GetGroundTint(NPC.Bottom - new Vector2(0f, 8f)));
            for (int i = 0; i < 12; i++)
                SoAParticles.SpawnClod(at, new Vector2(-NPC.direction * Main.rand.NextFloat(1f, 5f), -Main.rand.NextFloat(1f, 5f)), new Color(sand.ToVector3() * 0.8f), Main.rand.NextFloat(4f, 8f), Main.rand.Next(36, 60));
        }

        // Посадка: комья и пыль из-под щита, волны идут уже по снаряду
        private void SlamLandFx()
        {
            Color sand = new(King_crab.GetGroundTint(NPC.Bottom - new Vector2(0f, 8f)));
            Color pale = Color.Lerp(sand, Color.White, 0.2f);
            for (int i = 0; i < 12; i++)
            {
                float spread = Main.rand.NextFloatDirection();
                SoAParticles.SpawnClod(NPC.Bottom + new Vector2(spread * 26f, -4f), new Vector2(spread * 4.5f, -Main.rand.NextFloat(3f, 8f)),
                    new Color(sand.ToVector3() * Main.rand.NextFloat(0.65f, 0.95f)), Main.rand.NextFloat(4f, 9f), Main.rand.Next(40, 70));
            }
            for (int i = 0; i < 18; i++)
            {
                float spread = Main.rand.NextFloatDirection();
                SoAParticles.SpawnGrain(NPC.Bottom + new Vector2(spread * 24f, -3f), new Vector2(spread * 6f, -Main.rand.NextFloat(1f, 6f)), pale, Main.rand.Next(20, 36));
            }
            for (int side = -1; side <= 1; side += 2)
                SoAParticles.SpawnCloud(NPC.Bottom + new Vector2(side * 22f, -10f), new Vector2(side * 2.4f, -0.2f), sand, 2, 0.85f, 30, drag: 0.92f);
        }

        // Снаряды, влетающие в щит спереди, рикошетят в стрелка. Снаряд считает попадания
        // у своего владельца — там же его и отражаем, а сеть разносит новую скорость
        private void ReflectShots()
        {
            if (Main.dedServ)
                return;

            int front = NPC.direction;
            Rectangle shield = new((int)(front == 1 ? NPC.Right.X - 8f : NPC.Left.X - ShieldReach),
                (int)NPC.Top.Y - 6, ShieldReach + 8, NPC.height + 6);

            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile shot = Main.projectile[i];
                if (!shot.active || shot.owner != Main.myPlayer || !shot.CanBeReflected())
                    continue;
                // Летит в лицо щиту, а не догоняет со спины и не падает сверху отвесно
                if (Math.Sign(shot.velocity.X) != -front || Math.Abs(shot.velocity.X) < Math.Abs(shot.velocity.Y) * 0.35f)
                    continue;

                // За тик быстрый снаряд может перескочить щит — проверяем и точку через тик
                Rectangle now = shot.Hitbox;
                Rectangle next = now;
                next.Offset((int)shot.velocity.X, (int)shot.velocity.Y);
                if (!shield.Intersects(now) && !shield.Intersects(next))
                    continue;

                NPC.ReflectProjectile(shot);
                shot.netUpdate = true;
                GuardDust(3);
            }
        }

        // --- Служебное ---

        private void EnterState(PaladinState state, float duration)
        {
            if (Sync.Intercept(decision: true))
                return;
            // Приказ выполнен или сорван: таран и полёт несут флаги до своего конца
            if (state is PaladinState.March or PaladinState.Stagger or PaladinState.WarCry or PaladinState.ShieldBash)
            {
                _ordered = false;
                _blessed = false;
                _launched = false;
                _braceThenCharge = false;
            }
            State = state;
            Timer = duration;
            SubState = 0f;
            Sync.Changed();
        }

        private void EnterSubState(float subState, float duration)
        {
            if (Sync.Intercept(decision: false))
                return;
            SubState = subState;
            Timer = duration;
            Sync.Changed();
        }

        private void GuardDust(int count)
        {
            for (int i = 0; i < count; i++)
            {
                Dust spark = Dust.NewDustDirect(NPC.Center + new Vector2(NPC.direction * 18f, -4f),
                    6, 12, DustID.Silver);
                spark.noGravity = true;
                spark.velocity = new Vector2(NPC.direction * Main.rand.NextFloat(0.5f, 2f), Main.rand.NextFloatDirection());
            }
        }

        // --- Урон по паладину ---

        // Щит закрывает ту сторону, куда паладин смотрит. Заходить приходится за спину,
        // а он всё время разворачивается — отсюда и вся возня вокруг него.
        // Удар спереди — тот, чья отдача толкает паладина назад, против взгляда
        private bool HitsShield(int hitDirection) => GuardUp && hitDirection == -NPC.direction;

        public override void ModifyIncomingHit(ref NPC.HitModifiers modifiers)
        {
            if (State == PaladinState.Stagger)
            {
                modifiers.FinalDamage *= StaggerDamageMult;
                return;
            }

            if (HitsShield(modifiers.HitDirection))
                modifiers.FinalDamage *= GuardDamageMult;
        }

        // Зовётся на всех сторонах с одним и тем же ударом: стойкость у всех одинаковая,
        // а решения (пробой, контратака) принимает сервер
        private void OnShieldHit(NPC.HitInfo hit)
        {
            _poise += hit.SourceDamage;
            _poiseIdle = 0;

            if (!Main.dedServ)
            {
                GuardDust(6);
                SoundEngine.PlaySound(CrabSounds.KnightBlock, NPC.Center);
            }

            // Тяжёлый удар в щит всё-таки качает паладина: полностью глухая стена
            // не даёт игроку обратной связи, что он вообще что-то делает
            if (hit.Damage >= GuardBreakThreshold && State == PaladinState.March)
                NPC.velocity.X -= NPC.direction * 1.5f;

            if (_poise >= PoiseMax)
            {
                GuardBreak();
                return;
            }

            Player target = Main.player[NPC.target];
            if (Server && _riposteCooldown <= 0 && State == PaladinState.March && OnGround
                && target.active && Vector2.Distance(target.Center, NPC.Center) < RiposteRange)
            {
                if (!Main.dedServ)
                    SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Pitch = 0.3f }, NPC.Center);
                Riposte();
            }
        }

        // Кадр выбирается стейтом, а не скоростью: именно по нему игрок читает,
        // что паладин собрался делать, ещё до того как начал двигаться
        public override void FindFrame(int frameHeight)
        {
            if (Main.npcFrameCount[Type] < FullSheetFrames)
            {
                LegacyFrame(frameHeight);
                return;
            }

            SheetClip clip = ClipForState(out bool walking);
            if (clip.Start != _clipStart)
            {
                _clipStart = clip.Start;
                NPC.frameCounter = 0;   // новый клип начинается с первого кадра
            }

            // Ход отсчитывается скоростью, всё остальное — тиками: иначе шаг
            // живёт отдельно от ног и краб «плывёт»
            double delta = walking ? Math.Abs(NPC.velocity.X) * 0.55 : 1.0;
            NPC.frame.Y = clip.Advance(ref NPC.frameCounter, delta) * frameHeight;
        }

        private SheetClip ClipForState(out bool walking)
        {
            walking = false;

            switch (State)
            {
                case PaladinState.Entrance:
                    return EntranceElapsed < EntranceThumpTick ? ClipRise : EntranceElapsed < EntranceTicks ? ClipChargeWindup : ClipIdle;

                case PaladinState.Brace:
                    return ClipBashWindup;

                case PaladinState.Stagger:
                    return ClipStagger;

                case PaladinState.ChargeWindup:
                case PaladinState.WarCry:
                    return ClipChargeWindup;

                case PaladinState.Charge:
                    return ClipCharge;

                case PaladinState.ShieldBash:
                    return SubState == 0f ? ClipBashWindup : ClipBashHit;

                case PaladinState.Slam:
                    if (SubState == 0f)
                        return ClipRise;   // присед перед прыжком берёт первый кадр взлёта
                    return NPC.velocity.Y < 0f ? ClipRise : ClipFall;

                default:
                    if (!OnGround)
                        return NPC.velocity.Y < 0f ? ClipRise : ClipFall;
                    if (Math.Abs(NPC.velocity.X) < 0.15f)
                        return ClipIdle;
                    walking = true;
                    return ClipWalk;
            }
        }

        // Пока лист короткий (6 кадров), работаем по-старому: 0 стойка, 1-5 ход
        private void LegacyFrame(int frameHeight)
        {
            if (State == PaladinState.Stagger || (State == PaladinState.Slam && SubState >= 1f)
                || Math.Abs(NPC.velocity.X) < 0.1f)
            {
                NPC.frameCounter = 0;
                NPC.frame.Y = 0;
                return;
            }

            NPC.frameCounter += Math.Abs(NPC.velocity.X) * 0.3;
            if (NPC.frameCounter > 1000)
                NPC.frameCounter = 0;

            int index = 1 + (int)NPC.frameCounter % (LegacySheetFrames - 1);
            NPC.frame.Y = index * frameHeight;
        }

        public override Color? GetAlpha(Color drawColor)
        {
            // Вылез из песка — припорошен, песок постепенно ссыпается
            if (State == PaladinState.Entrance)
            {
                float dusty = 0.55f * MathHelper.Clamp((EntranceTicks - EntranceElapsed) / (EntranceTicks - EntranceEruptTick), 0f, 1f);
                return Color.Lerp(drawColor, drawColor.MultiplyRGB(new Color(_sandTint)), dusty);
            }

            // Заряжен магом: голубой, а не красный — видно, что это особый таран
            if (_blessed && State is PaladinState.ChargeWindup or PaladinState.Charge)
                return Color.Lerp(drawColor, new Color(130, 205, 255), 0.55f);

            if (State == PaladinState.Brace)
                return Color.Lerp(drawColor, new Color(255, 225, 150), 0.25f);

            // Разгон подсвечивается красным: это единственная атака, от которой
            // нельзя увернуться уже после старта
            if (State == PaladinState.ChargeWindup || State == PaladinState.Charge)
            {
                float pulse = 0.5f + 0.5f * (float)Math.Sin(Main.GameUpdateCount * 0.35f);
                return Color.Lerp(drawColor, new Color(255, 210, 110), 0.45f * pulse);
            }

            // Замах контратаки вспыхивает белым — короткое, но честное предупреждение
            if (_riposting && State == PaladinState.ShieldBash && SubState == 0f)
                return Color.Lerp(drawColor, Color.White, 0.55f);

            // Клич — накаляется
            if (State == PaladinState.WarCry)
                return Color.Lerp(drawColor, new Color(255, 120, 60), 0.5f);

            // В оглушении бледнеет — видно, что щита нет; щит пробит — бледнеет сильнее
            if (State == PaladinState.Stagger)
                return Color.Lerp(drawColor, new Color(190, 200, 230), _guardBroken ? 0.6f : 0.4f);

            return drawColor;
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (NPC.life > 0 && HitsShield(hit.HitDirection))
                OnShieldHit(hit);

            if (Main.netMode == NetmodeID.Server || NPC.life > 0)
                return;

            for (int i = 0; i < 20; i++)
            {
                Dust d = Dust.NewDustDirect(NPC.position, NPC.width, NPC.height, DustID.RedTorch);
                d.velocity = new Vector2(Main.rand.NextFloatDirection() * 4f, -Main.rand.NextFloat(1f, 4f));
                d.noGravity = true;
            }

            // Кадр рисует ваниль (DrawOffsetY -4: низ кадра на ступнях), PNG смотрит вправо, отражён при spriteDirection 1
            BodyGores.Burst(NPC, "CrabKnight", BodyGores.CrabKnight, NPC.Bottom + new Vector2(0f, NPC.gfxOffY),
                new Vector2(34f, 48f), 68, NPC.spriteDirection == 1, hit);
        }

        public override void SendExtraAI(System.IO.BinaryWriter writer)
        {
            Sync.Write(writer);
            CrabPlayerScaling.Write(NPC, writer);
            writer.Write((byte)_lastAction);
            writer.Write((byte)((_enraged ? 1 : 0) | (_followUp ? 2 : 0) | (_riposting ? 4 : 0) | (_guardBroken ? 8 : 0)
                | (_ordered ? 16 : 0) | (_blessed ? 32 : 0) | (_launched ? 64 : 0) | (_bereft ? 128 : 0)));
            writer.Write(_landingX);
            writer.Write(_landingY);
        }

        public override void ReceiveExtraAI(System.IO.BinaryReader reader)
        {
            Sync.Read(reader);
            CrabPlayerScaling.Read(NPC, reader);
            _lastAction = (PaladinState)reader.ReadByte();
            byte flags = reader.ReadByte();
            _enraged = (flags & 1) != 0;
            _followUp = (flags & 2) != 0;
            _riposting = (flags & 4) != 0;
            _guardBroken = (flags & 8) != 0;
            _ordered = (flags & 16) != 0;
            _blessed = (flags & 32) != 0;
            _launched = (flags & 64) != 0;
            _bereft = (flags & 128) != 0;
            _landingX = reader.ReadSingle();
            _landingY = reader.ReadSingle();
            Sync.Resolve();
        }
    }
}
