using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Animation;
using SoADev.Content.Buffs;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.Projectiles
{
    // Краб-паладин — миньон раковины краба-паладина: маленький краб в шляпе с мечом.
    // Ходит по земле за хозяином, подходит к цели и рубит мечом — это его единственная атака.
    // Удар: присел, замах за голову, рубящая дуга сверху вперёд-вниз, меч в песок, назад в стойку.
    // Урон наносит только дуга меча в активных кадрах (Colliding), касанием он безвреден.
    // Цель выше — подпрыгивает к ней и рубит в воздухе тем же ударом.
    // Отстал, застрял или хозяин ушёл далеко — зарывается в песок и вылезает у ног хозяина.
    // Если под хозяином нет земли (летит, плывёт над глубиной), ждёт под песком, пока она появится.
    // Без цели — строй за спиной хозяина: идут в ногу с ним, с его скоростью (CrabPaladinPlayer).
    // «Боевой рог» (ПКМ раковины, Charge): все уходят в песок и по очереди выскакивают у цели
    // ударом снизу, дальше рубят как обычно (CrabPaladinMinion.Uppercut.cs).
    //
    // Сеть: ИИ крутится у всех, а цель, смену состояния и точку выхода решает владелец
    // и шлёт netUpdate. ai[0] — состояние, ai[1] — таймер, ai[2] — цель (whoAmI + 1, 0 — нет).
    public partial class CrabPaladinMinion : ModProjectile
    {
        // Лист собирается Docs/tools/crab_paladin/sheet.py из AFK-кадров пользователя
        public override string Texture => "SoADev/Content/Projectiles/CrabPaladin/CrabPaladinMinion";

        private enum PaladinState
        {
            Walk,     // за хозяином или к цели (и прыжки по пути)
            Slash,    // удар мечом
            Burrow,   // уходит в песок
            Hidden,   // под песком, ждёт землю под хозяином
            Emerge,   // вылезает у хозяина (или у цели)
            Rumble    // под целью гудит земля перед ударом снизу (боевой рог)
        }

        // Новый паладин рождается под песком и вылезает у ног хозяина.
        // ai[1] при рождении — через сколько тиков вылезти (раковина: точно на ноте рога)
        internal const float SpawnAi = (float)PaladinState.Hidden;

        // ---------- Лист (см. sheet.py) ----------
        private const int FrameWidth = 80;
        private const int FrameHeight = 56;
        private const int SheetFrames = 17;
        private const float OriginX = 31f;          // середина тела в кадре, мордой вправо
        private static readonly SheetClip ClipIdle = new(0, 2, 20);
        private static readonly SheetClip ClipWalk = new(2, 6, 4);
        private const int FrameRise = 8;
        private const int FrameFall = 9;
        private const int FrameLand = 10;
        private const int FrameSlash = 11;
        internal const float WalkAnimSpeed = 3.2f;   // при такой скорости шаг идёт с родной частотой листа
        private const double MaxWalkAnimRate = 2.0; // быстрее — ноги мелькают кашей

        // Удар по кадрам: присел, замах (держит, чтобы читался), смаз, удар, проносная, стойка.
        // Урон — на смазе и ударе
        private static readonly int[] SlashFrameTicks = { 4, 6, 2, 3, 5, 4 };
        private static readonly int SlashTicks = SlashFrameTicks.Sum();
        private const int SlashActiveFrom = 2;      // кадр смаза
        private const int SlashActiveTo = 3;        // кадр удара
        private const int SlashGroundFrame = 4;     // меч воткнулся в песок
        private const int SlashChainFrame = 5;      // со стойки — сразу в следующий удар, если цель ещё в дуге
        private static readonly int SlashWindupTicks = SlashFrameTicks[0] + SlashFrameTicks[1];

        // ---------- Движение ----------
        private const float Gravity = 0.4f;
        private const float MaxFallSpeed = 12f;
        private const float WalkSpeed = 3.6f;
        private const float RunSpeed = 8.5f;        // догоняет хозяина издалека
        private const float RunDistance = 260f;
        private const float ChaseSpeed = 7f;
        private const float WalkAccel = 0.35f;
        private const float JumpSpeed = 8f;
        private const float ArriveDistance = 14f;
        private const float IdleOffset = 44f;       // за спиной хозяина
        private const float IdleSpacing = 38f;      // между паладинами в строю
        private const float FallThroughDepth = 24f; // цель ниже на столько — проваливается сквозь платформы
        private const float MarchCatchUp = 0.08f;   // в строю: скорость хозяина + поправка до своего места
        private const float MarchMaxCorrection = 2.5f;

        // ---------- Бой ----------
        private const float TargetRange = 800f;     // от хозяина
        private const float WhistleRange = 1400f;   // цель, указанная хлыстом/ПКМ посоха
        private const float TargetKeepRange = 1000f; // от хозяина: свою цель держит, пока она тут
        private const int RetargetInterval = 6;
        // Дуга меча от центра тела (мордой вправо), px мира: от затылка до кончика клинка
        private const float ReachBack = 10f;
        private const float ReachFront = 46f;
        private const float ReachUp = 56f;           // над ногами
        private const float ReachDown = 6f;
        private const float StartReach = 40f;        // с такого расстояния (до края цели) начинает замах
        private const float StopDistance = 30f;      // ближе к краю цели не подходит: меч длиннее краба, наезжать незачем
        private const float JumpAtMinDy = 40f;       // цель выше ног на столько — прыгает к ней
        private const float JumpAtMaxDy = 190f;
        private const float JumpAtRangeX = 160f;
        private const float SlashDamageMult = 1.3f;
        private const float SlashLunge = 2.5f;       // шаг вперёд на смазе (~8 px)
        private const float LungeIfGap = 26f;        // шагает, только если цель не вплотную
        private const float TooClose = 14f;          // ближе — пятится
        private const float BackOffSpeed = 1.6f;
        private const int AttackCooldownTicks = 4;
        private const int HitstopTicks = 3;          // замирает на попадании
        private const float LeadMax = 60f;           // упреждение по движению цели, не дальше
        private const float JumpMaxSpeedX = 7f;
        private const float SharedTargetPenalty = 160f; // цель уже рубит другой паладин — «дальше» на столько
        private const int GiveUpTicks = 240;         // столько гонится без попадания — меняет план
        private const int IgnoreTicks = 180;         // недосягаемую цель столько не выбирает

        // ---------- Песок ----------
        private const float FarDistance = 1100f;
        private const int StuckTicks = 60;
        private const int BurrowTicks = 14;
        private const int EmergeTicks = 12;
        private const int HiddenCheckInterval = 10;
        private const float MaxEmergeDrop = 128f;   // земля не дальше 8 блоков под ногами хозяина
        private const float TunnelDistance = 420f;  // цель на земле дальше — проходит к ней под песком
        private const float MaxTargetGroundGap = 80f; // под целью земля не ниже — к ней можно вылезти


        // ---------- Состояние ----------
        private PaladinState State
        {
            get => (PaladinState)(int)Projectile.ai[0];
            set => Projectile.ai[0] = (int)value;
        }

        private ref float Timer => ref Projectile.ai[1];

        private NPC Target
        {
            get
            {
                int index = (int)Projectile.ai[2] - 1;
                return index >= 0 && index < Main.maxNPCs && Main.npc[index].active ? Main.npc[index] : null;
            }
            set => Projectile.ai[2] = value == null ? 0f : value.whoAmI + 1;
        }

        private bool IsOwner => Projectile.owner == Main.myPlayer;


        // Куда смотрит. Не Projectile.direction: движок переписывает его по скорости, и в прыжке
        // мимо цели краб рубил в другую сторону. Считается у всех из синхронных цели и скорости
        private int _facing = 1;
        private int _attackCooldown;    // только у владельца
        private int _hitstop;           // замирание на попадании (у владельца: урон считает он)
        private Vector2 _hitstopVelocity;
        private bool _slashHitSomething;
        private int _chaseTicks;        // гонится за целью без попадания (у владельца)
        private int _ignoreNpc = -1;    // недосягаемая цель, которую пока не выбирает
        private int _ignoreTicks;
        private int _stuckTicks;
        private float _lastX;
        private bool _blockedX;         // упёрся в стену на прошлом тике (из OnTileCollide)
        private bool _justLanded;
        private bool _grounded;         // стоит на земле: снимается до гравитации этого тика
        private PaladinState _lastState;
        private int _landTicks;         // косметика: кадр приземления
        private float _sink;            // косметика: насколько ушёл в песок, px
        private float _groundY;         // косметика: линия грунта, по которой срезается спрайт
        private double _frameCounter;
        private int _frame;
        private SheetClip _clip = ClipIdle;
        private bool _charging;         // по приказу рога идёт к цели под песком (синхронно)
        private bool _uppercut;         // вылезает у цели с ударом (синхронно)

        public override void SetStaticDefaults()
        {
            Main.projFrames[Type] = SheetFrames;
            Main.projPet[Type] = true;
            ProjectileID.Sets.MinionTargettingFeature[Type] = true;
            ProjectileID.Sets.MinionSacrificable[Type] = true;
            ProjectileID.Sets.CultistIsResistantTo[Type] = true;
        }

        public override void SetDefaults()
        {
            // Хитбокс под панцирь; меч бьёт своей дугой (Colliding)
            Projectile.width = 30;
            Projectile.height = 30;
            Projectile.tileCollide = true;
            Projectile.ignoreWater = true;      // краб и под водой ходит по дну как по суше
            Projectile.friendly = true;
            Projectile.minion = true;
            Projectile.DamageType = DamageClass.Summon;
            Projectile.minionSlots = 1f;
            Projectile.penetrate = -1;
            Projectile.usesLocalNPCImmunity = true;
            // Один удар — одно попадание по каждому врагу: иммунитет сбрасывается в начале замаха
            Projectile.localNPCHitCooldown = -1;
            Projectile.netImportant = true;
        }

        // Без этого питомец-миньон вообще не наносит урон; реально бьёт только дуга меча
        public override bool MinionContactDamage() => true;

        private int SlashElapsed => SlashTicks - (int)Math.Max(0f, Timer);

        // Кадр удара (0..5) по прошедшим тикам
        private int SlashPhase
        {
            get
            {
                int t = SlashElapsed;
                for (int i = 0; i < SlashFrameTicks.Length; i++)
                {
                    if (t < SlashFrameTicks[i])
                        return i;
                    t -= SlashFrameTicks[i];
                }
                return SlashFrameTicks.Length - 1;
            }
        }

        private bool SlashActive => State == PaladinState.Slash && SlashPhase >= SlashActiveFrom && SlashPhase <= SlashActiveTo;

        public override bool? CanDamage() => SlashActive || UppercutActive ? null : false;

        public override bool? CanCutTiles() => false;

        // Дуга меча: от затылка над шляпой до кончика клинка впереди и вниз до земли
        private Rectangle SwordArc()
        {
            float left = _facing > 0 ? Projectile.Center.X - ReachBack : Projectile.Center.X - ReachFront;
            return new Rectangle((int)left, (int)(Projectile.Bottom.Y - ReachUp),
                (int)(ReachBack + ReachFront), (int)(ReachUp + ReachDown));
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            // Хит-стоп один раз за удар: ловит момент контакта, сколько бы врагов ни задело
            bool uppercut = UppercutActive;
            if (!_slashHitSomething)
            {
                _slashHitSomething = true;
                _hitstop = HitstopTicks;
                _hitstopVelocity = Projectile.velocity;
                _chaseTicks = 0;
                if (uppercut)
                    OnUppercutHit(target);
            }
            if (Main.dedServ || uppercut)
                return;
            // Искры по ходу клинка: ванильные, белые с розовым, как лезвие
            Vector2 at = Vector2.Clamp(Projectile.Center + new Vector2(_facing * 26f, -10f), target.TopLeft, target.BottomRight);
            for (int i = 0; i < 5; i++)
            {
                Dust spark = Dust.NewDustPerfect(at, DustID.SilverFlame,
                    new Vector2(_facing * Main.rand.NextFloat(1.5f, 4f), Main.rand.NextFloat(-2.5f, 1.5f)), 0, default, Main.rand.NextFloat(0.8f, 1.15f));
                spark.noGravity = true;
            }
        }

        public override bool TileCollideStyle(ref int width, ref int height, ref bool fallThrough, ref Vector2 hitboxCenterFrac)
        {
            fallThrough = Destination(Main.player[Projectile.owner]).Y > Projectile.Bottom.Y + FallThroughDepth;
            return true;
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            if (Math.Abs(oldVelocity.X) > 0.1f && Math.Abs(Projectile.velocity.X) < 0.1f)
                _blockedX = true;
            if (oldVelocity.Y > 1f && Projectile.velocity.Y == 0f)
                _justLanded = true;
            return false;   // миньон не гибнет о тайлы
        }

        // ================= ИИ =================

        public override void AI()
        {
            Player owner = Main.player[Projectile.owner];
            if (!CheckActive(owner))
                return;

            // Хит-стоп: всё замирает на несколько тиков — удар «входит» в цель
            if (_hitstop > 0)
            {
                _hitstop--;
                Projectile.velocity = _hitstop > 0 ? Vector2.Zero : _hitstopVelocity;
                return;
            }

            Timer--;
            if (_attackCooldown > 0)
                _attackCooldown--;
            _grounded = Projectile.velocity.Y == 0f
                && Collision.SolidCollision(Projectile.BottomLeft, Projectile.width, 2, acceptTopSurfaces: true);

            // Смена состояния видна всем сторонам (у не-владельцев — с пакетом): линию грунта,
            // по которой срезается спрайт в песке, берём в этот момент
            if (State != _lastState)
            {
                if (State is PaladinState.Burrow or PaladinState.Emerge or PaladinState.Rumble)
                    _groundY = Projectile.Bottom.Y;
                if (State == PaladinState.Slash)
                    BeginSlash();
                if (State == PaladinState.Emerge && _uppercut)
                {
                    // Один удар снизу (выход + взлёт) — одно попадание по каждому
                    _slashHitSomething = false;
                    for (int i = 0; i < Projectile.localNPCImmunity.Length; i++)
                        Projectile.localNPCImmunity[i] = 0;
                }
                if (State == PaladinState.Rumble)
                    BeginRumbleFx();
                _lastState = State;
            }

            bool hiddenState = IsHiddenState(State);
            Projectile.tileCollide = !hiddenState;

            switch (State)
            {
                case PaladinState.Walk: AIWalk(owner); break;
                case PaladinState.Slash: AISlash(); break;
                case PaladinState.Burrow: AIBurrow(); break;
                case PaladinState.Hidden: AIHidden(owner); break;
                case PaladinState.Emerge: AIEmerge(); break;
                case PaladinState.Rumble: AIRumble(); break;
            }

            // Состояние могло смениться в этом тике (выход с ударом сразу подбрасывает краба)
            if (!IsHiddenState(State))
            {
                Projectile.velocity.Y = Math.Min(Projectile.velocity.Y + Gravity, MaxFallSpeed);
                Collision.StepUp(ref Projectile.position, ref Projectile.velocity, Projectile.width, Projectile.height,
                    ref Projectile.stepSpeed, ref Projectile.gfxOffY);
            }
            else
            {
                Projectile.velocity = Vector2.Zero;
            }

            UpdateLanding();
            _blockedX = false;
            _justLanded = false;

            if (!Main.dedServ)
            {
                UpdateSpin();
                Animate();
            }
        }

        private static bool IsHiddenState(PaladinState state)
            => state is PaladinState.Burrow or PaladinState.Hidden or PaladinState.Emerge or PaladinState.Rumble;

        // Стандартная связка миньона с баффом: бафф держит миньона, миньон — бафф
        private bool CheckActive(Player owner)
        {
            if (owner.dead || !owner.active)
            {
                owner.ClearBuff(ModContent.BuffType<CrabPaladinBuff>());
                return false;
            }
            if (owner.HasBuff(ModContent.BuffType<CrabPaladinBuff>()))
                Projectile.timeLeft = 2;
            return true;
        }

        private void AIWalk(Player owner)
        {
            if (IsOwner)
            {
                if (_ignoreTicks > 0 && --_ignoreTicks == 0)
                    _ignoreNpc = -1;
                if (Timer <= 0f)
                {
                    Timer = RetargetInterval;
                    NPC found = FindTarget(owner);
                    if (found != Target)
                    {
                        Target = found;
                        _chaseTicks = 0;
                        Projectile.netUpdate = true;
                    }
                }

                if (Projectile.Distance(owner.Center) > FarDistance)
                {
                    Target = null;
                    EnterState(PaladinState.Burrow, BurrowTicks);
                    return;
                }
                if (TryTunnelOrGiveUp())
                    return;
                if (_stuckTicks > StuckTicks)
                {
                    EnterState(PaladinState.Burrow, BurrowTicks);
                    return;
                }
            }

            NPC target = Target;
            Vector2 destination = Destination(owner);
            float dx = destination.X - Projectile.Center.X;

            float speed;
            if (target != null)
            {
                // К цели — до дистанции удара, не влезая в неё: меч длиннее краба.
                // Цель убегает — идёт к тому месту, где она будет
                float gap = EdgeGap(target) + Math.Sign(dx) * target.velocity.X * 8f;
                speed = gap > StopDistance ? ChaseSpeed : 0f;
            }
            else if (Math.Abs(dx) < ArriveDistance)
                speed = 0f;
            else
                speed = Math.Abs(dx) > RunDistance ? RunSpeed : WalkSpeed;

            float desired = Math.Sign(dx) * speed;
            // Строй: хозяин идёт — краб идёт с его скоростью и подтягивается к своему месту,
            // а не догоняет рывками «стоп — бегом»
            bool marching = target == null && Marching(owner, dx);
            if (marching)
            {
                float correction = MathHelper.Clamp(dx * MarchCatchUp, -MarchMaxCorrection, MarchMaxCorrection);
                desired = MathHelper.Clamp(owner.velocity.X + correction, -RunSpeed, RunSpeed);
                speed = Math.Abs(desired);
            }
            // Вплотную к цели (сама подошла) — пятится, лицом к ней: махать мечом в упор некрасиво
            if (target != null && _grounded && EdgeGap(target) < TooClose)
                desired = -Math.Sign(dx) * BackOffSpeed;
            float accel = _grounded ? (desired == 0f ? 0.35f : WalkAccel) : 0.1f;   // в воздухе почти не рулит
            Projectile.velocity.X = MathHelper.Lerp(Projectile.velocity.X, desired, accel);
            if (Math.Abs(Projectile.velocity.X) < 0.05f)
                Projectile.velocity.X = 0f;

            if (target != null)
                _facing = target.Center.X > Projectile.Center.X ? 1 : -1;
            else if (Math.Abs(Projectile.velocity.X) > 0.2f)
                _facing = Math.Sign(Projectile.velocity.X);
            else
                _facing = owner.GetModPlayer<CrabPaladinPlayer>().MarchDir;

            bool grounded = _grounded;
            bool wantsToMove = speed > 0f && Math.Abs(dx) > ArriveDistance * 3f;

            // Прыгает: упёрся в стену; место назначения на уступе прямо над ним;
            // впереди яма, а идти надо не вниз — перепрыгивает, а не сваливается
            if (grounded && wantsToMove)
            {
                bool ledgeAbove = target == null && destination.Y < Projectile.Bottom.Y - 40f && Math.Abs(dx) < 64f;
                bool gapAhead = !GroundAhead(Math.Sign(dx)) && destination.Y < Projectile.Bottom.Y + 48f;
                if (_blockedX || ledgeAbove || gapAhead)
                {
                    Projectile.velocity.Y = -JumpSpeed;
                    if (gapAhead)
                        Projectile.velocity.X = Math.Sign(dx) * Math.Max(Math.Abs(Projectile.velocity.X), WalkSpeed + 1f);
                }
            }

            // Застревание: хочет идти, а с места не сдвинулся
            if (wantsToMove && Math.Abs(Projectile.position.X - _lastX) < 0.5f)
                _stuckTicks++;
            else
                _stuckTicks = Math.Max(0, _stuckTicks - 2);
            _lastX = Projectile.position.X;

            if (!IsOwner || target == null)
                return;
            _chaseTicks++;
            if (_attackCooldown > 0)
                return;

            // Цель будет в дуге меча к моменту удара — замахивается, на земле или в прыжке.
            // На взлёте после удара снизу — не прерывает его, рубит уже на спуске
            if (!UppercutRising && InStrikeReach(target))
            {
                EnterState(PaladinState.Slash, SlashTicks);
                return;
            }

            // Цель над головой и близко — прыгает к ней, рубить будет в воздухе
            Vector2 aim = target.Center + target.velocity * MathHelper.Clamp(EdgeGap(target) / ChaseSpeed, 0f, 20f);
            float targetDx = Math.Abs(aim.X - Projectile.Center.X);
            float targetDy = Projectile.Bottom.Y - (aim.Y + target.height / 2f);   // > 0 — цель выше ног
            if (grounded && targetDx < JumpAtRangeX && targetDy > JumpAtMinDy && targetDy < JumpAtMaxDy)
            {
                // Прыжок с запасом по высоте: на вершине цель как раз в дуге
                float rise = MathHelper.Clamp(MathF.Sqrt(2f * Gravity * (targetDy + 10f)), 6f, 12f);
                float airTicks = rise / Gravity;
                float side = aim.X > Projectile.Center.X ? 1f : -1f;
                float vx = MathHelper.Clamp((aim.X - Projectile.Center.X - side * 24f) / airTicks, -JumpMaxSpeedX, JumpMaxSpeedX);
                Projectile.velocity = new Vector2(vx, -rise);
                Projectile.netUpdate = true;
            }
        }

        // Далеко по земле или застрял на пути к цели — проходит к ней под песком.
        // Долго гонится без толку, а вылезти рядом негде (летает над пропастью) — бросает её на время
        private bool TryTunnelOrGiveUp()
        {
            NPC target = Target;
            if (target == null || !_grounded)
                return false;
            bool far = Math.Abs(target.Center.X - Projectile.Center.X) > TunnelDistance;
            bool stuck = _stuckTicks > StuckTicks / 2;
            bool slow = _chaseTicks > GiveUpTicks;
            if (!far && !stuck && !slow)
                return false;

            if (TryFindEmergeNearTarget(target, out _))
            {
                _chaseTicks = 0;
                EnterState(PaladinState.Burrow, BurrowTicks);
                return true;
            }
            if (slow)
            {
                _ignoreNpc = target.whoAmI;
                _ignoreTicks = IgnoreTicks;
                _chaseTicks = 0;
                Target = null;
                Projectile.netUpdate = true;
            }
            return false;
        }

        // Есть ли земля (или платформа) на шаг впереди, не глубже двух блоков
        private bool GroundAhead(int dir)
        {
            Vector2 probe = new(Projectile.Center.X + dir * (Projectile.width / 2f + 10f) - 4f, Projectile.Bottom.Y);
            return Collision.SolidCollision(probe, 8, 32, acceptTopSurfaces: true);
        }

        // От середины краба до ближнего края цели по горизонтали
        private float EdgeGap(NPC target) => Math.Abs(target.Center.X - Projectile.Center.X) - target.width / 2f;

        // Цель окажется под дугой к началу удара: обе стороны сдвигаются на время замаха
        // (цель — своей скоростью, краб — своей, в воздухе и с гравитацией)
        private bool InStrikeReach(NPC target)
        {
            Rectangle arc = SwordArc();
            int grow = (int)Math.Max(0f, StartReach - (ReachFront - 10f));
            if (_facing < 0)
                arc.X -= grow;
            arc.Width += grow;

            float t = SlashWindupTicks;
            Vector2 selfShift = new(Projectile.velocity.X * t * 0.5f,   // на замахе тормозит
                _grounded ? 0f : Projectile.velocity.Y * t + 0.5f * Gravity * t * t);
            Vector2 lead = target.velocity * t - selfShift;
            if (lead.Length() > LeadMax)
                lead = Vector2.Normalize(lead) * LeadMax;
            Rectangle future = target.Hitbox;
            future.Offset((int)lead.X, (int)lead.Y);
            // Бьёт, если цель в дуге и сейчас, и через замах: медленная цель — сразу,
            // быстрая — только когда сама влетит под меч
            return arc.Intersects(future) && (arc.Intersects(target.Hitbox) || lead.LengthSquared() > 16f);
        }

        private void BeginSlash()
        {
            _slashHitSomething = false;
            for (int i = 0; i < Projectile.localNPCImmunity.Length; i++)
                Projectile.localNPCImmunity[i] = 0;
            NPC target = Target;
            if (target != null)
                _facing = target.Center.X > Projectile.Center.X ? 1 : -1;
        }

        private void AISlash()
        {
            int phase = SlashPhase;
            int elapsed = SlashElapsed;
            int phaseStart = 0;
            for (int i = 0; i < phase; i++)
                phaseStart += SlashFrameTicks[i];
            bool phaseBegan = elapsed == phaseStart;

            if (phase < SlashActiveFrom)
            {
                // Присел и замахнулся: стоит, разворот к цели ещё можно
                NPC target = Target;
                if (target != null)
                    _facing = target.Center.X > Projectile.Center.X ? 1 : -1;
                if (_grounded)
                    Projectile.velocity.X *= 0.6f;
            }
            else if (phase == SlashActiveFrom && phaseBegan)
            {
                // Смаз: шаг вперёд и свист клинка
                NPC target = Target;
                if (_grounded && (target == null || EdgeGap(target) > LungeIfGap))
                    Projectile.velocity.X = _facing * SlashLunge;
                if (!Main.dedServ)
                    SoundEngine.PlaySound(SoundID.Item1 with { Volume = 0.6f, Pitch = 0.35f, PitchVariance = 0.1f, MaxInstances = 4 }, Projectile.Center);
            }
            else if (_grounded)
            {
                Projectile.velocity.X *= 0.7f;
            }

            // Меч воткнулся в песок — пыль у кончика
            if (phase == SlashGroundFrame && phaseBegan && _grounded && !Main.dedServ)
            {
                Vector2 tip = new(Projectile.Center.X + _facing * 26f, Projectile.Bottom.Y);
                int dustType = King_crab.GroundDustType(tip);
                for (int i = 0; i < 4; i++)
                {
                    Dust sand = Dust.NewDustDirect(tip - new Vector2(4f, 4f), 8, 4, dustType);
                    sand.velocity = new Vector2(Main.rand.NextFloatDirection() * 1.5f, -Main.rand.NextFloat(0.8f, 2f));
                }
            }

            // Серия: цель ещё под мечом — из проносной сразу новый замах, без возврата в стойку
            // (проносная и замах оба в приседе, переход чистый)
            if (phase == SlashChainFrame && phaseBegan && IsOwner)
            {
                NPC target = Target;
                if (target != null && target.CanBeChasedBy(Projectile) && FacingTarget(target) && InStrikeReach(target))
                {
                    EnterState(PaladinState.Slash, SlashTicks);
                    BeginSlash();
                    return;
                }
            }

            if (Timer <= 0f && IsOwner)
            {
                _attackCooldown = AttackCooldownTicks;
                EnterState(PaladinState.Walk, 0);
            }
        }

        // Хозяин идёт по земле (или низко над ней), а краб уже рядом со своим местом
        private bool Marching(Player owner, float dx)
            => Math.Abs(owner.velocity.X) > 0.5f && Math.Abs(dx) < RunDistance && _grounded;

        private bool FacingTarget(NPC target) => (target.Center.X - Projectile.Center.X) * _facing > -target.width / 2f;

        private void AIBurrow()
        {
            if (Timer == BurrowTicks - 1 && !Main.dedServ)
            {
                SoundEngine.PlaySound(CrabSounds.KingBurrow with { Volume = 0.35f, Pitch = 0.4f }, Projectile.Center);
                if (_charging)
                    DiveFx();
            }
            _sink = FrameHeight * (1f - Math.Max(0f, Timer) / BurrowTicks);
            SandSpray(3);

            if (Timer <= 0f && IsOwner)
            {
                _stuckTicks = 0;
                EnterState(PaladinState.Hidden, _charging ? _chargeDelay : 0);
                _chargeDelay = 0;
            }
        }

        private void AIHidden(Player owner)
        {
            _sink = FrameHeight;
            Projectile.Center = owner.Center;   // держится рядом, чтобы не выпасть из обновляемой зоны
            if (!IsOwner || Timer > 0f)
                return;
            Timer = HiddenCheckInterval;

            // Ушёл под песок за целью — вылезает рядом с ней, мордой к ней; иначе у хозяина
            NPC target = Target;
            if (target != null && target.CanBeChasedBy(Projectile) && TryFindEmergeNearTarget(target, out Vector2 atTarget))
            {
                Projectile.Bottom = atTarget;
                _facing = target.Center.X > atTarget.X ? 1 : -1;
                // По рогу — под целью гудит земля, потом удар снизу; иначе вылезает на дистанции удара
                if (_charging)
                {
                    float ground = CrabMage.GroundBelow(target.Center.X, target.Bottom.Y - 16f);
                    if (!float.IsNaN(ground) && ground - target.Bottom.Y <= MaxTargetGroundGap)
                        Projectile.Bottom = new Vector2(target.Center.X, ground);
                    _uppercut = true;
                    _charging = false;
                    EnterState(PaladinState.Rumble, RumbleTicks);
                    return;
                }
                EnterState(PaladinState.Emerge, EmergeTicks);
                return;
            }
            if (TryFindEmergePoint(owner, out Vector2 bottom))
            {
                Projectile.Bottom = bottom;
                // Цель по рогу недосягаема из-под песка (летает) — вылезает у хозяина и гонится за ней
                if (!_charging || target == null || !target.CanBeChasedBy(Projectile))
                    Target = null;
                _charging = false;
                EnterState(PaladinState.Emerge, EmergeTicks);
            }
        }

        private void AIEmerge()
        {
            int total = _uppercut ? UppercutEmergeTicks : EmergeTicks;
            if (Timer == total - 1 && !Main.dedServ)
            {
                if (_uppercut)
                    UppercutBurstFx();
                else
                    SoundEngine.PlaySound(CrabSounds.ShellEmerge with { Volume = 0.4f, Pitch = 0.3f }, Projectile.Center);
            }
            _sink = FrameHeight * Math.Max(0f, Timer) / total;
            SandSpray(Timer > total - 4 ? 6 : 2);

            if (Timer <= 0f)
            {
                _sink = 0f;
                if (IsOwner)
                {
                    if (_uppercut)
                        Launch();
                    else
                        EnterState(PaladinState.Walk, 0);
                }
            }
        }

        private void SandSpray(int count)
        {
            if (Main.dedServ)
                return;
            Vector2 ground = new(Projectile.Center.X, _groundY == 0f ? Projectile.Bottom.Y : _groundY);
            int dustType = King_crab.GroundDustType(ground);
            for (int i = 0; i < count; i++)
            {
                Dust sand = Dust.NewDustDirect(ground - new Vector2(Projectile.width / 2f, 4f), Projectile.width, 4, dustType);
                sand.velocity = new Vector2(Main.rand.NextFloatDirection() * 2f, -Main.rand.NextFloat(1f, 3.5f));
            }
        }

        private void EnterState(PaladinState state, int ticks)
        {
            State = state;
            Timer = ticks;
            Projectile.netUpdate = true;
        }

        // Куда идти: к цели, иначе на своё место в строю за спиной хозяина
        private Vector2 Destination(Player owner)
        {
            NPC target = Target;
            if (target != null)
                return target.Bottom;
            return new Vector2(FormationX(owner), owner.Bottom.Y);
        }

        // Своё место в строю: за спиной по ходу строя, по порядку
        private float FormationX(Player owner)
        {
            int dir = owner.GetModPlayer<CrabPaladinPlayer>().MarchDir;
            return owner.Center.X - dir * (IdleOffset + FormationIndex() * IdleSpacing);
        }

        private int FormationIndex()
        {
            int index = 0;
            foreach (Projectile other in Main.ActiveProjectiles)
            {
                if (other.type == Type && other.owner == Projectile.owner && other.whoAmI < Projectile.whoAmI)
                    index++;
            }
            return index;
        }

        private NPC FindTarget(Player owner)
        {
            if (owner.HasMinionAttackTargetNPC)
            {
                NPC marked = Main.npc[owner.MinionAttackTargetNPC];
                if (marked.CanBeChasedBy(Projectile) && Projectile.Distance(marked.Center) < WhistleRange)
                    return marked;
            }

            // Свою цель держит до конца, а не перескакивает на «ближайшего» посреди подхода
            NPC current = Target;
            if (current != null && current.CanBeChasedBy(Projectile) && owner.Distance(current.Center) < TargetKeepRange)
                return current;

            NPC best = null;
            float bestDistance = float.MaxValue;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (!npc.CanBeChasedBy(Projectile) || owner.Distance(npc.Center) > TargetRange || npc.whoAmI == _ignoreNpc)
                    continue;
                // Ближняя к нему, а не к хозяину; ту, что уже рубит другой паладин, берёт неохотно —
                // крабы расходятся по разным врагам, а не толпятся у одного
                float distance = Projectile.Distance(npc.Center) + SharedTargetPenalty * OthersOn(npc);
                if (distance >= bestDistance)
                    continue;
                bool visible = Collision.CanHitLine(Projectile.position, Projectile.width, Projectile.height, npc.position, npc.width, npc.height)
                    || Collision.CanHitLine(owner.position, owner.width, owner.height, npc.position, npc.width, npc.height);
                if (!visible)
                    continue;
                best = npc;
                bestDistance = distance;
            }
            return best;
        }

        private int OthersOn(NPC npc)
        {
            int count = 0;
            foreach (Projectile other in Main.ActiveProjectiles)
            {
                if (other.whoAmI != Projectile.whoAmI && other.type == Type && other.owner == Projectile.owner
                    && (int)other.ai[2] - 1 == npc.whoAmI)
                    count++;
            }
            return count;
        }

        // Вылезает на своё место в строю, иначе рядом с хозяином. Земля должна быть рядом
        // с ногами хозяина, а над ней — место под краба
        private bool TryFindEmergePoint(Player owner, out Vector2 bottom)
        {
            // Своё место, потом рядом с ним и у ног: на склоне или в ямке точное место бывает занято тайлом
            float formationX = FormationX(owner);
            foreach (float x in new[] { formationX, formationX + 20f, formationX - 20f, owner.Center.X,
                owner.Center.X - 24f, owner.Center.X + 24f, formationX + 44f, formationX - 44f })
            {
                float ground = CrabMage.GroundBelow(x, owner.Bottom.Y - 8f);
                if (float.IsNaN(ground) || ground - owner.Bottom.Y > MaxEmergeDrop)
                    continue;
                Vector2 topLeft = new(x - Projectile.width / 2f, ground - Projectile.height - 2f);
                if (Collision.SolidCollision(topLeft, Projectile.width, Projectile.height))
                    continue;
                bottom = new Vector2(x, ground);
                return true;
            }
            bottom = default;
            return false;
        }

        // Точка выхода у цели: на дистанции удара, со стороны хозяина (потом с другой).
        // Земля под целью должна быть близко, иначе вылезать бессмысленно
        private bool TryFindEmergeNearTarget(NPC target, out Vector2 bottom)
        {
            Player owner = Main.player[Projectile.owner];
            float side = owner.Center.X < target.Center.X ? -1f : 1f;
            float offset = target.width / 2f + StopDistance - 4f;
            foreach (float s in new[] { side, -side })
            {
                float x = target.Center.X + s * offset;
                float ground = CrabMage.GroundBelow(x, target.Bottom.Y - 16f);
                if (float.IsNaN(ground) || ground - target.Bottom.Y > MaxTargetGroundGap || owner.Distance(new Vector2(x, ground)) > TargetKeepRange)
                    continue;
                Vector2 topLeft = new(x - Projectile.width / 2f, ground - Projectile.height - 2f);
                if (Collision.SolidCollision(topLeft, Projectile.width, Projectile.height))
                    continue;
                bottom = new Vector2(x, ground);
                return true;
            }
            bottom = default;
            return false;
        }

        private void UpdateLanding()
        {
            if (_landTicks > 0)
                _landTicks--;
            if (_justLanded && _uppercutAir)
            {
                _uppercutAir = false;
                _landTicks = 10;
                UppercutLandFx();
                return;
            }
            if (_justLanded && !Main.dedServ)
            {
                _landTicks = 6;
                SoundEngine.PlaySound(CrabSounds.KnightStep with { Volume = 0.35f }, Projectile.Bottom);
            }
        }

        // ================= Отрисовка =================

        private void Animate()
        {
            switch (State)
            {
                case PaladinState.Slash:
                    _frame = FrameSlash + SlashPhase;
                    return;
                case PaladinState.Burrow:
                case PaladinState.Hidden:
                case PaladinState.Rumble:
                    _frame = FrameLand;      // присел и ушёл в песок
                    return;
                case PaladinState.Emerge:
                    _frame = FrameRise;      // вытянулся, выбираясь
                    return;
            }

            // Взлёт с ударом снизу: кадр смаза клинка, крутится (PreDraw)
            if (UppercutRising)
            {
                _frame = FrameSlash + SlashActiveFrom;
                return;
            }
            if (!_grounded)
            {
                _frame = Projectile.velocity.Y < 0f ? FrameRise : FrameFall;
                return;
            }
            if (_landTicks > 0)
            {
                _frame = FrameLand;
                return;
            }

            bool walking = Math.Abs(Projectile.velocity.X) > 0.3f;
            // В строю — общий шаг: все крабы переставляют ноги в такт
            Player owner = Main.player[Projectile.owner];
            if (walking && State == PaladinState.Walk && Target == null && Marching(owner, Destination(owner).X - Projectile.Center.X))
            {
                double step = owner.GetModPlayer<CrabPaladinPlayer>().MarchCounter;
                _clip = ClipWalk;
                _frame = ClipWalk.Advance(ref step, 0.0);
                return;
            }
            SheetClip clip = walking ? ClipWalk : ClipIdle;
            if (clip.Start != _clip.Start)
            {
                _clip = clip;
                _frameCounter = 0;
            }
            double delta = walking ? Math.Min(Math.Abs(Projectile.velocity.X) / WalkAnimSpeed, MaxWalkAnimRate) : 1.0;
            _frame = _clip.Advance(ref _frameCounter, delta);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (State is PaladinState.Hidden or PaladinState.Rumble)
                return false;

            Texture2D sheet = TextureAssets.Projectile[Type].Value;
            int frames = Math.Max(1, sheet.Height / FrameHeight);
            Rectangle source = new(0, Math.Min(_frame, frames - 1) * FrameHeight, FrameWidth, FrameHeight);
            // Лист нарисован мордой вправо; при отражении точка привязки зеркалится
            bool flip = _facing < 0;
            // Вращение на взлёте — вокруг середины панциря; без вращения то же, что от ног
            Vector2 origin = new(flip ? FrameWidth - OriginX : OriginX, FrameHeight - BodyCenterUp);
            Vector2 drawPos = Projectile.Bottom + new Vector2(0f, Projectile.gfxOffY + _sink - BodyCenterUp) - Main.screenPosition;
            drawPos = drawPos.Floor();

            bool clipped = _sink > 0f;
            if (clipped)
                SoAVfx.BeginClippedAbove(Main.spriteBatch, (_groundY == 0f ? Projectile.Bottom.Y : _groundY) + 2f);
            Main.EntitySpriteDraw(sheet, drawPos, source, lightColor, _spin, origin,
                1f, flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0);
            if (clipped)
                SoAVfx.EndClipped(Main.spriteBatch);
            return false;
        }
    }
}
