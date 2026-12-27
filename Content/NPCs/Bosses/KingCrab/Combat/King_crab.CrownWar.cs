using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Content.Projectiles;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    // «БОРЬБА ЗА КОРОНУ» — финал боя, на 20% HP. Сразу к борьбе — /soacrabcrown (dev-сборка).
    //
    // Море слушается того, на ком корона. С короля её сбивают — дальше за неё дерутся:
    //   • корона на игроке — король гонится за ним, разгоняется и отбирает её клешнями
    //     (King_crab.CrownSnatch.cs), любое его попадание её выбивает;
    //     его волны разворачиваются, и море шлёт на короля новые;
    //   • корона на песке — король бежит к ней (спина открыта), берёт клешнёй и несёт на голову;
    //     выхватить её можно до последнего;
    //   • корона на короле — он бьёт волнами;
    //   • короля держит водяной щит: удары его трескают, лопнул — король оглушён, без короны, и только
    //     теперь теряет здоровье. Совсем убить его уроном нельзя;
    //   • большая волна по таймеру: у кого корона, когда она дошла, — того она слушается. Корона у игрока —
    //     уносит короля, конец боя. Иначе бьёт всех игроков, и начинается новый круг.
    // Бросок короны (клавиша выброса предмета) — пас союзнику или приманка, он же сбрасывает разгон.
    //
    // Это режим поверх обычного AI: рывок, прыжок и хлопок — те же стейты с теми же телеграфами,
    // меняются цель, выбор атаки и ходьба. Кто владеет короной, где она и чья волна — решает сервер
    // (SendWar); полёт короны каждая машина считает сама из присланной скорости.
    public partial class King_crab
    {
        // ---------- КОРОНА ----------
        private const int CrownLoose = -1;             // владелец: лежит или летит
        private const int CrownOnKing = -2;            // владелец: король; >= 0 — номер игрока
        private const int WarCrownWidth = 40;
        private const int WarCrownHeight = 30;
        private const float WarCrownGravity = 0.35f;
        private const float WarCrownMaxFall = 12f;
        private const float WarThrowSpeed = 13f;
        private const float WarThrowLift = 3f;
        private const int WarThrowLockTicks = 45;      // бросивший не ловит её сам в тот же миг
        private const int WarHurtLockTicks = 120;      // выбили — подобрать должен другой (или погодя)
        private const int WarLooseMaxTicks = 480;      // застряла, где король не достанет, — море несёт её к нему
        private const float WarCrownLostDepth = 900f;  // провалилась ниже короля
        private const float WarArenaRadius = 2600f;    // дальше от места, где началась борьба, корона с игрока слетает

        // ---------- КОРОЛЬ ----------
        private const float WarHealthFloor = 0.05f;    // ниже не падает: добивает его только волна
        private const float WarShieldShare = 0.18f;    // доля здоровья, которую держит щит
        private const int WarBreakTicks = 90;          // щит лопнул: столько король оглушён и без щита
        private const int WarShieldGrowTicks = 20;
        private const int WarShieldPopTicks = 24;
        private const int WarShieldFlashTicks = 6;
        private static readonly Vector2 WarShieldSize = new(408f, 330f); // сама оболочка: король с клешнями внутри
        private static readonly Vector2 WarShieldQuad = new(520f, 420f); // с запасом на волны по краю, наклон и пену
        private const float WarShieldFlowSpeed = 3f;                     // течение воды по щиту; у побитого до 2,5 раз быстрее
        private const float WarShieldLeanMax = 44f;                      // верхушка отстаёт от бегущего короля, px
        private const int WarSnatchStaggerTicks = 60;  // корону выхватили из-под клешни — опешил
        private const int WarGrabGraceTicks = 40;      // только что схватил — касание туши ещё не ранит
        private const float WarDonReach = 160f;        // корона под клешнёй
        private const float WarDonHeight = 260f;
        private const float WarChaseSpeedMin = 6f;
        private const float WarChaseSpeedMax = 11f;
        private const float WarFetchSpeed = 8f;        // бежит к короне на песке
        private const float WarCrownedSpeed = 4f;
        private const float WarExhaustedSpeed = 0.7f;  // выбит до пола здоровья
        private const float WarAccel = 0.35f;
        private const int WarKeepAliveTicks = 60;      // носитель убегает далеко за экран — король не исчезает
        private const int WarFrenzyTicks = 720;        // за столько разгоняется до предела на одном носителе
        private const float WarFrenzyPerPlayer = 0.2f; // и настолько быстрее за каждого лишнего игрока
        private const float WarPauseCalm = 48f;
        private const float WarPauseFrenzy = 18f;
        private const float WarPauseCrowned = 55f;

        // ---------- МОРЕ ----------
        private const int WarTideDamage = 60;
        private const float WarTideOvershoot = 2000f;  // сколько волна проходит за последним игроком: от неё не убежать
        private const float WarWindInhale = -1.7f;     // море втягивает воздух: дождь летит в море
        private const float WarWindSurge = 2.2f;       // волна гонит перед собой шквал
        private const int WarTideFirstTicks = 1800;    // до первой большой волны
        private const int WarTideNextTicks = 1200;
        private const float WarTideDistance = 1500f;   // волна встаёт дальше в море, чем все участники
        private const int WarTideRise = 110;
        private const int WarTamedInterval = 150;      // море шлёт на короля волну раз в столько тиков
        private const float WarTamedPush = 9f;
        private const int WarTamedCalm = 150;          // и сбивает ему столько тиков разгона
        private const int WarTakenTicks = 100;
        private const float WarTakenBehind = 250f;     // труба волны: за передним краем и над основанием
        private const float WarTakenHeight = 300f;

        private const float WarBeamHeight = 420f;      // столб света над лежащей короной
        private const float WarBeamWidth = 44f;
        private const float LooseCrownMinLight = 0.6f;

        private const byte TideUndecided = 0;
        private const byte TideTakesKing = 1;
        private const byte TideStrikesPlayers = 2;

        // Предохранитель: финалу что-то так и не даёт начаться (вода без берега, застрял) — столько ждём,
        // и король умирает обычной сценой смерти
        private const int FinaleGiveUpTicks = 900;
        private const string FinaleBusyReply = "The King is busy (intro, underground, court, rage, finale or dying). Try again in a moment.";

        // ---------- СОСТОЯНИЕ (шлётся: SendWar) ----------
        private bool _war;
        private int _warOwner = CrownOnKing;
        private Vector2 _warPos;          // низ короны, мир
        private Vector2 _warVel;
        private int _warLockedPlayer = -1;
        private int _warLockTicks;
        private int _warHeldTicks;        // разгон короля: сколько корона на одном игроке
        private int _warTide;             // тиков до большой волны
        private float _warHomeX;          // середина арены: где корону сбили
        private bool _warTideOut;         // волна уже идёт
        private byte _warVerdict;
        private int _warShieldDamage;
        private int _warShieldDown;       // щита нет ещё столько тиков
        private int _warLifeSeen;         // здоровье в прошлый тик

        private bool _finaleBegun;        // шлётся всегда: клиент, который бьёт, должен знать, можно ли добить

        // Только сервер
        private int _finaleWait;
        private int _greatWaveProj = -1;
        private int _warLooseTicks;

        // Только клиент
        private int _warSeenOwner = CrownOnKing;
        private byte _warSeenVerdict;
        private int _warShieldAge;        // тиков с последнего появления или разрыва щита
        private bool _warShieldSeen;
        private int _warShieldFlash;
        private float _warShieldFlow, _warShieldLean, _warShieldLeanVel, _warShieldBreakHurt;
        private Vector4 _warShieldBreak = new(0f, -0.6f, 0.8f, 0f);
        private readonly Vector4[] _warShieldHits = { -Vector4.UnitW, -Vector4.UnitW, -Vector4.UnitW, -Vector4.UnitW }; // xyz — точка на шаре, w — возраст, с
        private int _warShieldHitNext, _warShieldRippleWait;
        private bool _warCrownOut;        // корона не на голове: после режима её надо вернуть обычной логике

        internal bool InCrownWar => _war && State != CrabState.Dying;
        private bool WarCrownWorn => _warOwner == CrownOnKing;
        // Бежит за короной или её только что схватили: к королю можно подойти вплотную
        private bool WarBodyHarmless => InCrownWar && State == CrabState.Scuttle
            && (_warOwner == CrownLoose || (_warOwner >= 0 && _warHeldTicks < WarGrabGraceTicks));
        private bool WarExhausted => NPC.life <= NPC.lifeMax * WarHealthFloor + 1f;

        // 0 — только что схватил, 1 — король на пределе скорости
        private float WarFrenzy()
        {
            float full = WarFrenzyTicks / (1f + WarFrenzyPerPlayer * Math.Max(0, WarPlayerCount() - 1));
            return MathHelper.Clamp(_warHeldTicks / full, 0f, 1f);
        }

        private bool InWarArena(Player p) => p.active && !p.dead && !p.ghost && Math.Abs(p.Center.X - _warHomeX) < WarArenaRadius;

        private int WarPlayerCount()
        {
            int count = 0;
            foreach (Player p in Main.ActivePlayers)
                if (InWarArena(p))
                    count++;
            return count;
        }

        internal static King_crab FindCrownWar()
        {
            int index = NPC.FindFirstNPC(ModContent.NPCType<King_crab>());
            return index >= 0 && Main.npc[index].ModNPC is King_crab { _war: true } king ? king : null;
        }

        internal bool WearsCrown(Player player) => InCrownWar && _warOwner == player.whoAmI;

        // Корона у игроков — море за них: каждый участник в пузыре (PlayerBubbles). Клешня в схватке его прокалывает
        internal bool SeaFavours(Player player) => InCrownWar && _warOwner >= 0 && InWarArena(player) && ClashHolder != player.whoAmI;

        #region Вход и главный тик

        private int FinaleLife => Math.Max(1, (int)(NPC.lifeMax * FinaleThreshold));

        // Порог финала пройден, а сам финал ещё не начался
        private bool FinalePending => NPC.life <= FinaleLife && !_finaleBegun;

        private bool FinaleReady => FinalePending && State == CrabState.Scuttle && !PassingThroughTiles && !_swimming;

        private void UpdateFinaleWait()
        {
            if (!FinalePending)
            {
                _finaleWait = 0;
                return;
            }
            // Ярость — по вине игрока, и кончается, как только он вернётся: её не считаем
            if (InOceanRage || ++_finaleWait < FinaleGiveUpTicks)
                return;
            _finaleBegun = true;
            NPC.netUpdate = true;
        }

        private bool FinaleBusy => _war || PassingThroughTiles || State is CrabState.Dying or CrabState.Intro
            or CrabState.Phase2Transition or CrabState.CourtDuel or CrabState.OceanRage;

        // Только сервер или одиночная игра
        internal string DebugCrownWar(int tideTicks)
        {
            if (FinaleBusy)
                return FinaleBusyReply;
            BeginCrownWar();
            if (tideTicks > 0)
                _warTide = tideTicks;
            return "The fight for the crown begins.";
        }

        private void BeginCrownWar()
        {
            _war = true;
            _finaleBegun = true;
            _phase2Announced = true; // /soacrabcrown до фазы 2: её кат-сцену и свиту пропускаем
            _warOwner = CrownOnKing;
            _warHomeX = NPC.Center.X;
            _warTide = WarTideFirstTicks;
            _warTideOut = false;
            _warVerdict = TideUndecided;
            NPC.life = FinaleLife;
            _warLifeSeen = NPC.life;
            _warShieldDamage = 0;
            _warShieldDown = WarCallTicks + 60; // щит встанет, когда он очнётся без короны; запас — на задержку сети
            _attackBag.Clear();
            _territoryWarnTimer = 0;
            EnterState(CrabState.CrownCall, WarCallTicks);
        }

        // Каждый тик AI, до стейта. Цель — носитель, если он есть
        private void CrownWarTick(ref Player target)
        {
            NPC.DiscourageDespawn(WarKeepAliveTicks);
            if (_warLockTicks > 0)
                _warLockTicks--;
            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                _clashCooldown = Math.Max(0, _clashCooldown - 1);
                _digCooldown = Math.Max(0, _digCooldown - 1);
                _snatchAge = State == CrabState.CrownSnatch && SubState == SnatchSubLunge ? 0 : Math.Min(_snatchAge + 1, ClashLateTicks);
            }

            TickWarCrown();
            TickWarDamage();
            TickWarTide();

            if (_warOwner >= 0)
            {
                _warHeldTicks++;
                NPC.target = _warOwner;
            }
            target = Main.player[NPC.target];
        }

        #endregion

        #region Корона: владелец и полёт

        private void TickWarCrown()
        {
            bool server = Main.netMode != NetmodeID.MultiplayerClient;
            if (_warOwner >= 0)
            {
                Player bearer = Main.player[_warOwner];
                _warPos = WarHeadPoint(bearer);
                if (!server)
                    return;
                if (!bearer.active || bearer.dead || bearer.ghost)
                    LoosenCrown(_warPos, new Vector2(0f, -4f), -1, 0);
                else if (!InWarArena(bearer))
                    TossCrownToKing(_warOwner);
                else if (_warHeldTicks % WarTamedInterval == WarTamedInterval - 1)
                    SendTamedWave(bearer);
                return;
            }
            if (_warOwner == CrownInClaw)
            {
                CarryCrown();
                if (server && !ClawLostCrown())
                    TouchWarCrown();
                return;
            }
            if (_warOwner != CrownLoose)
                return;

            FlyWarCrown();
            if (!server)
                return;

            _warLooseTicks++;
            if (_warVel != Vector2.Zero && _warLooseTicks % 15 == 0)
                NPC.netUpdate = true;

            bool lost = _warPos.Y > NPC.Bottom.Y + WarCrownLostDepth;
            if (lost || (_warLooseTicks > WarLooseMaxTicks && State != CrabState.CrownDon))
            {
                TossCrownToKing(-1);
                return;
            }

            if (!TouchWarCrown() && State == CrabState.CrownPounce && SubState >= 1f && PounceBox().Intersects(WarCrownBox()))
                TakeCrownInClaw();
        }

        private Rectangle WarCrownBox()
            => new((int)_warPos.X - WarCrownWidth / 2 - 4, (int)_warPos.Y - WarCrownHeight - 6, WarCrownWidth + 8, WarCrownHeight + 10);

        // Коснулся — надел. Только сервер
        private bool TouchWarCrown()
        {
            Rectangle box = WarCrownBox();
            foreach (Player p in Main.ActivePlayers)
            {
                if (!InWarArena(p) || (p.whoAmI == _warLockedPlayer && _warLockTicks > 0) || !p.Hitbox.Intersects(box))
                    continue;
                GiveCrown(p.whoAmI);
                return true;
            }
            return false;
        }

        private void FlyWarCrown()
        {
            _warVel.Y = Math.Min(_warVel.Y + WarCrownGravity, WarCrownMaxFall);
            // Упала в море — волна выносит её обратно на берег
            if (_warVel.Y >= 0f && WaterAt(_warPos - new Vector2(0f, 6f)))
                _warVel = new Vector2(-KingCrabStorm.SeaDirection(_warPos.X) * 7f, -9f);

            Vector2 corner = _warPos - new Vector2(WarCrownWidth / 2f, WarCrownHeight);
            Vector2 moved = Collision.TileCollision(corner, _warVel, WarCrownWidth, WarCrownHeight);
            _warPos += moved;
            if (moved.X != _warVel.X)
                _warVel.X *= -0.4f;
            if (moved.Y == _warVel.Y)
                return;
            bool bounce = _warVel.Y > 4f;
            _warVel = _warVel.Y < 0f ? new Vector2(_warVel.X, 0f)
                : bounce ? new Vector2(_warVel.X * 0.6f, -_warVel.Y * 0.35f)
                : Vector2.Zero;
        }

        private static Vector2 WarHeadPoint(Player p) => p.Top + new Vector2(0f, 8f + p.gfxOffY);

        // Дальше — только сервер
        private void LoosenCrown(Vector2 from, Vector2 velocity, int lockedPlayer, int lockTicks)
        {
            _warOwner = CrownLoose;
            _warPos = from;
            _warVel = velocity;
            _warLockedPlayer = lockedPlayer;
            _warLockTicks = lockTicks;
            _warLooseTicks = 0;
            _warHeldTicks = 0;
            NPC.netUpdate = true;
        }

        private void GiveCrown(int owner)
        {
            _warOwner = owner;
            _warVel = Vector2.Zero;
            _warHeldTicks = 0;
            NPC.netUpdate = true;
            if (owner < 0)
                return;
            TameWaves();
            if (State == CrabState.CrownDon)
                EnterState(CrabState.Stagger, WarSnatchStaggerTicks);
        }

        // Падает рядом с королём: носитель сбежал с арены или корона застряла
        private void TossCrownToKing(int lockedPlayer)
        {
            Vector2 from = NPC.Top - new Vector2(0f, 20f);
            LoosenCrown(from, new Vector2(NPC.spriteDirection * 2f, -5f), lockedPlayer, WarHurtLockTicks);
        }

        internal void ThrowCrown(int player, Vector2 aim)
        {
            if (!InCrownWar || _warOwner != player || InClash || !float.IsFinite(aim.X + aim.Y))
                return;
            Player p = Main.player[player];
            Vector2 velocity = aim.SafeNormalize(new Vector2(p.direction, 0f)) * WarThrowSpeed + p.velocity * 0.3f;
            LoosenCrown(WarHeadPoint(p), velocity - new Vector2(0f, WarThrowLift), player, WarThrowLockTicks);
        }

        internal static void ReceiveCrownThrow(BinaryReader reader, int whoAmI)
        {
            Vector2 aim = new(reader.ReadSingle(), reader.ReadSingle());
            if (Main.netMode == NetmodeID.Server)
                FindCrownWar()?.ThrowCrown(whoAmI, aim);
        }

        // Удар короля по носителю выбивает корону. Зовётся на сервере: Player.Hurt клиента доходит и туда
        internal void OnBearerHurt(Player player, Terraria.DataStructures.PlayerDeathReason source)
        {
            if (!WearsCrown(player))
                return;
            int proj = source.SourceProjectileType;
            bool byKing = source.SourceNPCIndex == NPC.whoAmI
                || proj == ModContent.ProjectileType<KingCrabWave>()
                || proj == ModContent.ProjectileType<KingCrabShockwave>()
                || proj == ModContent.ProjectileType<KingCrabBubble>()
                || proj == ModContent.ProjectileType<KingCrabSandClaw>();
            if (!byKing)
                return;
            int away = Math.Sign(player.Center.X - NPC.Center.X);
            LoosenCrown(WarHeadPoint(player), new Vector2((away == 0 ? 1 : away) * 6f, -8f), player.whoAmI, WarHurtLockTicks);
        }

        #endregion

        #region Урон по королю

        // Щит держит всё, здоровье под ним не тратится. Урон считаем по убыли здоровья: удар клиента
        // приходит на каждую машину, поэтому трещины растут у всех одинаково, а ломает щит сервер
        private void TickWarDamage()
        {
            bool server = Main.netMode != NetmodeID.MultiplayerClient;
            int taken = Math.Max(0, _warLifeSeen - NPC.life);
            if (server && _warOwner == CrownInClaw)
                _warClawHurt += taken;
            if (taken > 0 && !Main.dedServ && ClashHolder == Main.myPlayer)
                Main.LocalPlayer.GetModPlayer<CrownClashPlayer>().AllyStrike(taken / (float)NPC.lifeMax);
            if (_warShieldDown > 0)
            {
                _warShieldDown--;
                NPC.life = Math.Max(NPC.life, (int)(NPC.lifeMax * WarHealthFloor));
            }
            else
            {
                NPC.life = _warLifeSeen;
                _warShieldDamage += taken;
                if (server && _warShieldDamage >= NPC.lifeMax * WarShieldShare && CanBeStaggered)
                    BreakWarShield();
            }
            _warLifeSeen = NPC.life;
        }

        private bool WarShieldUp => InCrownWar && _warShieldDown <= 0;
        private float WarShieldCracks => MathHelper.Clamp(_warShieldDamage / (NPC.lifeMax * WarShieldShare), 0f, 1f);

        // В прыжке, с игроком в клешне и в схватке за корону атаку не обрываем: щит лопнет, когда король встанет на лапы
        private bool CanBeStaggered => !_swimLeap && !InGripCatchStage && !InClash && (_swimming || (!NPC.noTileCollide && Landed()));

        // Щит лопнул: король оглушён и открыт, корона с него слетает
        private void BreakWarShield()
        {
            _warShieldDamage = 0;
            _warShieldDown = WarBreakTicks;
            if (WarCrownWorn || _warOwner == CrownInClaw)
            {
                Player target = Main.player[NPC.target];
                int toPlayer = Math.Sign(target.Center.X - NPC.Center.X);
                Vector2 launch = State == CrabState.CrownCall ? new Vector2(CallLaunchSpeed, -CallLaunchLift) : new Vector2(6f, -9f);
                launch.X *= toPlayer == 0 ? NPC.spriteDirection : toPlayer;
                LoosenCrown(WarCrownWorn ? NPC.Top - new Vector2(0f, 10f) : _warPos, launch, -1, 0);
            }
            _vulnerableTimer = Math.Max(_vulnerableTimer, WarBreakTicks);
            EnterState(CrabState.Stagger, WarBreakTicks);
        }

        #endregion

        #region Море

        // Волны короля, что уже катятся, разворачиваются на него
        private void TameWaves()
        {
            int type = ModContent.ProjectileType<KingCrabWave>();
            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (p.type != type || p.ai[0] != 0f)
                    continue;
                p.ai[0] = KingCrabWave.Tamed;
                int dir = Math.Sign(NPC.Center.X - p.Center.X);
                p.velocity.X = Math.Abs(p.velocity.X) * (dir == 0 ? 1 : dir);
                p.netUpdate = true;
            }
        }

        private void SendTamedWave(Player bearer)
        {
            float ground = KingCrabTidalWall.GroundBelow(bearer.Center.X, bearer.Bottom.Y - 24f, 400f);
            int dir = Math.Sign(NPC.Center.X - bearer.Center.X);
            if (float.IsNaN(ground) || dir == 0)
                return;
            Projectile.NewProjectile(NPC.GetSource_FromAI(), new Vector2(bearer.Center.X, ground - 30f), new Vector2(dir * 8f, 0f),
                ModContent.ProjectileType<KingCrabWave>(), ProjDamage(TsunamiWaveDamage), 0f, Main.myPlayer,
                KingCrabWave.Tamed, SweepWaveTravelTicks);
        }

        // Прирученная волна достала короля: отбросила и сбила разгон. Только машина-владелец снаряда — сервер
        internal void OnTamedWaveHit(int dir)
        {
            if (!InCrownWar || State == CrabState.CrownTaken)
                return;
            NPC.velocity.X = dir * WarTamedPush;
            _warHeldTicks = Math.Max(0, _warHeldTicks - WarTamedCalm);
            NPC.netUpdate = true;
        }

        private void TickWarTide()
        {
            if (!_warTideOut && _warTide > 0 && State != CrabState.CrownCall)
                _warTide--;
            if (Main.netMode == NetmodeID.MultiplayerClient || State == CrabState.CrownTaken)
                return;

            if (!_warTideOut)
            {
                if (_warTide <= 0)
                    SpawnWarTide();
                return;
            }

            Projectile wave = CurrentGreatWave();
            int dir = GreatWaveDir;
            WarSpan(out float seaMost, out float landMost);
            bool risen = wave == null || wave.localAI[0] >= KingCrabTidalWall.RiseTicksOf(wave);
            if (_warVerdict == TideUndecided && risen && (wave == null || (wave.Center.X - seaMost) * dir > -40f))
            {
                _warVerdict = _warOwner >= 0 ? TideTakesKing : TideStrikesPlayers;
                NPC.netUpdate = true;
            }

            if (_warVerdict == TideTakesKing && (wave == null || (wave.Center.X - NPC.Center.X) * dir > 0f))
            {
                NPC.velocity = Vector2.Zero;
                _swimLeap = false;
                _warShieldDown = WarTakenTicks * 2;
                EnterState(CrabState.CrownTaken, WarTakenTicks);
            }
            else if (_warVerdict == TideStrikesPlayers && (wave == null || KingCrabTidalWall.HasPassed(wave, landMost)))
            {
                _warTideOut = false;
                _warVerdict = TideUndecided;
                _warTide = WarTideNextTicks;
                NPC.netUpdate = true;
            }
        }

        // Крайние X короля и участников: со стороны моря и со стороны суши
        private void WarSpan(out float seaMost, out float landMost)
        {
            int sea = KingCrabStorm.SeaDirection(NPC.Center.X);
            seaMost = landMost = NPC.Center.X;
            foreach (Player p in Main.ActivePlayers)
            {
                if (!InWarArena(p))
                    continue;
                seaMost = sea > 0 ? Math.Max(seaMost, p.Center.X) : Math.Min(seaMost, p.Center.X);
                landMost = sea > 0 ? Math.Min(landMost, p.Center.X) : Math.Max(landMost, p.Center.X);
            }
        }

        private void SpawnWarTide()
        {
            WarSpan(out float seaMost, out float landMost);
            float ground = KingCrabTidalWall.GroundBelow(NPC.Center.X, NPC.Bottom.Y - KingCrabTidalWall.DomeProbeUp);
            float baseY = float.IsNaN(ground) ? NPC.Bottom.Y : ground;
            LaunchGreatWave(seaMost + KingCrabStorm.SeaDirection(NPC.Center.X) * WarTideDistance, landMost, baseY);
            _warTideOut = true;
            _warVerdict = TideUndecided;
            NPC.netUpdate = true;
        }

        // Волны идут от моря к берегу
        private int GreatWaveDir => -KingCrabStorm.SeaDirection(NPC.Center.X);

        // Только сервер: снаряд разойдётся по сети сам. domeX — X купола игрока (PlayerDome), который волна обойдёт
        private void LaunchGreatWave(float startX, float landMost, float baseY, float domeX = KingCrabTidalWall.NoDome)
        {
            startX = MathHelper.Clamp(startX, Main.leftWorld + 800f, Main.rightWorld - 800f);
            float endX = landMost + GreatWaveDir * WarTideOvershoot;
            int travel = (int)(Math.Abs(endX - startX) / KingCrabTidalWall.Speed);

            // Центр снаряда — подножие волны на основании. ai[1] — направление, подъём и размер
            int proj = Projectile.NewProjectile(NPC.GetSource_FromAI(), new Vector2(startX, baseY), Vector2.Zero,
                ModContent.ProjectileType<KingCrabTidalWall>(), ProjDamage(WarTideDamage), 9f, Main.myPlayer,
                domeX, KingCrabTidalWall.Motion(GreatWaveDir, WarTideRise, KingCrabTidalWall.MaxScale), travel);
            _greatWaveProj = proj < Main.maxProjectiles ? proj : -1;
        }

        // Волна, которую вызвал сервер; клиент ищет её сам (FindGreatWave)
        private Projectile CurrentGreatWave()
        {
            Projectile wave = _greatWaveProj >= 0 ? Main.projectile[_greatWaveProj] : null;
            return wave != null && wave.active && wave.type == ModContent.ProjectileType<KingCrabTidalWall>() ? wave : null;
        }

        private static Projectile FindGreatWave()
        {
            int type = ModContent.ProjectileType<KingCrabTidalWall>();
            Projectile found = null;
            foreach (Projectile p in Main.ActiveProjectiles)
                if (p.type == type)
                    found = p;
            return found;
        }

        // Большая волна не ранит, пока не решено, чья она, и если она — игроков
        internal static bool TideSparesPlayers() => FindCrownWar() is { } king && king._warVerdict != TideStrikesPlayers;

        #endregion

        #region Стейты и выбор атаки

        // Созывает море, и молния сбивает с него корону (вид — King_crab.CrownCall.cs)
        private void AICrownCall(Player target)
        {
            ApplyGravity();
            Brake();
            FaceTarget(target);
            if (Timer <= 0f && Main.netMode != NetmodeID.MultiplayerClient)
                BreakWarShield();
        }

        private void AIWarScuttle(Player target)
        {
            bool fetching = _warOwner == CrownLoose;
            Vector2 goal = fetching ? _warPos : target.Center;
            float goalBottom = fetching ? _warPos.Y : target.Bottom.Y;

            if (fetching)
                _vulnerableTimer = Math.Max(_vulnerableTimer, 2); // бежит за короной — спина открыта

            if (_swimming)
            {
                SwimToward(goal, goalBottom);
            }
            else
            {
                TryDropToTarget(goal.X, goalBottom);
                ApplyGravity();
                WarWalk(goal.X);
            }

            int face = Math.Sign(goal.X - NPC.Center.X);
            if (face != 0 && Math.Abs(goal.X - NPC.Center.X) > TurnDeadzone)
                NPC.direction = NPC.spriteDirection = face;

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            if (fetching)
            {
                if (_warVel == Vector2.Zero && !_swimming && Landed()
                    && Math.Abs(_warPos.X - NPC.Center.X) < WarDonReach && Math.Abs(_warPos.Y - NPC.Bottom.Y) < WarDonHeight)
                    EnterState(CrabState.CrownDon, DonReachTicks);
                else if (_warVel == Vector2.Zero)
                    TryPounceForCrown();
                return;
            }
            if (Timer <= 0f)
                ChooseWarAttack(target);
        }

        private void WarWalk(float goalX)
        {
            float dx = goalX - NPC.Center.X;
            float stop = _warOwner >= 0 ? 20f : _warOwner == CrownLoose ? WarDonReach * 0.85f : KeepDistance;
            if (Math.Abs(dx) < stop)
            {
                Brake();
                return;
            }
            float speed = _warOwner >= 0 ? MathHelper.Lerp(WarChaseSpeedMin, WarChaseSpeedMax, WarFrenzy())
                : _warOwner == CrownLoose ? WarFetchSpeed : WarCrownedSpeed;
            if (WarExhausted)
                speed *= WarExhaustedSpeed;
            float want = Math.Sign(dx) * speed;
            NPC.velocity.X += MathHelper.Clamp(want - NPC.velocity.X, -WarAccel, WarAccel);
        }

        private float WarPause() => _warOwner >= 0 ? MathHelper.Lerp(WarPauseCalm, WarPauseFrenzy, WarFrenzy()) : WarPauseCrowned;

        private static readonly CrabState[] WarCrownedAttacks =
        {
            CrabState.TsunamiClap, CrabState.JumpCrush, CrabState.ClawSweep, CrabState.BubbleVolley,
        };

        private void ChooseWarAttack(Player target)
        {
            float dist = NPC.Distance(target.Center);
            if (_swimming)
            {
                StartAttack(AttackReady(CrabState.CrushingGrip, dist) ? CrabState.CrushingGrip : CrabState.BubbleVolley);
                return;
            }

            if (_warOwner >= 0)
            {
                CrabState grab = PickCrownAttack(target);
                if (grab != CrabState.Scuttle)
                    StartAttack(grab);
                return;
            }

            Span<CrabState> ready = stackalloc CrabState[WarCrownedAttacks.Length];
            int count = 0;
            foreach (CrabState attack in WarCrownedAttacks)
                if (attack != _lastAttack && AttackReady(attack, dist))
                    ready[count++] = attack;
            StartAttack(ready[Main.rand.Next(count)]);
        }

        // Волна слушается игрока: крутит короля в трубе и роняет. Дальше — обычная сцена смерти
        private void AICrownTaken()
        {
            NPC.noTileCollide = true;
            int dir = GreatWaveDir;
            float t = MathHelper.Clamp(1f - Timer / WarTakenTicks, 0f, 1f);
            NPC.rotation = dir * MathHelper.TwoPi * 2f * t * t;

            Projectile wave = FindGreatWave();
            Vector2 goal = wave != null ? wave.Center + new Vector2(dir * (KingCrabTidalWall.Speed - WarTakenBehind), -WarTakenHeight)
                : NPC.Center + new Vector2(dir * 6f, 0f);
            NPC.velocity = Vector2.Lerp(NPC.velocity, (goal - NPC.Center) * 0.2f, 0.3f);

            if (Timer > 0f || Main.netMode == NetmodeID.MultiplayerClient)
                return;
            // Внутри скалы не роняем; предохранитель — выше грунта
            for (int i = 0; i < 100 && Collision.SolidCollision(NPC.position, NPC.width, NPC.height); i++)
                NPC.position.Y -= 16f;
            if (wave != null)
                KingCrabTidalWall.SettleNow(wave);
            BeginDying();
        }

        #endregion

        #region Сеть

        private void SendWar(BinaryWriter writer)
        {
            writer.Write(_war);
            if (!_war)
                return;
            writer.Write((short)_warOwner);
            writer.WriteVector2(_warPos);
            writer.WriteVector2(_warVel);
            writer.Write((short)_warLockedPlayer);
            writer.Write((short)_warLockTicks);
            writer.Write(_warHeldTicks);
            writer.Write((short)_warTide);
            writer.Write(_warTideOut);
            writer.Write(_warVerdict);
            writer.Write(_warHomeX);
            writer.Write(_warShieldDamage);
            writer.Write((short)_warShieldDown);
            writer.Write(_warLifeSeen);
            writer.WriteVector2(_warClawFrom);
        }

        private void ReceiveWar(BinaryReader reader)
        {
            _war = reader.ReadBoolean();
            if (!_war)
                return;
            _warOwner = reader.ReadInt16();
            _warPos = reader.ReadVector2();
            _warVel = reader.ReadVector2();
            _warLockedPlayer = reader.ReadInt16();
            _warLockTicks = reader.ReadInt16();
            _warHeldTicks = reader.ReadInt32();
            _warTide = reader.ReadInt16();
            _warTideOut = reader.ReadBoolean();
            _warVerdict = reader.ReadByte();
            _warHomeX = reader.ReadSingle();
            _warShieldDamage = reader.ReadInt32();
            _warShieldDown = reader.ReadInt16();
            _warLifeSeen = reader.ReadInt32();
            _warClawFrom = reader.ReadVector2();
        }

        #endregion

        #region Клиент: вид и звук

        private string CrownWarClip() => State switch
        {
            CrabState.CrownCall => "crown_call",
            CrabState.CrownDon => SubState == DonSubReach ? "crown_reach" : "crown_lift",
            CrabState.CrownSnatch => SubState switch
            {
                SnatchSubWindup => "crown_snatch",
                SnatchSubLunge => "crown_lunge",
                SnatchSubClash => "crown_clash",
                SnatchSubFlung => "crown_flung",
                _ => "grip_recover",
            },
            CrabState.CrownSwipes => "crown_swipes",
            CrabState.CrownPounce => SubState == 0f ? "jump_crouch" : SubState == 1f ? "crown_pounce" : "jump_land",
            _ => "jump_fall",
        };

        // Вместо обычной логики короны (UpdateCrown), пока идёт режим
        private void UpdateWarCrown()
        {
            _warCrownOut = !WarCrownWorn;
            _crownMode = WarCrownWorn ? CrownMode.Seated
                : _warOwner == CrownLoose && _warVel == Vector2.Zero ? CrownMode.Landed : CrownMode.Falling;
            if (_warOwner >= 0)
                _warPos = WarHeadPoint(Main.player[_warOwner]);
            _crownPos = _warPos;
            _crownRot = _warOwner == CrownLoose && _warVel != Vector2.Zero ? _crownRot + _warVel.X * 0.03f : 0f;

            if (_warSeenOwner != _warOwner)
            {
                Vector2 at = WarCrownWorn ? NPC.Top : _warPos;
                SoundEngine.PlaySound(_warOwner is CrownLoose or CrownInClaw ? SoundID.Item35 with { Pitch = -0.2f, Volume = 0.8f }
                    : SoundID.Item29 with { Pitch = WarCrownWorn ? -0.4f : 0.5f, Volume = 0.6f }, at);
                SpawnFlash(at - new Vector2(0f, 16f), 120f, CrownGoldColor, 4);
                if (WarCrownWorn)
                    SoundEngine.PlaySound(CrabSounds.KingRoar with { Volume = 0.7f }, at);
                _warSeenOwner = _warOwner;
            }
            UpdateCrownCall();
            UpdateWarShieldFx();
            if (_warSeenVerdict != _warVerdict)
            {
                if (_warVerdict == TideTakesKing)
                    SpawnFlash(NPC.Center, 600f, CrownGoldColor, 6);
                else if (_warVerdict == TideStrikesPlayers)
                    SoundEngine.PlaySound(CrabSounds.KingRoar with { Pitch = -0.2f }, NPC.Center);
                _warSeenVerdict = _warVerdict;
            }
        }

        private void UpdateWarShieldFx()
        {
            _warShieldAge++;
            if (_warShieldFlash > 0)
                _warShieldFlash--;
            if (WarShieldUp)
                _warShieldBreakHurt = WarShieldCracks;
            _warShieldFlow += WarShieldFlowSpeed * (1f + 1.5f * _warShieldBreakHurt) / 60f;
            float lean = MathHelper.Clamp(NPC.velocity.X * 5f, -WarShieldLeanMax, WarShieldLeanMax);
            _warShieldLeanVel = _warShieldLeanVel * 0.88f + (-lean - _warShieldLean) * 0.035f; // вода догоняет с перехлёстом
            _warShieldLean += _warShieldLeanVel;
            if (_warShieldRippleWait > 0)
                _warShieldRippleWait--;
            for (int i = 0; i < _warShieldHits.Length; i++)
                if (_warShieldHits[i].W >= 0f && (_warShieldHits[i].W += 1f / 60f) > WaterDome.HitSeconds)
                    _warShieldHits[i].W = -1f;
            if (_warShieldSeen == WarShieldUp)
                return;
            _warShieldSeen = WarShieldUp;
            _warShieldAge = 0;
            if (WarShieldUp)
            {
                SoundEngine.PlaySound(CrabSounds.KingSplash with { Pitch = 0.3f, Volume = 0.6f }, NPC.Center);
                return;
            }
            SoundEngine.PlaySound(CrabSounds.ShellCrack, NPC.Center);
            SoundEngine.PlaySound(CrabSounds.KingSplash, NPC.Center);
            SpawnWaterSpray(NPC.Center, 40, 11f, -Vector2.UnitY, 1.6f);
            ScreenPunch(6f, 16, Vector2.UnitY);
        }

        // Удар в щит: вспышка, брызги и голубое число — здоровье он не тронул
        private void WarShieldHitFx(NPC.HitInfo hit)
        {
            _warShieldFlash = WarShieldFlashTicks;
            Vector2 at = NPC.Center - new Vector2(hit.HitDirection * WarShieldSize.X * 0.36f, Main.rand.NextFloat(-20f, 70f));
            SpawnWaterSpray(at, 5, 5f, new Vector2(-hit.HitDirection, -0.6f), 0.8f);
            CombatText.NewText(NPC.Hitbox, FoamRim, hit.Damage, hit.Crit);
            // Рябь расходится по шару от места удара; из последнего места щит и прорвёт
            _warShieldBreak = WaterDome.PointOn((at - AnimatedBodyCenter()) / (WarShieldSize / 2f));
            // Очередь мелких попаданий не плодит колец: не чаще раза в 8 тиков
            if (_warShieldRippleWait > 0)
                return;
            _warShieldRippleWait = 8;
            _warShieldHits[_warShieldHitNext++ % _warShieldHits.Length] = _warShieldBreak;
        }

        // Поверх туши: вода перед королём, а не за ним
        private void DrawWarShield(SpriteBatch sb)
        {
            if (!InCrownWar || BurrowHidden || DrawCallWater(sb))
                return;
            bool popping = !WarShieldUp;
            if (popping && _warShieldAge >= WarShieldPopTicks)
                return;
            Vector2 center = AnimatedBodyCenter();
            SoAVfx.BeginPixelImmediate(sb);
            new WaterDome
            {
                Center = center,
                Axes = WarShieldSize / 2f,
                Quad = WarShieldQuad,
                Ground = FindGroundY(NPC.Center.X, NPC.Center.Y, WarShieldQuad.Y, true),
                Flow = _warShieldFlow,
                Lean = _warShieldLean,
                Hurt = _warShieldBreakHurt,
                Flash = _warShieldFlash / (float)WarShieldFlashTicks,
                Grow = popping ? 1f : Math.Min(1f, _warShieldAge / (float)WarShieldGrowTicks),
                Burst = popping ? (_warShieldAge + 1f) / WarShieldPopTicks : 0f,
                Swell = 1f,
                Light = MathHelper.Clamp(Lighting.Brightness((int)center.X / 16, (int)center.Y / 16) * 1.1f, 0.45f, 1f),
                Break = _warShieldBreak,
                Hits = _warShieldHits,
            }.Draw();
            SoAVfx.EndPixelBatch(sb);
        }

        // Режим кончился сценой смерти: корона падает с того, на ком была, — дальше ведёт обычная логика
        private void ReleaseWarCrown()
        {
            if (!_warCrownOut)
                return;
            _warCrownOut = false;
            _crownMode = CrownMode.Falling;
            _crownVel = new Vector2(0f, -4f);
            _crownRotVel = 0f;
            _crownBounces = 0;
        }

        // Стена на горизонте и есть таймер: встаёт в полный рост к приходу волны
        private void RequestWarStorm()
        {
            float near = _warTideOut ? 1f : 1f - MathHelper.Clamp(_warTide / (float)WarTideFirstTicks, 0f, 1f);
            KingCrabStorm.Request(StormFinale);
            if (RequestCallStorm())
                return;
            KingCrabStorm.RequestSwell(0.1f + 0.9f * near);
            KingCrabStorm.RequestWind(_warTideOut ? WarWindSurge : WarWindInhale * near);
            if (!_warTideOut && _warTide is 600 or 300)
                SoundEngine.PlaySound(CrabSounds.KingWaveRush with { Pitch = -0.3f, Volume = 0.8f }, Main.LocalPlayer.Center);
        }

        // Корона на песке или в полёте; на голове игрока её рисует WornCrownLayer. Видна,
        // даже когда сам король далеко за экраном, и издали отмечена столбом света
        private void DrawWarCrown(SpriteBatch sb, Vector2 screenPos)
        {
            if (!InCrownWar || _warOwner != CrownLoose)
                return;
            EnsureCrownTextures();
            Texture2D tex = _crownTex.Value;
            // Половина мягкого штриха: ярче всего у короны, вверх гаснет, под грунт не заходит
            Texture2D streak = SoAVfx.SoftStreak;
            Rectangle half = new(0, 0, streak.Width / 2, streak.Height);
            Color beam = CrownGoldColor * (0.7f + 0.15f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * 6f));
            beam.A = 0;
            SoAVfx.BeginAdditive(sb);
            sb.Draw(streak, _crownPos - screenPos, half, beam, MathHelper.PiOver2, new Vector2(half.Width, half.Height / 2f),
                new Vector2(WarBeamHeight / half.Width, WarBeamWidth / half.Height), SpriteEffects.None, 0f);
            SoAVfx.EndAdditive(sb);
            // Крутится вокруг середины: вокруг нижнего края перевёрнутая корона уходила в песок
            Vector2 middle = new(tex.Width / 2f, tex.Height / 2f);
            float tilt = Math.Abs(MathF.Sin(_crownRot)) * Math.Max(0f, middle.X - middle.Y); // на боку она выше, чем стоя
            sb.Draw(WornCrownTexture(tex), (_crownPos - new Vector2(0f, middle.Y + tilt) - screenPos).Floor(), null,
                LooseCrownLight(Lighting.GetColor((_crownPos - new Vector2(0f, 16f)).ToTileCoordinates())), _crownRot,
                middle, 1f, SpriteEffects.None, 0f);
        }

        // Корона не на короле в шторм не тонет в темноте: за ней все и бегают
        internal static Color LooseCrownLight(Color light)
            => new Color(Vector3.Max(light.ToVector3(), new Vector3(LooseCrownMinLight))) * (light.A / 255f);

        #endregion
    }
}
