using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Animation;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // БОРЬБА ЗА КОРОНУ: король отбирает её руками. Раньше он только бежал за носителем и давил тушей.
    //
    //   • ХВАТКА (CrownSnatch) — золотой блик на пинцере, выпад к голове носителя. Достал — СХВАТКА:
    //     клешня вцепилась в корону, игрок держит её и часто жмёт атаку (CrownClashPlayer). Пересилил —
    //     клешню отбрасывает, король открыт и остывает; уступил — корона в клешне, игрок отброшен;
    //   • МАХИ (CrownSwipes) — три удара клешнёй на уровне головы, с шагом вперёд. Сбивают корону;
    //   • ПРЫЖОК С КЛЕШНЁЙ (CrownPounce) — к далёкому или высокому носителю, а ещё за короной на песке:
    //     хватает её на лету;
    //   • подкоп (Burrow) — клешни за короной лезут из песка.
    //
    // Корона в клешне (владелец CrownInClaw) ещё не на короле: её выбивают уроном или забирают касанием.
    // Во всех этих атаках ранит клешня (ClawStrikeHitbox), а не туша; к короне её доводит IK поверх
    // клипа (CrownReach).
    //
    // Сеть — как у захвата (King_crab.Grip.cs): попадание хватки и исход схватки ловит клиент носителя,
    // подтверждает сервер (CrabClashStart / CrabClashEnd). Кого держит — StateData. Опоздал — щит уже лопнул
    // или короля накрыла волна — сервер отказывает, и клиент сразу отпускает (StageSync.Answer).
    public partial class King_crab
    {
        private const int CrownInClaw = -3; // владелец: ещё не надел, несёт в пинцере

        // ---------- ХВАТКА ----------
        private const float SnatchSubWindup = 0f;
        private const float SnatchSubLunge = 1f;
        private const float SnatchSubMiss = 2f;
        private const float SnatchSubClash = 3f;
        private const float SnatchSubFlung = 4f;
        private const int SnatchWindupTicks = 38;
        private const int SnatchCommitTicks = 12;     // за столько до выпада точка выбрана: дальше можно уйти
        private const int SnatchLungeTicks = 20;
        private const float SnatchHitTicks = 9f;      // последние тики выпада пинцер хватает
        private const float SnatchReach = 210f;       // пинцер от центра туши
        private const float SnatchLungeMax = 420f;
        private const float SnatchLead = 25f;         // тиков упреждения: бег по прямой не спасает, смена стороны — да
        private const float SnatchLeadMax = 200f;
        private const float SnatchStalkSpeed = 9.5f;
        private const float SnatchRange = 740f;       // от туши до места, где носитель будет к захлопу
        private const float SnatchForesight = 50f;    // тиков от выбора атаки до захлопа
        private const float SnatchHighest = 170f;     // носитель выше — клешня не достанет
        private const float SnatchNear = -30f;       // хватает и вплотную: под тушей не отсидеться
        private const float SnatchFar = 270f;
        private const float SnatchBackSpeed = 6f;    // от прилипшего к туше пятится, чтобы было куда ударить
        private const int SnatchBoxTop = 230;         // от грунта: клешня идёт за короной и вверх

        // ---------- СХВАТКА ----------
        private const int ClashMaxTicks = 480;        // предохранитель: машина игрока молчит — корона у короля
        private const int ClashCooldownTicks = 420;   // схватка — событие, а не каждый захват
        private const int ClashLateTicks = 36;        // пакет о хвате приходит уже в отход (см. GripCatchLateTicks)
        private const int ClashFlungTicks = 58;
        private const float ClashShieldCrack = 0.3f;  // пересилил — щит трескается на столько
        private const float ClashNear = 172f;         // игрок от центра туши: король почти вырвал
        private const float ClashFar = 256f;          // и почти отпустил
        private const float ClashRecoil = 9f;         // пересилил — короля отбрасывает
        private const int ClashLostDamage = 34;
        private static readonly Vector2 ClashLostKnock = new(8f, -6.5f);

        // ---------- МАХИ ----------
        private const int SwipesTicks = 104;
        private static readonly float[] SwipeTicks = { 28f, 52f, 80f }; // = ключи клипа crown_swipes
        private const float SwipeHitTicks = 5f;
        private const float SwipeAimLock = 9f;        // за столько до маха король уже не доворачивается
        private const float SwipeStep = 7.5f;
        private const float SwipeRange = 330f;
        private const float SwipeNear = -30f;
        private const float SwipeFar = 255f;
        private const int SwipeBoxTop = 200;
        private const int SwipeDamage = 26;

        // ---------- ПРЫЖОК С КЛЕШНЁЙ ----------
        private const float PounceClaw = 180f;        // клешня впереди туши
        private const float PounceSpeedMax = 15f;
        private const float PounceLiftMin = 9.5f;
        private const float PounceLiftMax = 17f;
        private const float PounceClearance = 70f;
        private const int PounceFlightMax = 160;
        private const float PounceNear = 280f;
        private const float PounceFar = 1000f;
        private const float PounceHighest = 340f;
        private const float PounceLead = 0.75f;       // доля полёта, на которую целит вперёд бегущего
        private const int PounceLandTicks = 22;
        private const int PounceDamage = 30;

        // ---------- КОРОНА В КЛЕШНЕ ----------
        private const float DonSubReach = 0f;
        private const float DonSubLift = 1f;
        private const int DonReachTicks = 18;
        private const int DonLiftTicks = 54;          // клип crown_lift
        private const float ClawKnockShare = 0.035f;   // столько здоровья урона выбивает корону из клешни

        private const float DigDistance = 600f;       // подкоп — только за далеко убежавшим
        private const int DigCooldownTicks = 900;     // и редко: под землёй он корону не отбирает
        private const int CrownMissVulnerable = 45;   // промахнулся рукой — короткое окно, без оглушения
        private const int WarChaseStagger = 45;       // и тяжёлый промах в погоне оглушает ненадолго

        private Vector2 _warClawFrom;   // корона в клешне: откуда её понесли, от центра туши (шлётся)
        private int _warClawHurt;       // только сервер
        private int _clashCooldown;     // только сервер
        private int _digCooldown;       // только сервер
        private int _snatchAge = ClashLateTicks; // только сервер
        private float _crownReach;      // клиент: вес IK, 0..1

        internal bool InClash => InCrownWar && !InVictory && State == CrabState.CrownSnatch && SubState == SnatchSubClash;
        internal int ClashHolder => InClash ? (int)StateData : -1;
        internal int ClashSide => NPC.spriteDirection == 0 ? 1 : NPC.spriteDirection;
        internal float ClashFrenzy => WarFrenzy();
        private float SwipesElapsed => SwipesTicks - Timer;
        private bool PounceAirborne => State == CrabState.CrownPounce && SubState == 1f;

        private static readonly CrabState[] CrownHandAttacks = { CrabState.CrownSnatch, CrabState.CrownSwipes, CrabState.CrownPounce };

        #region Выбор

        // Корона на игроке. Только сервер. Scuttle — подходящего нет, бежит дальше
        private CrabState PickCrownAttack(Player target)
        {
            float dx = Math.Abs(target.Center.X - NPC.Center.X);
            float rise = NPC.Bottom.Y - target.Bottom.Y;
            float ahead = Math.Abs(target.Center.X + target.velocity.X * SnatchForesight - NPC.Center.X);
            CrabState pick = CrabState.Scuttle;
            int total = 0;

            void Offer(CrabState attack, int weight, bool fits)
            {
                if (!fits || attack == _lastAttack)
                    return;
                total += weight;
                if (Main.rand.Next(total) < weight)
                    pick = attack;
            }

            bool level = Math.Abs(rise) < SnatchHighest;
            Offer(CrabState.CrownSnatch, 10, level && Math.Max(dx, ahead) < SnatchRange && _clashCooldown <= 0);
            Offer(CrabState.CrownSwipes, 3, level && dx < SwipeRange);
            Offer(CrabState.CrownPounce, 3, dx > PounceNear && dx < PounceFar && rise < PounceHighest);
            Offer(CrabState.Burrow, 1, dx > DigDistance && _digCooldown <= 0);
            Offer(CrabState.ClawSweep, 1, level && dx < SweepRange);
            Offer(CrabState.JumpCrush, 1, true);
            if (pick == CrabState.Burrow)
                _digCooldown = DigCooldownTicks;
            return pick;
        }

        // Корона на песке далеко — прыжок за ней. Только сервер
        private bool TryPounceForCrown()
        {
            float dx = Math.Abs(_warPos.X - NPC.Center.X);
            if (_swimming || !Landed() || Timer > 0f || _lastAttack == CrabState.CrownPounce && _warLooseTicks < 60
                || dx < PounceNear + 60f || dx > PounceFar || NPC.Bottom.Y - _warPos.Y > PounceHighest)
                return false;
            StartAttack(CrabState.CrownPounce);
            return true;
        }

        // Атака рукой кончилась. Куда дальше, решает сервер
        private void EndCrownAttack()
        {
            if (Sync.AwaitServer())
                return;
            if (!_attackConnected)
                _vulnerableTimer = Math.Max(_vulnerableTimer, CrownMissVulnerable);
            EnterState(CrabState.Scuttle, _warOwner == CrownLoose ? 0f : PauseBetweenAttacks());
        }

        #endregion

        #region Хватка и схватка

        private void AICrownSnatch(Player target)
        {
            ApplyGravity();
            switch (SubState)
            {
                case SnatchSubWindup:
                    SnatchWindup(target);
                    break;

                case SnatchSubLunge:
                    if (NPC.collideX)
                        NPC.velocity.X = 0f;
                    if (Timer <= 0f)
                        EnterSubState(SnatchSubMiss, RecoverTicks);
                    break;

                case SnatchSubClash:
                    ClashTick();
                    break;

                default:
                    Brake();
                    if (Timer <= 0f)
                        EndCrownAttack();
                    break;
            }
        }

        private void SnatchWindup(Player target)
        {
            // С занесённой клешнёй идёт следом: от стоячего замаха носитель просто уходил
            float gap = Math.Abs(target.Center.X - NPC.Center.X);
            if (Timer > SnatchCommitTicks && gap > SnatchReach + 60f && !NPC.collideX)
                NPC.velocity.X = MathHelper.Lerp(NPC.velocity.X, NPC.spriteDirection * SnatchStalkSpeed, 0.12f);
            else if (Timer > SnatchCommitTicks && gap < SnatchReach - 60f && !NPC.collideX)
                NPC.velocity.X = MathHelper.Lerp(NPC.velocity.X, -NPC.spriteDirection * SnatchBackSpeed, 0.12f);
            else
                Brake();
            if (Timer > SnatchCommitTicks)
                FaceTarget(target);
            else if (TimerPassed(SnatchCommitTicks))
            {
                float lead = MathHelper.Clamp(target.velocity.X * SnatchLead, -SnatchLeadMax, SnatchLeadMax);
                StateData = target.Center.X + lead;
                NPC.netUpdate = true;
                SnatchSignalFx();
            }
            if (Timer > 0f)
                return;

            float goal = StateData != 0f ? StateData : target.Center.X;
            float dist = MathHelper.Clamp(Math.Abs(goal - NPC.Center.X) - SnatchReach, 0f, SnatchLungeMax);
            NPC.velocity.X = NPC.spriteDirection * dist / SnatchLungeTicks;
            SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = 0.1f }, NPC.Center);
            EnterSubState(SnatchSubLunge, SnatchLungeTicks);
        }

        // Держатся за корону оба. Исход пришлёт машина игрока; здесь — только всё, что её обрывает
        private void ClashTick()
        {
            NPC.velocity.X = 0f;
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            int player = (int)StateData;
            if (_warOwner != player)
                EndCrownAttack(); // умер, вышел, унесло с арены
            else if (Timer <= 0f)
                LoseClash(player);
        }

        // Пинцер достал носителя на его машине
        private void TryBeginClash(Player me)
        {
            if (me.immune || !me.GetModPlayer<CrownClashPlayer>().CanClash)
                return;
            if (me.mount.Active)
                me.mount.Dismount(me);
            me.RemoveAllGrapplingHooks();

            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
                packet.Write((byte)SoAPacketType.CrabClashStart);
                packet.Write(Sync.NextClaim());
                packet.Send();
            }
            BeginClash(me.whoAmI);
        }

        internal static void ReceiveClashStart(BinaryReader reader, int player)
        {
            byte claim = reader.ReadByte();
            if (Main.netMode != NetmodeID.Server || FindCrownWar() is not { } king)
                return;
            king.Sync.Answer(player, claim);
            if (!king.InCrownWar || king._warOwner != player || king._swimming)
                return;
            bool snatching = king.State == CrabState.CrownSnatch && king.SubState is SnatchSubLunge or SnatchSubMiss;
            if (king.State == CrabState.Scuttle && king._snatchAge < ClashLateTicks)
                king.State = CrabState.CrownSnatch; // уже решил, что промахнулся
            else if (!snatching)
                return;
            king.BeginClash(player);
        }

        private void BeginClash(int player)
        {
            _attackConnected = true;
            _vulnerableTimer = 0;
            NPC.velocity.X = 0f;
            StateData = player;
            Sync.Claim(GripClaimTicks);
            EnterSubState(SnatchSubClash, ClashMaxTicks);
        }

        // Из CrownClashPlayer, на машине носителя
        internal void FinishClashLocal(Player me, bool won)
        {
            if (ClashHolder != me.whoAmI)
                return;
            int away = ClashSide;
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                // Раньше пакета об уроне: иначе сервер счёл бы его ударом, выбившим корону на песок
                ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
                packet.Write((byte)SoAPacketType.CrabClashEnd);
                packet.Write(Sync.NextClaim());
                packet.Write(won);
                packet.Send();
                if (won)
                {
                    Sync.Claim(GripClaimTicks);
                    NPC.velocity.X = -away * ClashRecoil;
                    EnterSubState(SnatchSubFlung, ClashFlungTicks);
                }
            }
            else if (won)
                WinClash();
            else
                LoseClash(me.whoAmI);

            if (won)
            {
                me.velocity = new Vector2(away * 3.5f, -3f);
                return;
            }
            me.hurtCooldowns[ImmunityCooldownID.Bosses] = 0;
            me.Hurt(PlayerDeathReason.ByNPC(NPC.whoAmI), NPC.GetAttackDamage_ScaledByStrength(ClashLostDamage), away,
                cooldownCounter: ImmunityCooldownID.Bosses, dodgeable: false, knockback: 0f);
            me.velocity = new Vector2(away * ClashLostKnock.X, ClashLostKnock.Y);
            me.SetImmuneTimeForAllTypes(Math.Max(me.immuneTime, 40));
        }

        internal static void ReceiveClashEnd(BinaryReader reader, int player)
        {
            byte claim = reader.ReadByte();
            bool won = reader.ReadBoolean();
            if (Main.netMode != NetmodeID.Server || FindCrownWar() is not { } king)
                return;
            king.Sync.Answer(player, claim);
            if (king.ClashHolder != player)
                return;
            if (won)
                king.WinClash();
            else
                king.LoseClash(player);
        }

        // Дальше — только сервер
        private void WinClash()
        {
            _clashCooldown = ClashCooldownTicks;
            _warHeldTicks = 0; // и король начинает разгоняться заново
            if (WarShieldUp)
                _warShieldDamage += (int)(NPC.lifeMax * WarShieldShare * ClashShieldCrack);
            _vulnerableTimer = Math.Max(_vulnerableTimer, ClashFlungTicks + 20);
            NPC.velocity.X = -ClashSide * ClashRecoil;
            EnterSubState(SnatchSubFlung, ClashFlungTicks);
        }

        private void LoseClash(int player)
        {
            _clashCooldown = ClashCooldownTicks;
            TakeCrownInClaw();
            _warLockedPlayer = player;
            _warLockTicks = WarHurtLockTicks;
            EnterState(CrabState.CrownDon, DonLiftTicks, DonSubLift);
        }

        #endregion

        #region Махи

        private void AICrownSwipes(Player target)
        {
            ApplyGravity();
            float elapsed = SwipesElapsed;
            bool striking = false;
            foreach (float at in SwipeTicks)
            {
                if (elapsed < at - SwipeAimLock || elapsed > at + SwipeHitTicks)
                    continue;
                striking = true;
                if (TimerPassed(SwipesTicks - at + 4f))
                    SwipeFx();
            }

            if (striking && !NPC.collideX)
                NPC.velocity.X = MathHelper.Lerp(NPC.velocity.X, NPC.spriteDirection * SwipeStep, 0.4f);
            else
                Brake();
            if (!striking && elapsed < SwipeTicks[^1])
                FaceTarget(target);

            // Сбил — остальные махи ни к чему: за короной
            bool knocked = Main.netMode != NetmodeID.MultiplayerClient && _warOwner < 0 && !striking && elapsed > SwipeTicks[0];
            if (Timer <= 0f || knocked)
                EndCrownAttack();
        }

        private bool SwipeHitting()
        {
            float elapsed = SwipesElapsed;
            foreach (float at in SwipeTicks)
                if (elapsed >= at - 1f && elapsed <= at + SwipeHitTicks)
                    return true;
            return false;
        }

        #endregion

        #region Прыжок с клешнёй

        private void AICrownPounce(Player target)
        {
            bool forCrown = _warOwner == CrownLoose;
            float goalX = forCrown ? _warPos.X : target.Center.X;
            ApplyGravity();

            if (SubState == 0f)
            {
                Brake();
                FaceX(goalX);
                if (Timer > 0f)
                    return;
                float goalBottom = forCrown ? _warPos.Y : target.Bottom.Y;
                float rise = Math.Max(0f, NPC.Bottom.Y - goalBottom);
                float lift = MathHelper.Clamp((float)Math.Sqrt(2f * Gravity * (rise + PounceClearance)), PounceLiftMin, PounceLiftMax);
                float air = TicksToLand(-lift, goalBottom - NPC.Bottom.Y);
                if (!forCrown)
                    goalX += target.velocity.X * air * PounceLead;
                float dx = goalX - NPC.spriteDirection * PounceClaw - NPC.Center.X;
                NPC.velocity = new Vector2(MathHelper.Clamp(dx / air, -PounceSpeedMax, PounceSpeedMax), -lift);
                StateData = NPC.Center.X + NPC.velocity.X * air;
                SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = -0.1f }, NPC.Center);
                if (!Main.dedServ)
                    SandImpact(NPC.Bottom, Tier.Medium, NPC.velocity.X * -0.1f, hot: false);
                EnterSubState(1f, PounceFlightMax);
                return;
            }

            if (SubState == 1f)
            {
                if (!Landed() && Timer > 0f)
                    return;
                NPC.velocity.X *= 0.3f;
                SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = 0.1f, Volume = 0.8f }, NPC.Center);
                EnterSubState(2f, PounceLandTicks);
                return;
            }

            Brake();
            // Поймал на лету — встал на лапы и надевает
            if (_warOwner == CrownInClaw && Timer <= PounceLandTicks - 8f && Main.netMode != NetmodeID.MultiplayerClient)
                EnterState(CrabState.CrownDon, DonLiftTicks, DonSubLift);
            else if (Timer <= 0f)
                EndCrownAttack();
        }

        private Rectangle PounceBox()
            => new((int)(NPC.Center.X + NPC.spriteDirection * PounceClaw) - 65, (int)NPC.Center.Y - 75, 130, 170);

        // Куда придёт клешня: прыжок размечаем зоной, как и остальные прыжки
        private void DrawPounceZone(SpriteBatch sb)
        {
            if (!PounceAirborne || _warOwner < 0)
                return;
            float x = StateData + NPC.spriteDirection * PounceClaw;
            float ground = FindGroundY(x, NPC.Bottom.Y - 40f, 1200f, true);
            if (float.IsNaN(ground))
                return;
            float near = 1f - MathHelper.Clamp((StateData - NPC.Center.X) * NPC.spriteDirection / 500f, 0f, 1f);
            SoAVfx.DrawDangerZone(sb, new Vector2(x, ground), new Vector2(150f, 90f), 0.2f + 0.8f * near);
        }

        #endregion

        #region Корона в клешне

        // Хитбокс клешни в атаках за корону; зовётся из ClawStrikeHitbox
        private bool CrownHandHitbox(out Rectangle box)
        {
            box = default;
            int dir = NPC.spriteDirection;
            switch (State)
            {
                case CrabState.CrownSnatch when SubState == SnatchSubLunge && Timer <= SnatchHitTicks:
                    box = ClawBox(dir, SnatchNear, SnatchFar, SnatchBoxTop, 10);
                    return true;
                case CrabState.CrownSwipes when SwipeHitting():
                    box = ClawBox(dir, SwipeNear, SwipeFar, SwipeBoxTop, 16);
                    return true;
                case CrabState.CrownPounce when SubState == 1f && NPC.velocity.Y > -5f:
                    box = PounceBox();
                    return true;
                default:
                    return false;
            }
        }

        // near и far — от центра туши в сторону взгляда, top и gap — от грунта
        private Rectangle ClawBox(int dir, float near, float far, int top, int gap)
        {
            float a = NPC.Center.X + dir * near, b = NPC.Center.X + dir * far;
            return new Rectangle((int)Math.Min(a, b), (int)NPC.Bottom.Y - top, (int)Math.Abs(b - a), top - gap);
        }

        // Только сервер
        private void TakeCrownInClaw()
        {
            Vector2 at = _warPos;
            GiveCrown(CrownInClaw);
            _warPos = at;
            _warClawFrom = at - NPC.Center;
            _warClawHurt = 0;
        }

        // Одинаково на всех машинах: по тому же Timer. С песка или с головы игрока — дугой над собой и на темя
        private void CarryCrown()
        {
            int dir = NPC.spriteDirection;
            if (State != CrabState.CrownDon)
            {
                _warClawFrom = Vector2.Lerp(_warClawFrom, new Vector2(dir * (PounceClaw + 10f), -20f), 0.2f);
                _warPos = NPC.Center + _warClawFrom;
                return;
            }
            float t = MathHelper.Clamp(1f - Timer / DonLiftTicks, 0f, 1f);
            Vector2 top = new(dir * 120f, -215f);
            Vector2 seat = new(dir * CrownOffsetX, CrownOffsetY - BodyLift);
            Vector2 offset = t < 0.45f ? Vector2.Lerp(_warClawFrom, top, SmoothStep(t / 0.45f))
                : t < 0.62f ? top
                : Vector2.Lerp(top, seat, SmoothStep((t - 0.62f) / 0.38f));
            _warPos = NPC.Center + offset;
        }

        // Сервер. true — корона уже не в клешне
        private bool ClawLostCrown()
        {
            bool carrying = State is CrabState.CrownDon or CrabState.CrownPounce;
            if (carrying && _warClawHurt < NPC.lifeMax * ClawKnockShare)
                return false;
            int toPlayer = Math.Sign(Main.player[NPC.target].Center.X - NPC.Center.X);
            LoosenCrown(_warPos, new Vector2((toPlayer == 0 ? NPC.spriteDirection : toPlayer) * 5f, -7f), _warLockedPlayer, _warLockTicks);
            if (State == CrabState.CrownDon)
                EnterState(CrabState.Stagger, WarSnatchStaggerTicks);
            return true;
        }

        // Надевает корону: берёт с песка клешнёй и несёт на голову
        private void AICrownDon()
        {
            ApplyGravity();
            Brake();
            _vulnerableTimer = Math.Max(_vulnerableTimer, 2);
            if (SubState == DonSubReach)
                FaceX(_warPos.X);
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            bool still = SubState == DonSubLift ? _warOwner == CrownInClaw
                : _warOwner == CrownLoose && Math.Abs(_warPos.X - NPC.Center.X) < WarDonReach * 1.3f;
            if (!still) // отлетела — снова за ней
            {
                EnterState(CrabState.Scuttle, 0f);
                return;
            }
            if (Timer > 0f)
                return;
            if (SubState == DonSubReach)
            {
                TakeCrownInClaw();
                EnterSubState(DonSubLift, DonLiftTicks);
                return;
            }
            GiveCrown(CrownOnKing);
            EnterState(CrabState.Scuttle, WarPauseCrowned);
        }

        #endregion

        #region Клешня тянется к короне (клиент)

        private float CrownReachWanted()
        {
            if (!InCrownWar || InVictory)
                return 0f;
            switch (State)
            {
                case CrabState.CrownSnatch:
                    return SubState == SnatchSubClash ? 1f
                        : SubState == SnatchSubLunge ? SmoothStep((SnatchLungeTicks - Timer) / 10f)
                        : SubState == SnatchSubMiss ? 1f - SmoothStep((RecoverTicks - Timer) / 8f)
                        : 0f;
                case CrabState.CrownSwipes:
                    float best = 0f;
                    foreach (float at in SwipeTicks)
                    {
                        float off = SwipesElapsed - at;
                        best = Math.Max(best, off < 0f ? 1f + off / 6f : 1f - off / 7f);
                    }
                    return 0.75f * SmoothStep(best);
                case CrabState.CrownPounce:
                    return _warOwner == CrownInClaw ? 1f
                        : SubState == 1f ? 0.85f * SmoothStep((PounceFlightMax - Timer) / 16f) : 0f;
                case CrabState.CrownDon:
                    return SubState == DonSubReach ? SmoothStep((DonReachTicks - Timer) / (DonReachTicks - 3f))
                        : SmoothStep(Timer / 6f); // положил на темя — рука возвращается сама
                default:
                    return 0f;
            }
        }

        private Vector2 CrownReach(Vector2 wrist, LayerPose pose)
        {
            _crownReach = MathHelper.Lerp(_crownReach, CrownReachWanted(), 0.6f);
            if (_crownReach < 0.01f)
                return wrist;
            Vector2 goal = WristFor(_warPos - new Vector2(0f, _warOwner >= 0 ? 6f : 14f), pose);
            goal = Vector2.Clamp(goal, new Vector2(State == CrabState.CrownDon ? -30f : 40f, -190f), new Vector2(230f, 80f)); // дальше рука рвётся
            return Vector2.Lerp(wrist, goal, _crownReach);
        }

        // Корона в пинцере — из DrawClaw, между когтем и основанием, как жемчужина
        private void DrawCrownInClaw(SpriteBatch spriteBatch, int idx, Vector2 screenPos, Color drawColor)
        {
            if (idx != 0 || !InCrownWar || _warOwner != CrownInClaw)
                return;
            EnsureCrownTextures();
            Texture2D tex = _crownTex.Value;
            float tilt = NPC.spriteDirection * 0.18f * (float)Math.Sin(Main.GameUpdateCount * 0.35f);
            spriteBatch.Draw(WornCrownTexture(tex), _clawGripWorld[0] - screenPos, null, LooseCrownLight(drawColor), tilt,
                tex.Size() / 2f, NPC.scale, NPC.spriteDirection > 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
        }

        #endregion

        #region Эффекты

        // Золото, а не перламутр захвата: сейчас потянется за короной
        private void SnatchSignalFx()
        {
            if (Main.dedServ)
                return;
            Vector2 at = _clawFrame[0].Tip;
            SoAParticles.SpawnGlint(at, new Color(255, 225, 150), 260f, 16);
            SoAImpactFx.Shock(at, 210f, RoyalCore, RoyalRim, 14, reverse: true);
            SoAParticles.AddLight(at, RoyalLightColor, 1.6f, 16);
            HitStop(2);
            SoundEngine.PlaySound(CrabSounds.GripSignal with { Pitch = 0.15f }, at);
            SoundEngine.PlaySound(CrabSounds.GripSignalBody, at);
        }

        private void SwipeFx()
        {
            if (Main.dedServ)
                return;
            Vector2 forward = new(NPC.spriteDirection, 0f);
            SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = 0.05f + 0.1f * Main.rand.NextFloat() }, NPC.Center);
            ScreenPunch(2.5f, 8, forward);
            ScheduleFx(4, () =>
            {
                SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Volume = 0.6f }, _clawFrame[0].Tip);
                SoAParticles.SpawnGlint(_clawFrame[0].Tip, new Color(255, 235, 200), 90f, 8);
            });
        }

        // Из OnStageEntered: одинаково на всех машинах
        private void CrownHandEntered()
        {
            if (State == CrabState.CrownSnatch && SubState == SnatchSubClash)
                ScheduleFx(2, ClashStartFx); // риг ещё не дотянулся
            else if (State == CrabState.CrownSnatch && SubState == SnatchSubFlung)
                ClashWonFx();
            else if (State == CrabState.CrownDon && SubState == DonSubLift)
                CrownTakenFx();
            else if (State == CrabState.CrownPounce && SubState == 2f)
            {
                Feel(Tier.Medium, Vector2.UnitY);
                SandImpact(NPC.Bottom, Tier.Medium, hot: false);
                SoundEngine.PlaySound(CrabSounds.KingClawSnap, _clawFrame[0].Tip);
            }
        }

        private Vector2 CrownGripPoint() => _clawGripWorld[0];

        private void ClashStartFx()
        {
            Vector2 at = CrownGripPoint();
            Feel(Tier.Medium, new Vector2(NPC.spriteDirection, 0f));
            HitStop(7);
            RoyalBurst(at, 12, 5f);
            ChitinImpact(at, Tier.Medium);
            ShockBody(new Vector2(NPC.spriteDirection * 4f, 1f), 1.4f);
            SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Pitch = -0.3f, Volume = 1f }, at);
            SoundEngine.PlaySound(SoundID.Item35 with { Pitch = -0.1f }, at);
        }

        private void ClashWonFx()
        {
            Vector2 at = CrownGripPoint();
            Vector2 back = new(-NPC.spriteDirection, -0.4f);
            Feel(Tier.Heavy, back);
            HitStop(8);
            RoyalBurst(at, 22, 8f);
            ChitinImpact(at, Tier.Heavy);
            SpawnFlash(at, 300f, CrownGoldColor, 4);
            ShockBody(new Vector2(-NPC.spriteDirection * 10f, -1f), 2.2f);
            SoundEngine.PlaySound(CrabSounds.GripEscape, at);
            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = 0.4f, Volume = 0.8f }, at);
            ScheduleFx(8, () => SoundEngine.PlaySound(CrabSounds.KingBark with { Pitch = 0.3f }, NPC.Center));
        }

        private void CrownTakenFx()
        {
            Vector2 at = CrownGripPoint();
            HitStop(4);
            RoyalBurst(at, 8, 4f);
            ScreenPunch(3f, 10, -Vector2.UnitY);
            SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Pitch = -0.15f }, at);
            ScheduleFx(18, () => SoundEngine.PlaySound(CrabSounds.KingBark with { Pitch = -0.2f, Volume = 0.8f }, NPC.Center));
        }

        // Из TickRig: пока тянут, искры, скрип хитина и песок из-под лап
        private void UpdateClashFx()
        {
            if (!InClash || Main.dedServ)
                return;
            Vector2 at = CrownGripPoint();
            _clawShake = Math.Max(_clawShake, 3);
            ScreenRumble(1.2f);
            if (EveryTicks(4))
                SoAParticles.SpawnEmber(at + Main.rand.NextVector2Circular(14f, 10f), Main.rand.NextVector2Unit() * Main.rand.NextFloat(1.5f, 4f),
                    CrownGoldColor, Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(16, 30));
            if (EveryTicks(7) && _legs != null)
            {
                Vector2 foot = _legs[Main.rand.Next(_legs.Length)].Foot;
                SoAParticles.SpawnGrain(foot - new Vector2(0f, 2f), new Vector2(NPC.spriteDirection * Main.rand.NextFloat(1f, 3.5f), -Main.rand.NextFloat(0.5f, 2.5f)),
                    DustTone(foot), Main.rand.Next(16, 28));
            }
            if (EveryTicks(22))
                SoundEngine.PlaySound(SoundID.Item50 with { Pitch = -0.7f, Volume = 0.45f }, at);
        }

        // Нажатие игрока: видно, что каждое двигает клешню
        internal void ClashPressFx(float tug)
        {
            Vector2 at = CrownGripPoint();
            ShockBody(new Vector2(NPC.spriteDirection * 1.4f, 0f), 0.4f);
            SoAParticles.SpawnStreak(at, new Vector2(ClashSide * Main.rand.NextFloat(2f, 5f), Main.rand.NextFloat(-3f, 1f)),
                RoyalCore, 2f, gravity: 0.1f, life: 12, lengthPerSpeed: 2.4f);
            SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Pitch = -0.2f + 0.8f * tug, Volume = 0.35f, MaxInstances = 4 }, at);
        }

        // Из UpdateDirection
        private void DirectClash()
        {
            if (ClashHolder != Main.myPlayer)
                return;
            CameraFocusFx.Frame(Vector2.Lerp(NPC.Center, Main.LocalPlayer.Center, 0.6f), 0.5f);
            CameraFocusFx.HoldZoom(1.08f);
        }

        internal Vector2 ClashStand(float tug) => new(NPC.Center.X + ClashSide * MathHelper.Lerp(ClashNear, ClashFar, tug), NPC.Bottom.Y);

        #endregion
    }
}
