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
using SoADev.Content.Projectiles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Краб-маг: вторая половина свиты. Сам почти не бьёт и мрёт быстро, но держит
    // дистанцию, уходит в песок при сближении и прячется за спину паладина.
    // Вся связка строится на конфликте: пока разбираешь щит паладина, маг бьёт
    // сверху; пока гонишься за магом, паладин догоняет тараном.
    // Связки с паладином отдаёт король из-под земли (King_crab.Court.cs).
    public class CrabMage : ModNPC, IStagedNpc
    {
        // Спрайт лежит в Court/ рядом с кодом, а неймспейс общий с королём — см. STRUCTURE.md
        public override string Texture => "SoADev/Content/NPCs/Bosses/KingCrab/Court/CrabMage";

        private enum MageState
        {
            Drift,     // держит дистанцию и ищет укрытие за паладином
            Volley,    // веер самонаводящихся пузырей
            Geyser,    // столб воды из грунта под игроком
            Blink,     // уход в песок и всплытие поодаль
            Channel,   // благословляет таран паладина: можно сбить уроном
            Dazed,     // каст сорван: стоит открытый
            Entrance   // выход на арену: столб воды поднимает его, он опускается на песок
        }

        internal const float EntranceAi = (float)MageState.Entrance;

        // ---------- Статы ----------
        private const int LifeMax = 320;
        private const int DefenseNormal = 4;
        private const int ContactDamage = 14;
        private const int BubbleDamage = 14;
        private const int GeyserDamage = 20;

        // ---------- Дистанция ----------
        private const float PreferredRange = 300f;
        private const float RangeTolerance = 70f;
        private const float PanicRange = 150f;    // ближе этого — уходит в песок
        private const float CoverOffset = 110f;   // насколько прячется за паладина
        private const float DriftSpeed = 2.6f;
        private const float Gravity = 0.35f;
        private const float MaxFallSpeed = 11f;
        private const float StepUpSpeed = 6f;     // подскок через стену выше MaxStepUp
        private const float MaxStepUp = 36f;      // уступ до двух блоков проходит шагом, не упираясь
        private const float StepVisualDecay = 0.65f;

        // ---------- Тайминги ----------
        private const int DriftMinTicks = 80;
        private const int DriftMaxTicks = 150;
        private const int VolleyWindupTicks = 26;
        private const int VolleyShotGap = 7;
        private const int VolleyShots = 4;
        private const int GeyserTelegraphTicks = 42;
        private const int GeyserColumnTicks = 30;
        private const int BlinkFrames = 8;
        private const int BlinkOutFrameTicks = 4;
        private const int BlinkInFrameTicks = 3;
        private const int BlinkKnockedFrameTicks = 2;
        private const int BlinkOutTicks = BlinkFrames * BlinkOutFrameTicks;
        private const int BlinkInTicks = BlinkFrames * BlinkInFrameTicks;
        private const int BlinkCooldownTicks = 150;
        private const int BlinkHitLockTicks = 60;   // столько после удара не может нырнуть
        private const int StaffHitTick = 15;        // посох входит в песок (кадр 27)
        private const int StaffPlantTicks = 25;
        private const int StaffPullTicks = 12;

        // ---------- Геометрия способностей ----------
        private const float VolleySpread = 0.42f;
        private const float VolleySpeed = 7f;
        private const float BlinkMinDistance = 320f;
        private const float BlinkMaxDistance = 470f;
        private const int BlessDrainTicks = 44;       // отдал силу паладину: стоит пустой, окно ответить

        // ---------- Выход на арену ----------
        public const int EntranceTicks = 100;
        // Построение: сцена выхода кончилась, а в бой свита идёт не сразу — стоит неуязвимая и не бьёт,
        // чтобы игрок успел разглядеть, кто вышел и где: 1.5 с (всего ~3.2 с от появления)
        public const int MusterTicks = 90;
        public const int EntranceTotalTicks = EntranceTicks + MusterTicks;
        private const int EntranceGeyserTick = 44;
        private const int EntranceLiftEnd = 56;
        private const int EntranceHoverEnd = 78;
        private const int EntranceLandTick = 92;
        private const float EntranceBuriedPx = 40f;
        private const float EntranceHoverPx = 96f;
        private const int EntranceColumnTicks = 30;
        private static readonly Vector3 WaterTint = new(0.55f, 0.82f, 1f);

        // ---------- Связки с паладином ----------
        internal const int BlessChannelTicks = 54;
        private const int ChannelBreakDamage = 50;  // сколько урона сбивает благословение
        private const int DazedTicks = 80;
        private const float DazedDamageMult = 1.4f;
        internal const int CorridorColumnTicks = 60;
        internal const float CorridorHalfWidth = 170f;
        internal const int RicochetShots = 4;
        private const int RicochetGap = 14;
        internal const int RicochetTicks = VolleyWindupTicks + RicochetShots * RicochetGap;
        private const float RicochetSpread = 0.3f;
        internal const int LaunchTelegraphTicks = GeyserTelegraphTicks;
        private const int CoverFireTicks = 14;      // паладин оглушён — стреляет почти сразу
        private const int AloneShots = 6;
        private const float AlonePauseMult = 0.6f;
        private const float AloneSecondGeyser = 130f;

        // ---------- Лист ----------
        private const int FullSheetFrames = 39;   // полный лист мага, раскладка — клипы ниже

        private static readonly SheetClip ClipIdle = new(0, 2, 14);
        private static readonly SheetClip ClipWalk = new(2, 6, 6);
        private static readonly SheetClip ClipCastWindup = new(8, 3, 8, loop: false);
        private static readonly SheetClip ClipCastShot = new(11, 2, 5, loop: false);
        private static readonly SheetClip ClipChannel = new(13, 3, 7);
        private const int BlinkFirstFrame = 16;   // 8 кадров погружения, кадр берётся из Timer
        private static readonly SheetClip ClipStaffPlant = new(24, 5, StaffPlantTicks / 5, loop: false);
        private static readonly SheetClip ClipStaffHold = new(29, 4, 6);
        private static readonly SheetClip ClipStaffPull = new(33, 3, StaffPullTicks / 3, loop: false);
        private static readonly SheetClip ClipDazed = new(36, 3, 9);

        private int _clipStart = -1;

        private MageState State
        {
            get => (MageState)(int)NPC.ai[0];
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

        // Точка гейзера по X: считается один раз на телеграфе, чтобы столб не ездил
        // за игроком — иначе от него нельзя уйти
        private float StateData
        {
            get => NPC.ai[3];
            set => NPC.ai[3] = value;
        }

        private int _blinkCooldown;
        private int _hitLock;         // недавно били: нырять нельзя, а начатый нырок срывается
        private float _geyserGroundY;

        // Точка выхода из песка — заранее, по ней видно, куда он уйдёт
        private float _blinkX;
        private float _blinkY;

        // Второй столб и длина столбов: коридор и одиночество
        private float _geyserX2;
        private float _geyserGroundY2;
        private int _columnTicks = GeyserColumnTicks;

        private bool _ordered;        // сейчас выполняет приказ короля
        private bool _ricochet;       // залп идёт в щит паладина
        private bool _launchOrder;    // столб вышвырнет паладина
        private bool _alone;          // паладин погиб: маг злее и быстрее
        private bool _hadPartner;
        private bool _coverFired;     // прикрывающий выстрел за это оглушение уже был
        private int _holdTicks;
        private int _channelDamage;
        private bool _clipDraw;

        public override void SetStaticDefaults()
        {
            // Считаем кадры по файлу — тем же способом, что паладин: короткий лист
            // уходит в LegacyFrame, а не читает кадры за его краем
            Main.npcFrameCount[Type] = CrabKnight.CountSheetFrames(Texture);
            NPCID.Sets.NPCBestiaryDrawModifiers hide = new() { Hide = true };
            NPCID.Sets.NPCBestiaryDrawOffset.Add(Type, hide);
        }

        public override void SetDefaults()
        {
            NPC.width = 44;
            NPC.height = 34;
            DrawOffsetY = -4f;

            NPC.damage = ContactDamage;
            NPC.defense = DefenseNormal;
            NPC.lifeMax = LifeMax;
            NPC.knockBackResist = 0.35f;
            NPC.aiStyle = -1;
            NPC.noGravity = true;
            NPC.HitSound = SoundID.NPCHit1;
            NPC.DeathSound = SoundID.NPCDeath1;
            NPC.value = Item.buyPrice(silver: 10);
            NPC.lavaImmune = true;
        }

        public override void OnSpawn(Terraria.DataStructures.IEntitySource source) => CrabPlayerScaling.Apply(NPC);

        public override void AI()
        {
            Sync.Tick(); // стадия, которую прислал сервер
            // Разворотом заведует только FaceTarget: ванильный faceTarget затирает инверсию
            NPC.TargetClosest(false);
            Player target = Main.player[NPC.target];
            if (!target.active || target.dead)
            {
                NPC.EncourageDespawn(30);
                ApplyGravity();
                return;
            }

            // Как и у паладина: нет короля — торопим деспавн, но ИИ продолжает работать,
            // иначе призванный в одиночку маг зависает и не падает на землю
            if (!NPC.AnyNPCs(ModContent.NPCType<King_crab>()))
                NPC.EncourageDespawn(30);

            NPC.dontTakeDamage = State == MageState.Entrance;
            if (State == MageState.Entrance)
            {
                AIEntrance(target);
                return;
            }

            if (_blinkCooldown > 0)
                _blinkCooldown--;
            if (_hitLock > 0)
                _hitLock--;
            if (Timer > 0f)
                Timer--;
            if (_holdTicks > 0)
                _holdTicks--;
            PlayOrderCue();

            NPC.defense = DefenseNormal;
            FaceTarget(target);

            if (State != MageState.Blink)
            {
                ApplyGravity();
                NPC.alpha = 0; // конец нырка мог не доиграть: иначе маг остался бы невидимкой
            }

            if (!Sync.Awaiting)
                RunStage(target);
            else if (State != MageState.Blink)
                Walk(0f); // клиент доиграл стадию и ждёт, что назовёт сервер

            NPC.gfxOffY *= StepVisualDecay;
            if (State != MageState.Blink)
                NPC.gfxOffY += SoAPhysics.TryStepUp(NPC, MaxStepUp); // ступенька — шагом, а не прыжком
        }

        private void RunStage(Player target)
        {
            switch (State)
            {
                case MageState.Volley: AIVolley(target); break;
                case MageState.Geyser: AIGeyser(target); break;
                case MageState.Blink: AIBlink(target); break;
                case MageState.Channel: AIChannel(); break;
                case MageState.Dazed: AIDazed(); break;
                default: AIDrift(target); break;
            }
        }

        // --- Мультиплеер (Common/Systems/StageSync.cs) ---

        private StageSync _sync;
        public StageSync Sync => _sync ??= new StageSync(NPC, this);

        float IStagedNpc.StageRate { get => 1f; set { } }
        float IStagedNpc.StageStep => 1f;
        bool IStagedNpc.StageTimerLast => false;
        bool IStagedNpc.StageHidden => State == MageState.Blink && SubState == 1f; // вынырнет уже в новом месте
        bool IStagedNpc.StageEndsByEvent => false;
        bool IStagedNpc.StageNothingToFinish => State is MageState.Drift or MageState.Dazed or MageState.Channel;
        bool IStagedNpc.StageInterrupts(float state, float subState)
            => state == (float)MageState.Dazed || state == (float)MageState.Blink && subState == 2f; // сбили

        void IStagedNpc.FinishStage()
        {
            Timer = 0f;
            RunStage(Main.player[NPC.target]);
        }

        void IStagedNpc.StageAdopted()
        {
            if (State == MageState.Channel)
                _channelDamage = 0; // OrderBless обнуляет только на сервере
        }

        void IStagedNpc.StageSkipped(float timer) { }
        void IStagedNpc.VelocityCorrected(Vector2 delta) { }
        float IStagedNpc.MergeStageData(float local, float server) => server;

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
            // Лист нарисован мордой вправо, ваниль отражает при spriteDirection == 1
            NPC.spriteDirection = -look;
        }

        private void Walk(float speed)
        {
            NPC.velocity.X = MathHelper.Lerp(NPC.velocity.X, speed, 0.15f);
            if (speed != 0f && NPC.collideX && OnGround)
                NPC.velocity.Y = -StepUpSpeed;
        }

        // --- Дистанция и укрытие ---

        private void AIDrift(Player target)
        {
            float desiredX = DesiredX(target);
            float delta = desiredX - NPC.Center.X;
            Walk(Math.Abs(delta) < 24f ? 0f : Math.Sign(delta) * DriftSpeed);

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            WatchPartner();

            // Игрок в упор — уходим в песок, не дожидаясь конца паузы, а паладин идёт наперехват.
            // Под ударами не уйти: успел достать — маг остаётся на поверхности
            if (Vector2.Distance(target.Center, NPC.Center) < PanicRange && _blinkCooldown <= 0 && _hitLock <= 0 && OnGround)
            {
                (NearestPaladin()?.ModNPC as CrabKnight)?.OrderIntercept();
                PickBlinkSpot(target);
                EnterState(MageState.Blink, BlinkOutTicks);
                return;
            }

            CoverStaggeredPaladin();

            if (Timer > 0f || _holdTicks > 0)
                return;

            // Гейзер требует, чтобы игрок стоял на грунте: по летящему он не попадает
            bool grounded = target.velocity.Y == 0f;
            if (grounded && Main.rand.NextBool(2))
                BeginGeyser(target);
            else
                EnterState(MageState.Volley, VolleyWindupTicks);
        }

        // Маг жмётся за паладина: если гвардеец жив, стоим по другую сторону от него.
        // Отсюда всё поведение связки — игрок не может бить обоих одновременно
        private float DesiredX(Player target)
        {
            NPC guard = NearestPaladin();
            if (guard != null)
            {
                float side = Math.Sign(guard.Center.X - target.Center.X);
                if (side == 0f)
                    side = 1f;
                return guard.Center.X + side * CoverOffset;
            }

            float away = Math.Sign(NPC.Center.X - target.Center.X);
            if (away == 0f)
                away = NPC.direction;

            float distance = Math.Abs(NPC.Center.X - target.Center.X);
            if (distance < PreferredRange - RangeTolerance)
                return target.Center.X + away * PreferredRange;
            if (distance > PreferredRange + RangeTolerance)
                return target.Center.X + away * PreferredRange;
            return NPC.Center.X;
        }

        private NPC NearestPaladin()
        {
            int type = ModContent.NPCType<CrabKnight>();
            NPC best = null;
            float bestDistance = float.MaxValue;

            foreach (NPC other in Main.ActiveNPCs)
            {
                if (other.type != type)
                    continue;
                float distance = Vector2.DistanceSquared(other.Center, NPC.Center);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = other;
                }
            }
            return best;
        }

        // --- Пузырьковый веер ---

        private void AIVolley(Player target)
        {
            Walk(0f);

            if (SubState == 0f)
            {
                if (!Main.dedServ && Timer % 2f == 0f)
                {
                    // Пыль сходится к клешне — видно, что маг набирает залп
                    Vector2 muzzle = Muzzle();
                    Vector2 offset = Main.rand.NextVector2CircularEdge(40f, 40f);
                    Dust gather = Dust.NewDustPerfect(muzzle + offset, DustID.Water, -offset * 0.06f);
                    gather.noGravity = true;
                }
                Lighting.AddLight(Muzzle(), 0.15f, 0.3f, 0.5f);

                if (Timer <= 0f)
                {
                    SoundEngine.PlaySound(CrabSounds.MageVolley, NPC.Center);
                    EnterSubState(1f, VolleyShotGap);
                }
                return;
            }

            if (Timer > 0f)
                return;

            if (_ricochet)
            {
                RicochetShot(target);
            }
            else if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                int shot = (int)StateData;
                float t = ShotsNow <= 1 ? 0.5f : shot / (float)(ShotsNow - 1);
                float spread = MathHelper.Lerp(-VolleySpread, VolleySpread, t);
                Vector2 muzzle = Muzzle();
                Vector2 direction = (target.Center - muzzle).SafeNormalize(new Vector2(NPC.direction, 0f));

                int bubble = Projectile.NewProjectile(NPC.GetSource_FromAI(), muzzle,
                    direction.RotatedBy(spread) * VolleySpeed,
                    ModContent.ProjectileType<KingCrabBubble>(), ProjDamage(BubbleDamage), 2f, Main.myPlayer,
                    ai0: 1f);   // режим 1: слабое самонаведение
                if (bubble < Main.maxProjectiles && Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.SyncProjectile, number: bubble);
            }

            StateData++;
            if (StateData >= ShotsNow)
                EnterState(MageState.Drift, DriftPause());
            else if (!Sync.Intercept(decision: false))
            {
                Timer = _ricochet ? RicochetGap : VolleyShotGap;
                Sync.Changed();
            }
        }

        private Vector2 Muzzle() => NPC.Center + new Vector2(NPC.direction * 20f, -10f);

        private int ShotsNow => _ricochet ? RicochetShots : _alone ? AloneShots : VolleyShots;

        private int DriftPause()
        {
            int pause = Main.rand.Next(DriftMinTicks, DriftMaxTicks);
            return _alone ? (int)(pause * AlonePauseMult) : pause;
        }

        // --- Гейзер ---

        private void BeginGeyser(Player target)
        {
            StateData = target.Center.X;
            _geyserGroundY = GroundBelow(target.Center.X, target.Bottom.Y);
            _geyserX2 = 0f;
            _columnTicks = GeyserColumnTicks;
            // Один остался — второй столб с той стороны, куда игрок бежит
            if (_alone)
            {
                float side = target.velocity.X == 0f ? NPC.direction : Math.Sign(target.velocity.X);
                _geyserX2 = target.Center.X + side * AloneSecondGeyser;
                _geyserGroundY2 = GroundBelow(_geyserX2, target.Bottom.Y - 60f);
                if (float.IsNaN(_geyserGroundY2))
                    _geyserX2 = 0f;
            }
            EnterState(MageState.Geyser, GeyserTelegraphTicks);
            SpawnGeyser(StateData, _geyserGroundY, _columnTicks);
            if (_geyserX2 != 0f)
                SpawnGeyser(_geyserX2, _geyserGroundY2, _columnTicks);
            // SubState 0 = телеграф; точка уже зафиксирована и за игроком не поедет
        }

        private void AIGeyser(Player target)
        {
            Walk(0f);
            if (!Main.dedServ)
                StaffFx();

            if (SubState == 0f)
            {
                if (Timer <= 0f)
                {
                    // Столб бьёт под паладином — и вышвыривает его туда, где сейчас игрок
                    if (_launchOrder && Main.netMode != NetmodeID.MultiplayerClient)
                    {
                        _launchOrder = false;
                        float landY = GroundBelow(target.Center.X, target.Center.Y - 60f);
                        (NearestPaladin()?.ModNPC as CrabKnight)?.OrderLaunch(target.Center.X, float.IsNaN(landY) ? target.Bottom.Y : landY);
                    }
                    EnterSubState(1f, _columnTicks);
                }
                return;
            }

            if (Timer <= 0f)
                EnterState(MageState.Drift, DriftPause());
        }

        // Посох входит в песок, пока стоит — у основания бьёт вода, на выходе летит песок
        private void StaffFx()
        {
            Vector2 foot = NPC.Bottom + new Vector2(NPC.direction * 24f, -4f);
            if (SubState == 0f && Timer == GeyserTelegraphTicks - StaffHitTick)
            {
                SoundEngine.PlaySound(CrabSounds.GroundCrack, foot);
                ScreenShake.Punch(foot, Vector2.UnitY, 1.5f, 8f, 8, 700f);
                SoAParticles.SpawnGlint(foot - new Vector2(0f, 24f), new Color(190, 235, 255), 90f, 10);
                StaffSand(foot, 10);
                for (int i = 0; i < 8; i++)
                    SoAParticles.SpawnDroplet(foot, new Vector2(Main.rand.NextFloatDirection() * 2.5f, -Main.rand.NextFloat(2f, 5f)),
                        new Color(150, 220, 255), 2f, Main.rand.Next(18, 30));
                return;
            }

            bool planted = SubState == 0f ? Timer < GeyserTelegraphTicks - StaffHitTick : Timer > StaffPullTicks;
            if (planted && Timer % 5f == 0f)
                SoAParticles.SpawnDroplet(foot + new Vector2(Main.rand.NextFloatDirection() * 6f, 0f),
                    new Vector2(Main.rand.NextFloatDirection(), -Main.rand.NextFloat(1.5f, 3.5f)), new Color(150, 220, 255), 2f, Main.rand.Next(14, 24));
            if (SubState != 0f && Timer == StaffPullTicks - 4f)
                StaffSand(foot, 6);
        }

        private static void StaffSand(Vector2 foot, int count)
        {
            int type = King_crab.GroundDustType(foot + new Vector2(0f, 4f));
            for (int i = 0; i < count; i++)
            {
                Dust sand = Dust.NewDustDirect(foot - new Vector2(6f, 4f), 12, 6, type);
                sand.velocity = new Vector2(Main.rand.NextFloatDirection() * 2.2f, -Main.rand.NextFloat(1f, 3.5f));
                sand.scale = Main.rand.NextFloat(0.9f, 1.4f);
            }
        }

        // Столб теперь один снаряд на весь цикл: предупреждение, подъём, спад — всё у него
        private void SpawnGeyser(float x, float groundY, int columnTicks)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || float.IsNaN(groundY))
                return;
            int column = Projectile.NewProjectile(NPC.GetSource_FromAI(), new Vector2(x, groundY - KingCrabGeyser.HitHeight / 2f), Vector2.Zero,
                ModContent.ProjectileType<KingCrabGeyser>(), ProjDamage(GeyserDamage), 3f, Main.myPlayer, GeyserTelegraphTicks, columnTicks);
            if (column < Main.maxProjectiles && Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.SyncProjectile, number: column);
        }

        // --- Связки с паладином: приказы отдаёт король (King_crab.Court.cs), только сервер ---

        internal bool CourtFree => State == MageState.Drift && OnGround && NPC.alpha == 0;

        internal void HoldForOrder(int ticks) => _holdTicks = Math.Max(_holdTicks, ticks);

        // Благословляет таран паладина. Каст открытый: собьёшь — маг поплыл, таран обычный
        internal void OrderBless()
        {
            _ordered = true;
            _channelDamage = 0;
            EnterState(MageState.Channel, BlessChannelTicks);
        }

        // Столб под паладином: на выходе он вышвырнет его на игрока
        internal void OrderGeyserUnder(NPC guard)
        {
            _ordered = true;
            _launchOrder = true;
            StateData = guard.Center.X;
            _geyserGroundY = GroundBelow(guard.Center.X, guard.Center.Y - 20f);
            _geyserX2 = 0f;
            _columnTicks = GeyserColumnTicks;
            EnterState(MageState.Geyser, GeyserTelegraphTicks);
            SpawnGeyser(StateData, _geyserGroundY, _columnTicks);
        }

        // Два столба по бокам игрока — коридор, по которому идёт таран
        internal void OrderCorridor(Player target)
        {
            _ordered = true;
            float groundLeft = GroundBelow(target.Center.X - CorridorHalfWidth, target.Center.Y - 80f);
            float groundRight = GroundBelow(target.Center.X + CorridorHalfWidth, target.Center.Y - 80f);
            StateData = target.Center.X - CorridorHalfWidth;
            _geyserGroundY = float.IsNaN(groundLeft) ? target.Bottom.Y : groundLeft;
            _geyserX2 = target.Center.X + CorridorHalfWidth;
            _geyserGroundY2 = float.IsNaN(groundRight) ? target.Bottom.Y : groundRight;
            _columnTicks = CorridorColumnTicks;
            EnterState(MageState.Geyser, GeyserTelegraphTicks);
            SpawnGeyser(StateData, _geyserGroundY, _columnTicks);
            SpawnGeyser(_geyserX2, _geyserGroundY2, _columnTicks);
        }

        // Столб-стена у одного края кармана: тиски короля
        internal void OrderWall(float x, Player target, int columnTicks)
        {
            _ordered = true;
            float ground = GroundBelow(x, target.Center.Y - 80f);
            StateData = x;
            _geyserGroundY = float.IsNaN(ground) ? target.Bottom.Y : ground;
            _geyserX2 = 0f;
            _columnTicks = columnTicks;
            EnterState(MageState.Geyser, GeyserTelegraphTicks);
            SpawnGeyser(StateData, _geyserGroundY, _columnTicks);
        }

        // Залп в щит паладина: щит дробит каждый выстрел в веер
        internal void OrderRicochet()
        {
            _ordered = true;
            _ricochet = true;
            EnterState(MageState.Volley, VolleyWindupTicks);
        }

        private void RicochetShot(Player target)
        {
            NPC guard = NearestPaladin();
            if (guard == null)
                return;

            Vector2 shield = guard.Center + new Vector2(guard.direction * 26f, -6f);
            if (!Main.dedServ)
            {
                WaterBeam(Muzzle(), shield, 14);
                SoAParticles.SpawnGlint(shield, new Color(190, 235, 255), 90f, 10);
                SoundEngine.PlaySound(CrabSounds.KnightBlock with { Pitch = 0.3f }, shield);
            }

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            Vector2 direction = (target.Center - shield).SafeNormalize(new Vector2(guard.direction, 0f));
            for (int i = -1; i <= 1; i++)
            {
                int bubble = Projectile.NewProjectile(NPC.GetSource_FromAI(), shield, direction.RotatedBy(i * RicochetSpread) * VolleySpeed,
                    ModContent.ProjectileType<KingCrabBubble>(), ProjDamage(BubbleDamage), 2f, Main.myPlayer, ai0: 1f);
                if (bubble < Main.maxProjectiles && Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.SyncProjectile, number: bubble);
            }
        }

        // Струя воды от клешни к цели: штрихи вдоль линии
        private static void WaterBeam(Vector2 from, Vector2 to, int streaks)
        {
            Vector2 direction = (to - from).SafeNormalize(Vector2.UnitX);
            float length = Vector2.Distance(from, to);
            for (int i = 0; i < streaks; i++)
            {
                Vector2 at = from + direction * (length * Main.rand.NextFloat());
                SoAParticles.SpawnStreak(at, direction * Main.rand.NextFloat(5f, 9f), new Color(150, 215, 255) * 0.8f, 2.4f,
                    gravity: 0f, life: Main.rand.Next(8, 13), lengthPerSpeed: 2.5f);
            }
        }

        private void AIChannel()
        {
            Walk(0f);
            NPC guard = NearestPaladin();
            if (guard != null && !Main.dedServ && Timer % 2f == 0f)
                WaterBeam(Muzzle(), guard.Center, 3);
            Lighting.AddLight(Muzzle(), 0.15f, 0.3f, 0.5f);
            if (!Main.dedServ && Timer == BlessChannelTicks - 1f)
                SoundEngine.PlaySound(CrabSounds.MageCharge, NPC.Center);

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            CrabKnight knight = guard?.ModNPC as CrabKnight;
            if (knight == null)
            {
                EnterState(MageState.Drift, DriftPause());
                return;
            }

            // Сбили: паладин идёт в обычный таран, маг стоит открытый
            if (_channelDamage >= ChannelBreakDamage)
            {
                knight.OrderPlainCharge();
                EnterState(MageState.Dazed, DazedTicks);
                return;
            }

            if (Timer > 0f)
                return;
            knight.OrderBlessedCharge();
            EnterState(MageState.Dazed, BlessDrainTicks); // отдал силу: стоит пустой, можно ответить
        }

        private void AIDazed()
        {
            Walk(0f);
            if (Timer == DazedTicks - 1f && !Main.dedServ)
            {
                SoundEngine.PlaySound(CrabSounds.MageBreak, NPC.Center);
                SoAParticles.SpawnGlint(NPC.Center, new Color(190, 235, 255), 130f, 14);
                for (int i = 0; i < 14; i++)
                    SoAParticles.SpawnDroplet(NPC.Center, Main.rand.NextVector2Circular(5f, 5f) - new Vector2(0f, 2f), new Color(150, 210, 255));
            }
            if (!Main.dedServ && Timer % 8f == 0f)
            {
                Dust daze = Dust.NewDustDirect(NPC.Top - new Vector2(NPC.width / 2f, 8f), NPC.width, 8, DustID.GoldCoin);
                daze.noGravity = true;
                daze.velocity = new Vector2(Main.rand.NextFloatDirection(), -0.6f);
            }
            if (Timer <= 0f && Main.netMode != NetmodeID.MultiplayerClient)
                EnterState(MageState.Drift, DriftPause());
        }

        // Паладин оглушён — маг прикрывает его: следующий залп приходит почти сразу
        private void CoverStaggeredPaladin()
        {
            bool stunned = (NearestPaladin()?.ModNPC as CrabKnight)?.Staggered == true;
            if (stunned && !_coverFired && Timer > CoverFireTicks)
            {
                _coverFired = true;
                Timer = CoverFireTicks;
                NPC.netUpdate = true;
            }
            if (!stunned)
                _coverFired = false;
        }

        // Погиб паладин — маг остаётся один: чаще, злее, столбы парами
        private void WatchPartner()
        {
            bool paladinAlive = NearestPaladin() != null;
            if (_hadPartner && !paladinAlive && !_alone)
            {
                _alone = true;
                _blinkCooldown = 0;
                NPC.netUpdate = true;
                EnterState(MageState.Volley, VolleyWindupTicks);
            }
            _hadPartner |= paladinAlive;
        }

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
            for (int i = 0; i < 12; i++)
                SoAParticles.SpawnDroplet(NPC.Bottom + new Vector2(Main.rand.NextFloatDirection() * 18f, -3f),
                    new Vector2(Main.rand.NextFloatDirection() * 1.4f, -Main.rand.NextFloat(1.5f, 4f)), new Color(150, 220, 255), 2f, Main.rand.Next(20, 34));
        }

        // --- Выход на арену ---

        private int EntranceElapsed => EntranceTotalTicks - (int)Timer;

        // Сцена — функция от Timer: одинакова на всех клиентах
        private void AIEntrance(Player target)
        {
            if (Timer > 0f)
                Timer--;
            NPC.velocity = Vector2.Zero;
            FaceTarget(target);

            int elapsed = EntranceElapsed;
            if (elapsed <= 1)
            {
                float ground = GroundBelow(NPC.Center.X, NPC.Center.Y - 40f);
                if (!float.IsNaN(ground))
                    NPC.Bottom = new Vector2(NPC.Center.X, ground);
            }

            NPC.gfxOffY = EntranceOffset(elapsed);
            if (!Main.dedServ)
                EntranceFx(elapsed);

            if (Timer <= 0f && Main.netMode != NetmodeID.MultiplayerClient)
            {
                NPC.gfxOffY = 0f;
                EnterState(MageState.Drift, DriftMinTicks);
            }
        }

        // Столб воды поднимает его, он парит и плавно опускается на песок
        private static float EntranceOffset(int t)
        {
            if (t < EntranceGeyserTick)
                return EntranceBuriedPx;
            if (t < EntranceLiftEnd)
            {
                float u = (t - EntranceGeyserTick) / (float)(EntranceLiftEnd - EntranceGeyserTick);
                return MathHelper.Lerp(EntranceBuriedPx, -EntranceHoverPx, 1f - (1f - u) * (1f - u));
            }
            if (t < EntranceHoverEnd)
                return -EntranceHoverPx + (float)Math.Sin((t - EntranceLiftEnd) * 0.25f) * 4f;
            if (t < EntranceLandTick)
            {
                float u = (t - EntranceHoverEnd) / (float)(EntranceLandTick - EntranceHoverEnd);
                return MathHelper.Lerp(-EntranceHoverPx, 0f, u * u * (3f - 2f * u));
            }
            return 0f;
        }

        private void EntranceFx(int t)
        {
            Vector2 ground = NPC.Bottom;
            Color water = new(WaterTint);
            Vector2 body = NPC.Center + new Vector2(0f, NPC.gfxOffY);

            // Вода просачивается из грунта и собирается в точку
            if (t >= 10 && t < EntranceGeyserTick)
            {
                float charge = (t - 10f) / (EntranceGeyserTick - 10f);
                Lighting.AddLight(ground - new Vector2(0f, 12f), 0.15f * charge, 0.35f * charge, 0.6f * charge);
                if (t % 2 == 0)
                    SoAParticles.SpawnDroplet(ground + new Vector2(Main.rand.NextFloatDirection() * (30f - 20f * charge), -3f),
                        new Vector2(Main.rand.NextFloatDirection() * 0.5f, -Main.rand.NextFloat(1.5f, 2f + 4f * charge)), water * 0.9f, 2f, 24);
                if (t == 24)
                    SoundEngine.PlaySound(CrabSounds.MageVolley with { Pitch = -0.6f, Volume = 0.5f }, ground);
            }

            if (t == EntranceGeyserTick)
            {
                SoundEngine.PlaySound(SoundID.Item96 with { Pitch = -0.3f }, ground);
                ScreenShake.Punch(ground, -Vector2.UnitY, 3f, 8f, 12, 1100f);
                SoAParticles.AddLight(ground - new Vector2(0f, 20f), new Color(140, 205, 255), 1.6f, 18);
                for (int i = 0; i < 40; i++)
                    SoAParticles.SpawnDroplet(ground + new Vector2(Main.rand.NextFloatDirection() * 18f, -4f),
                        new Vector2(Main.rand.NextFloatDirection() * 3.5f, -Main.rand.NextFloat(6f, 16f)), water, Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(30, 52));
            }

            // Столб воды держит его на весу
            if (t >= EntranceGeyserTick && t < EntranceHoverEnd && t % 2 == 0)
                SoAParticles.SpawnDroplet(ground + new Vector2(Main.rand.NextFloatDirection() * 14f, -4f),
                    new Vector2(Main.rand.NextFloatDirection() * 1.2f, -Main.rand.NextFloat(7f, 12f)), water * 0.85f, 2f, Main.rand.Next(14, 22));

            // С него капает, пока парит
            if (t >= EntranceLiftEnd && t < EntranceLandTick && t % 3 == 0)
                SoAParticles.SpawnDroplet(body + new Vector2(Main.rand.NextFloatDirection() * 18f, 12f), new Vector2(0f, 1.5f), water * 0.85f, 2f, 22);

            if (t == EntranceHoverEnd)
                SoundEngine.PlaySound(CrabSounds.MageVolley with { Pitch = 0.3f, Volume = 0.5f }, NPC.Center);

            if (t == EntranceLandTick)
            {
                SoundEngine.PlaySound(SoundID.Splash with { Volume = 0.6f, Pitch = 0.2f }, ground);
                for (int i = 0; i < 18; i++)
                    SoAParticles.SpawnDroplet(ground + new Vector2(Main.rand.NextFloatDirection() * 16f, -4f),
                        new Vector2(Main.rand.NextFloatDirection() * 4f, -Main.rand.NextFloat(1f, 5f)), water * 0.9f, 2f, Main.rand.Next(16, 30));
                SoAParticles.SpawnGlint(NPC.Center + new Vector2(NPC.direction * 20f, -10f), new Color(190, 235, 255), 100f, 14);
            }
        }

        // Пока столб не поднял его — не виден; снизу туша срезается по линии грунта
        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            DrawTelegraphs(spriteBatch);
            if (State != MageState.Entrance)
                return true;

            int t = EntranceElapsed;
            if (t < EntranceGeyserTick)
                return false;

            if (t < EntranceGeyserTick + EntranceColumnTicks)
            {
                SoAVfx.BeginAlphaImmediate(spriteBatch);
                SoAVfx.DrawBurrowBurst(NPC.Bottom, 90f, 170f, (t - EntranceGeyserTick) / (float)EntranceColumnTicks, WaterTint);
                SoAVfx.EndAdditive(spriteBatch);
            }

            if (NPC.gfxOffY > 0f)
            {
                SoAVfx.BeginClippedAbove(spriteBatch, NPC.Bottom.Y + 2f);
                _clipDraw = true;
            }
            return true;
        }

        // Шар на посохе светится сам: маска поверх кадра, без учёта освещения
        private static Asset<Texture2D> _glow;

        public override void PostDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            DrawStaffGlow(spriteBatch, screenPos);
            if (!_clipDraw)
                return;
            _clipDraw = false;
            SoAVfx.EndClipped(spriteBatch);
        }

        // Позиция и отражение — как у ванильной отрисовки кадра (низ кадра на Bottom + 4 + DrawOffsetY)
        private void DrawStaffGlow(SpriteBatch spriteBatch, Vector2 screenPos)
        {
            if (State == MageState.Entrance && EntranceElapsed < EntranceGeyserTick)
                return;
            _glow ??= ModContent.Request<Texture2D>(Texture + "_Glow");
            Rectangle frame = NPC.frame;
            Vector2 at = new Vector2(NPC.Center.X - frame.Width / 2f, NPC.Bottom.Y - frame.Height + 4f + DrawOffsetY + NPC.gfxOffY) - screenPos;
            float pulse = 0.85f + 0.15f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * 3f);
            Color color = Color.White * (pulse * (1f - NPC.alpha / 255f));
            SpriteEffects flip = NPC.spriteDirection == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            spriteBatch.Draw(_glow.Value, at, frame, color, 0f, Vector2.Zero, NPC.scale, flip, 0f);
            Lighting.AddLight(Muzzle() + new Vector2(0f, -4f), 0.08f, 0.22f, 0.3f);
        }

        public override bool CanHitPlayer(Player target, ref int cooldownSlot) => State != MageState.Entrance;

        public override void ModifyIncomingHit(ref NPC.HitModifiers modifiers)
        {
            if (State == MageState.Dazed)
                modifiers.FinalDamage *= DazedDamageMult;
        }

        // --- Телеграфы мага: всё голубое и водяное ---

        private void DrawTelegraphs(SpriteBatch spriteBatch)
        {
            bool aim = State == MageState.Volley && SubState == 0f && !_ricochet;
            bool channel = State == MageState.Channel;
            bool blink = State == MageState.Blink && SubState == 0f && _blinkX > 0f;
            if (!aim && !channel && !blink)
                return;

            SoAVfx.BeginAdditive(spriteBatch);
            if (aim)
                DrawVolleyFan(spriteBatch);
            if (channel)
                DrawChannelPips(spriteBatch);
            if (blink)
                DrawBlinkPuddle(spriteBatch);
            SoAVfx.EndAdditive(spriteBatch);
        }

        // Веер будущего залпа: край, середина, край — пунктиром, загорается к выстрелу
        private void DrawVolleyFan(SpriteBatch spriteBatch)
        {
            Player target = Main.player[NPC.target];
            Vector2 muzzle = Muzzle();
            Vector2 toTarget = (target.Center - muzzle).SafeNormalize(new Vector2(NPC.direction, 0f));
            float progress = 1f - Timer / VolleyWindupTicks;
            Color color = new Color(130, 215, 255) * (0.15f + 0.55f * progress);
            color.A = 0;
            for (int ray = -1; ray <= 1; ray++)
            {
                Vector2 dir = toTarget.RotatedBy(ray * VolleySpread);
                float length = 70f + 80f * progress;
                for (float d = 18f; d < length; d += 16f)
                    SoAVfx.DrawTintedQuad(spriteBatch, muzzle + dir * d, new Vector2(4f, 2f), dir.ToRotation(), color);
            }
        }

        // Шкала над магом: сколько ещё надо вложить, чтобы сорвать каст
        private void DrawChannelPips(SpriteBatch spriteBatch)
        {
            const int Pips = 6;
            float left = 1f - MathHelper.Clamp(_channelDamage / (float)ChannelBreakDamage, 0f, 1f);
            int filled = (int)Math.Ceiling(left * Pips);
            Vector2 start = NPC.Top - new Vector2((Pips - 1) * 5f, 14f);
            for (int i = 0; i < Pips; i++)
            {
                Color color = i < filled ? new Color(170, 235, 255) : new Color(70, 110, 150);
                color.A = 0;
                SoAVfx.DrawTintedQuad(spriteBatch, start + new Vector2(i * 10f, 0f), new Vector2(6f, 4f), 0f, color * 0.9f);
            }
        }

        // Лужица там, где он всплывёт: видно заранее, куда уходит
        private void DrawBlinkPuddle(SpriteBatch spriteBatch)
        {
            float progress = 1f - Timer / BlinkOutTicks;
            Vector2 ground = new(_blinkX, _blinkY);
            Color color = new Color(120, 200, 255) * (0.3f + 0.4f * progress);
            color.A = 0;
            float width = 30f + 44f * progress;
            SoAVfx.DrawTintedQuad(spriteBatch, ground - new Vector2(0f, 2f), new Vector2(width, 4f), 0f, color);
            SoAVfx.DrawTintedQuad(spriteBatch, ground - new Vector2(0f, 6f), new Vector2(width * 0.6f, 4f), 0f, color * 0.6f);
        }

        private void PickBlinkSpot(Player target)
        {
            _blinkX = 0f;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                int side = Main.rand.NextBool() ? -1 : 1;
                float distance = Main.rand.NextFloat(BlinkMinDistance, BlinkMaxDistance);
                float x = target.Center.X + side * distance;
                float groundY = GroundBelow(x, target.Center.Y - 200f);
                if (float.IsNaN(groundY) || Buried(x, groundY))
                    continue;
                _blinkX = x;
                _blinkY = groundY;
                return;
            }
        }

        // --- Уход в песок ---

        private void AIBlink(Player target)
        {
            if (SubState == 0f)
            {
                // Звук на первом тике: вход в Blink решает сервер, клиенту хватает Timer из синка
                if (Timer == BlinkOutTicks - 1f)
                    SoundEngine.PlaySound(CrabSounds.KingBurrow with { Pitch = 0.4f, Volume = 0.6f }, NPC.Center);
                NPC.velocity *= 0.8f;
                NPC.localAI[1] = 0f;

                // Ударили, пока закапывается, — выбит обратно на поверхность
                if (_hitLock > 0 && Main.netMode != NetmodeID.MultiplayerClient)
                {
                    _blinkX = 0f;
                    EnterSubState(2f, (BlinkFrame() - BlinkFirstFrame + 1) * BlinkKnockedFrameTicks);
                    return;
                }

                if (!Main.dedServ && Timer % 3f == 0f)
                    SandPuff(3);

                if (Timer > 0f)
                    return;

                NPC.alpha = 255;
                if (Sync.AwaitServer())
                    return; // куда вынырнет, знает сервер
                Teleport(target);
                EnterSubState(1f, BlinkInTicks);
                return;
            }

            if (SubState == 2f)
            {
                AIBlinkKnocked();
                return;
            }

            NPC.velocity = Vector2.Zero;
            // Всплытие — чуть позже входа в подсостояние, чтобы клиент уже получил новое место
            if (Timer == BlinkInTicks - 3f)
                SoundEngine.PlaySound(CrabSounds.KingBurrow with { Pitch = 0.5f, Volume = 0.5f }, NPC.Center);
            // Первые тики скрыт: клиент ещё не получил новое место
            NPC.alpha = Timer > BlinkInTicks - 3f ? 255 : 0;
            if (!Main.dedServ && NPC.alpha == 0 && Timer % 3f == 0f)
                SandPuff(3);

            if (Timer <= 0f)
            {
                NPC.alpha = 0;
                _blinkCooldown = BlinkCooldownTicks;
                // Всплыл — сразу залп: иначе телепорт читается как бесплатный побег
                EnterState(MageState.Volley, VolleyWindupTicks);
            }
        }

        // Нырок сорван ударом: вылетает из песка и остаётся рядом с игроком
        private void AIBlinkKnocked()
        {
            NPC.alpha = 0;
            NPC.velocity *= 0.8f;
            if (!Main.dedServ && NPC.localAI[1] == 0f)
            {
                NPC.localAI[1] = 1f;
                SoundEngine.PlaySound(CrabSounds.SandBallShatter with { Pitch = -0.2f, Volume = 0.7f }, NPC.Center);
                SandPuff(16);
            }
            if (Timer > 0f)
                return;

            NPC.localAI[1] = 0f;
            _blinkCooldown = BlinkCooldownTicks;
            if (Main.netMode != NetmodeID.MultiplayerClient)
                EnterState(MageState.Drift, DriftPause());
        }

        // Кадр нырка считается от Timer: вниз, вверх и сорванный нырок — одни и те же восемь кадров
        private int BlinkFrame()
        {
            int step = SubState switch
            {
                0f => (int)(BlinkOutTicks - Timer) / BlinkOutFrameTicks,
                1f => (int)Timer / BlinkInFrameTicks,
                _ => (int)Timer / BlinkKnockedFrameTicks
            };
            return BlinkFirstFrame + Math.Clamp(step, 0, BlinkFrames - 1);
        }

        private void Teleport(Player target)
        {
            // Лужица уже показала, куда он выйдет
            if (_blinkX > 0f)
            {
                NPC.Bottom = new Vector2(_blinkX, _blinkY);
                NPC.velocity = Vector2.Zero;
                _blinkX = 0f;
                return;
            }

            for (int attempt = 0; attempt < 12; attempt++)
            {
                int side = Main.rand.NextBool() ? -1 : 1;
                float distance = Main.rand.NextFloat(BlinkMinDistance, BlinkMaxDistance);
                float x = target.Center.X + side * distance;
                float groundY = GroundBelow(x, target.Center.Y - 200f);
                if (float.IsNaN(groundY) || Buried(x, groundY))
                    continue;

                NPC.Bottom = new Vector2(x, groundY);
                NPC.velocity = Vector2.Zero;
                return;
            }

            // Место не нашлось — остаёмся где были, но кулдаун всё равно тикает:
            // иначе маг застрянет в попытках телепорта каждый кадр
            NPC.velocity = Vector2.Zero;
        }

        // Первый твёрдый тайл вниз от точки. Нужен и телепорту, и гейзеру:
        // столб обязан бить из грунта, а не из воздуха
        internal static float GroundBelow(float worldX, float startY)
        {
            int tileX = (int)(worldX / 16f);
            int tileY = (int)(startY / 16f);
            if (tileX < 5 || tileX >= Main.maxTilesX - 5)
                return float.NaN;

            tileY = Math.Clamp(tileY, 5, Main.maxTilesY - 5);
            for (int y = tileY; y < Math.Min(tileY + 90, Main.maxTilesY - 5); y++)
            {
                Tile tile = Main.tile[tileX, y];
                if (tile.HasTile && Main.tileSolid[tile.TileType] && !tile.IsActuated)
                    return y * 16f;
            }
            return float.NaN;
        }

        // Поиск начался уже в толще склона: «верх» первого же тайла — не поверхность, маг всплыл бы внутри камня
        private static bool Buried(float x, float groundY) => WorldGen.SolidTile((int)(x / 16f), (int)(groundY / 16f) - 1);

        private void SandPuff(int count)
        {
            for (int i = 0; i < count; i++)
            {
                Dust sand = Dust.NewDustDirect(NPC.position, NPC.width, NPC.height, King_crab.GroundDustType(NPC.Bottom));
                sand.velocity = new Vector2(Main.rand.NextFloatDirection() * 2f, -Main.rand.NextFloat(0.5f, 3f));
                sand.scale = Main.rand.NextFloat(1f, 1.7f);
            }
        }

        // --- Служебное ---

        private void EnterState(MageState state, float duration)
        {
            if (Sync.Intercept(decision: true))
                return;
            // Приказ выполнен: залп и столб несут свои флаги до возврата в дрейф
            if (state is MageState.Drift or MageState.Dazed or MageState.Blink)
            {
                _ordered = false;
                _ricochet = false;
                _launchOrder = false;
            }
            State = state;
            Timer = duration;
            SubState = 0f;
            StateData = state == MageState.Geyser ? StateData : 0f;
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

        private int ProjDamage(int normalDamage)
            => NPC.GetAttackDamage_ForProjectiles(normalDamage, normalDamage * 0.75f);

        public override void FindFrame(int frameHeight)
        {
            if (Main.npcFrameCount[Type] < FullSheetFrames)
            {
                LegacyFrame(frameHeight);
                return;
            }

            if (State == MageState.Blink)
            {
                _clipStart = -1;
                NPC.frame.Y = BlinkFrame() * frameHeight;
                return;
            }

            SheetClip clip = ClipForState(out bool walking);
            if (clip.Start != _clipStart)
            {
                _clipStart = clip.Start;
                NPC.frameCounter = 0;
            }

            double delta = walking ? Math.Abs(NPC.velocity.X) * 0.6 : 1.0;
            NPC.frame.Y = clip.Advance(ref NPC.frameCounter, delta) * frameHeight;
        }

        private SheetClip ClipForState(out bool walking)
        {
            walking = false;

            switch (State)
            {
                case MageState.Entrance:
                    return EntranceElapsed < EntranceLandTick ? ClipChannel : EntranceElapsed < EntranceTicks ? ClipCastShot : ClipIdle;
                case MageState.Channel:
                    return ClipChannel;
                case MageState.Dazed:
                    return ClipDazed;
                case MageState.Volley:
                    return SubState == 0f ? ClipCastWindup : ClipCastShot;
                case MageState.Geyser:
                    if (SubState == 0f)
                        return Timer > GeyserTelegraphTicks - StaffPlantTicks ? ClipStaffPlant : ClipStaffHold;
                    return Timer > StaffPullTicks ? ClipStaffHold : ClipStaffPull;
                default:
                    if (Math.Abs(NPC.velocity.X) < 0.15f)
                        return ClipIdle;
                    walking = true;
                    return ClipWalk;
            }
        }

        private void LegacyFrame(int frameHeight)
        {
            if (Math.Abs(NPC.velocity.X) < 0.1f || State == MageState.Blink)
            {
                NPC.frameCounter = 0;
                NPC.frame.Y = 0;
                return;
            }

            NPC.frameCounter += Math.Abs(NPC.velocity.X) * 0.35;
            if (NPC.frameCounter > 1000)
                NPC.frameCounter = 0;

            int index = 1 + (int)NPC.frameCounter % (Main.npcFrameCount[Type] - 1);
            NPC.frame.Y = index * frameHeight;
        }

        public override Color? GetAlpha(Color drawColor)
        {
            if (State == MageState.Dazed)
                return Color.Lerp(drawColor, new Color(190, 200, 230), 0.5f);

            if (State == MageState.Volley || State == MageState.Geyser || State == MageState.Channel)
            {
                float pulse = 0.5f + 0.5f * (float)Math.Sin(Main.GameUpdateCount * 0.3f);
                return Color.Lerp(drawColor, new Color(150, 240, 255), 0.25f * pulse);
            }
            return null;
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            _hitLock = BlinkHitLockTicks;
            if (State == MageState.Channel)
                _channelDamage += hit.Damage; // зовётся на всех сторонах: сервер увидит сумму сам

            if (Main.netMode == NetmodeID.Server || NPC.life > 0)
                return;

            for (int i = 0; i < 18; i++)
            {
                Dust d = Dust.NewDustDirect(NPC.position, NPC.width, NPC.height, DustID.DungeonWater);
                d.velocity = new Vector2(Main.rand.NextFloatDirection() * 3f, -Main.rand.NextFloat(1f, 4f));
                d.noGravity = true;
            }

            // Кадр рисует ваниль (DrawOffsetY -4: низ кадра на ступнях), PNG смотрит вправо, отражён при spriteDirection 1
            BodyGores.Burst(NPC, "CrabMage", BodyGores.CrabMage, NPC.Bottom + new Vector2(0f, NPC.gfxOffY),
                new Vector2(33f, 47f), 66, NPC.spriteDirection == 1, hit);
        }

        public override void SendExtraAI(System.IO.BinaryWriter writer)
        {
            Sync.Write(writer);
            CrabPlayerScaling.Write(NPC, writer);
            writer.Write(_geyserGroundY);
            writer.Write((byte)Math.Min(_blinkCooldown, 255));
            writer.Write(_geyserX2);
            writer.Write(_geyserGroundY2);
            writer.Write((short)_columnTicks);
            writer.Write((byte)((_ordered ? 1 : 0) | (_ricochet ? 2 : 0) | (_alone ? 4 : 0)));
            writer.Write(_blinkX);
            writer.Write(_blinkY);
        }

        public override void ReceiveExtraAI(System.IO.BinaryReader reader)
        {
            Sync.Read(reader);
            CrabPlayerScaling.Read(NPC, reader);
            _geyserGroundY = reader.ReadSingle();
            _blinkCooldown = reader.ReadByte();
            _geyserX2 = reader.ReadSingle();
            _geyserGroundY2 = reader.ReadSingle();
            _columnTicks = reader.ReadInt16();
            byte flags = reader.ReadByte();
            _ordered = (flags & 1) != 0;
            _ricochet = (flags & 2) != 0;
            _alone = (flags & 4) != 0;
            _blinkX = reader.ReadSingle();
            _blinkY = reader.ReadSingle();
            Sync.Resolve();
        }
    }
}
