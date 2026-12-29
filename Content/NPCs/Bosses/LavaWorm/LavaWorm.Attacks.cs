using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Content.Projectiles.LavaWorm;

namespace SoADev.Content.NPCs.Bosses
{
    public partial class LavaWorm
    {
        private const int FirstFeelTicks = 150;         // первая засада: успеть заметить усики
        private const int CalmFeelTicks = 72, BareFeelTicks = 50;
        private const int BeforeSpitTicks = 40;
        private const int BoilTicks = 24;               // усики ушли, лава кипит — сейчас вынырнет
        private const int LurkTicks = 55, BareLurkTicks = 30;
        private const int LungeTicks = 12;
        private const int LungeCatchFrom = 7;
        private const int LungeEndTicks = LungeTicks + 3;
        private const int CatchLateTicks = 36;          // столько ещё ждём пакет о захвате от игрока
        private const int StuckTicks = 84, BareStuckTicks = 70;
        private const int BetweenLungesTicks = 10;

        private const float GrabNear = 40f, GrabFar = 330f;   // до игрока от места, где торчит
        private const float GrabUp = 260f;
        private const float SpitFar = 700f;
        private const float SnapToGround = 90f;         // игрок в прыжке — бьёт в землю под ним
        private const float CatchRadius = 24f;

        private const int CatchDamage = 34, DunkDamage = 46, BurnDamage = 9;
        private const float EscapeLifeShare = 0.06f;    // столько здоровья отнять, чтобы выпустил

        private const int GlobDamage = 30, PuddleDamage = 18;
        private const int GlobFlight = 56;
        private static readonly float[] SpitSpread = [0f, -98f, 62f];
        private static readonly float[] DripSpots = [0.36f, 0.5f, 0.66f];   // доли прыжка; между ними можно стоять

        private int FeelTicks => (int)NPC.ai[3];
        private int WindTicks => _bare ? 26 : 34;
        private int StuckFor => Param > 0f ? BetweenLungesTicks : _bare ? BareStuckTicks : StuckTicks;

        // ---------- под лавой ----------

        private void UpdateLurk(Player target)
        {
            if (!Server || Timer < (_bare ? BareLurkTicks : LurkTicks))
                return;
            bool hunts = Alive(target) && Vector2.Distance(target.Center, _base) < LoseRange;
            if (hunts && StartFeel(target, first: false))
            {
                _lost = 0;
                return;
            }
            Timer -= 20f;
            _lost += 20;
            if (_lost <= LoseTicks)
                return;
            Vanish();                       // лавы рядом с игроком нет — ушёл
        }

        // Сервер: где вынырнуть и чем бить
        private bool StartFeel(Player target, bool first)
        {
            bool left = LavaPools.TryFindSpot(target.Center, -1, 9, 20, out Vector2 leftSpot);
            bool right = LavaPools.TryFindSpot(target.Center, 1, 9, 20, out Vector2 rightSpot);
            bool near = left || right;
            if (!near)
            {
                left = LavaPools.TryFindSpot(target.Center, -1, 20, 42, out leftSpot);
                right = LavaPools.TryFindSpot(target.Center, 1, 20, 42, out rightSpot);
                if (!left && !right)
                    return false;
            }

            bool sameLake = left && right && Math.Abs(leftSpot.Y - rightSpot.Y) < 20f;
            float grab = near ? 4f : 0f;
            float spit = first ? 0f : near ? 2.6f : 1f;
            float leap = sameLake && !first && near ? 2.6f : 0f;
            if (_lastAttack == EAttack.Grab) grab *= 0.35f;
            if (_lastAttack == EAttack.Spit) spit *= 0.35f;
            if (_lastAttack == EAttack.Leap) leap *= 0.2f;
            if (grab + spit + leap <= 0f)
                spit = 1f;
            float roll = Main.rand.NextFloat(grab + spit + leap);
            EAttack attack = roll < grab ? EAttack.Grab : roll < grab + spit ? EAttack.Spit : EAttack.Leap;

            bool fromLeft = left && (!right || Main.rand.NextBool());
            _base = fromLeft ? leftSpot : rightSpot;
            _landX = fromLeft ? rightSpot.X : leftSpot.X;
            _side = fromLeft ? -1 : 1;
            _lastAttack = attack;
            NPC.ai[3] = first ? FirstFeelTicks : attack == EAttack.Spit ? BeforeSpitTicks : _bare ? BareFeelTicks : CalmFeelTicks;
            SetState(EState.Feel, (float)attack);
            return true;
        }

        private void UpdateFeel(Player target)
        {
            if (!Server || Timer < FeelTicks)
                return;
            SetState((EAttack)Param == EAttack.Leap ? EState.Leap : EState.Burst, Param);
        }

        private void UpdateBurst(Player target)
        {
            if (TryCrack() || !Server || Timer < (_bare ? 34 : 46))
                return;
            if ((EAttack)Param == EAttack.Grab && InGrabReach(target))
                SetState(EState.Wind);
            else if (InSpitReach(target))
                SetState(EState.Spit);
            else
                SetState(EState.Sink);
        }

        private bool InGrabReach(Player target)
        {
            Vector2 at = ToLocal(target.Center);
            return Alive(target) && at.X is < -GrabNear and > -GrabFar && at.Y is > -GrabUp and < 60f;
        }

        private bool InSpitReach(Player target)
        {
            Vector2 at = ToLocal(target.Center);
            return Alive(target) && at.X is < 0f and > -SpitFar && Math.Abs(at.Y) < 420f;
        }

        // ---------- бросок и захват ----------

        // Param — уже второй бросок подряд
        private void UpdateWind(Player target)
        {
            if (TryCrack() || !Server || Timer < WindTicks)
                return;
            if (!InGrabReach(target))
            {
                SetState(EState.Sink);
                return;
            }
            Vector2 aim = target.Center + target.velocity * 5f;
            if (LavaPools.TryFindGround(aim, SnapToGround, out float ground))
                aim.Y = Math.Max(aim.Y, ground - 22f);
            Vector2 local = ToLocal(aim);
            local.X = MathHelper.Clamp(local.X, -GrabFar, -GrabNear);
            _aim = ToWorld(local);
            SetState(EState.Lunge, Param);
        }

        private void UpdateLunge()
        {
            TryCatch();
            if (!Server || State != EState.Lunge || Timer < LungeEndTicks)
                return;
            Vector2 tips = GripPoint + Facing(_pose.Angle) * new Vector2(_side, 1f) * StuckDeeper;
            if (Collision.SolidCollision(tips - new Vector2(16f), 32, 32, true))
                SetState(EState.Stuck, _bare && Param == 0f ? 1f : 0f);
            else
                SetState(EState.Sink, 1f);
        }

        // Схвачен ли игрок, решает его собственная машина: она одна знает, где он стоит
        private void TryCatch()
        {
            if (Main.netMode == NetmodeID.Server || Timer < LungeCatchFrom)
                return;
            Player me = Main.LocalPlayer;
            var grip = me.GetModPlayer<LavaWormGripPlayer>();
            if (!Alive(me) || me.immune || !grip.CanBeCaught)
                return;
            Rectangle body = me.Hitbox;
            body.Inflate((int)CatchRadius, (int)CatchRadius);
            Pose jaws = LungePose(Timer);
            if (!body.Contains(ToWorld(jaws.Head + Facing(jaws.Angle) * GripReach).ToPoint()))
                return;

            if (me.mount.Active)
                me.mount.Dismount(me);
            me.RemoveAllGrapplingHooks();
            if (Main.netMode == NetmodeID.MultiplayerClient)
                Send(SoAPacketType.LavaWormCatch);
            StartHold(me.whoAmI);
            Claim();
            me.Hurt(PlayerDeathReason.ByNPC(NPC.whoAmI), NPC.GetAttackDamage_ScaledByStrength(CatchDamage), _side * -1,
                cooldownCounter: ImmunityCooldownID.Bosses, dodgeable: false, knockback: 0f);
        }

        private void StartHold(int player)
        {
            SetState(EState.Hold);
            NPC.ai[3] = player;
        }

        private void UpdateHold()
        {
            int held = Held;
            Player player = held >= 0 && held < Main.maxPlayers ? Main.player[held] : null;
            if (player == null || !Alive(player))
            {
                if (Server)
                    SetState(EState.Sink);
                return;
            }
            // Больно — выпускает
            if (Server && Timer < DunkTick && _holdLife - NPC.life > NPC.lifeMax * EscapeLifeShare)
            {
                SetState(EState.Sink, 1f);
                return;
            }
            if (held == Main.myPlayer && Main.netMode != NetmodeID.Server)
            {
                for (int tick = 40; tick < DunkTick - 10; tick += 32)
                    if (Passed(tick))
                        Burn(player, BurnDamage);
                if (Passed(DunkTick))
                {
                    Burn(player, NPC.GetAttackDamage_ScaledByStrength(DunkDamage));
                    player.AddBuff(BuffID.OnFire, 180);
                }
            }
            if (Server && Timer >= HoldTicks)
                SetState(EState.Lurk);
        }

        private void Burn(Player player, float damage)
            => player.Hurt(PlayerDeathReason.ByNPC(NPC.whoAmI), (int)damage, 0,
                cooldownCounter: ImmunityCooldownID.Bosses, dodgeable: false, knockback: 0f);

        // Держит, пока не окунул
        private void CarryHeld()
        {
            int held = Held;
            if (held < 0 || held >= Main.maxPlayers || Timer >= DunkTick || !Alive(Main.player[held]))
                return;
            Player player = Main.player[held];
            player.Center = GripPoint;
            player.velocity = Vector2.Zero;
            player.fallStart = player.fallStart2 = (int)(player.position.Y / 16f);
            player.GetModPlayer<LavaWormGripPlayer>().MarkHeld(_side, _base.Y);
        }

        // Игрок вырвался (его машина)
        internal void BreakFreeLocal()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                Send(SoAPacketType.LavaWormEscape);
            SetState(EState.Sink, 1f);
            Claim();
        }

        internal static LavaWorm HolderOf(int player)
        {
            foreach (NPC npc in Main.ActiveNPCs)
                if (npc.ModNPC is LavaWorm worm && worm.Held == player)
                    return worm;
            return null;
        }

        private void Send(SoAPacketType type)
        {
            ModPacket packet = Mod.GetPacket();
            packet.Write((byte)type);
            packet.Write((byte)NPC.whoAmI);
            packet.Send();
        }

        internal static void ReceivePacket(SoAPacketType type, BinaryReader reader, int whoAmI)
        {
            int index = reader.ReadByte();
            if (Main.netMode != NetmodeID.Server || index >= Main.maxNPCs || Main.npc[index] is not { active: true, ModNPC: LavaWorm worm })
                return;
            if (type == SoAPacketType.LavaWormEscape)
            {
                if (worm.Held == whoAmI)
                    worm.SetState(EState.Sink, 1f);
                return;
            }
            bool striking = worm.State == EState.Lunge
                || worm.State is EState.Stuck or EState.Sink or EState.Wind && worm.Timer < CatchLateTicks;
            if (striking && Alive(Main.player[whoAmI]))
                worm.StartHold(whoAmI);
            else
                worm.NPC.netUpdate = true;      // не вышло: вернуть игроку настоящее состояние
        }

        private void UpdateStuck()
        {
            if (TryCrack() || !Server || Timer < StuckFor)
                return;
            SetState(Param > 0f ? EState.Wind : EState.Sink, 1f);
        }

        // ---------- плевок ----------

        private void UpdateSpit(Player target)
        {
            if (Timer > SpitShots[^1] + 6 && TryCrack())
                return;
            if (!Server)
                return;
            for (int i = 0; i < SpitShots.Length; i++)
                if (Passed(SpitShots[i]))
                    SpitGlob(target, SpitSpread[i]);
            if (Timer >= SpitTicks)
                SetState(EState.Sink);
        }

        private void SpitGlob(Player target, float offset)
        {
            Vector2 from = GripPoint;
            Vector2 to = target.Center + new Vector2(target.velocity.X * 14f + offset * _side, 0f);
            to.Y = LavaPools.TryFindGround(to, 400f, out float ground) ? ground - 8f : target.Bottom.Y;
            Vector2 velocity = (to - from) / GlobFlight;
            velocity.Y -= LavaGlob.Gravity * (GlobFlight + 1) / 2f;
            Projectile.NewProjectile(NPC.GetSource_FromAI(), from, velocity, ModContent.ProjectileType<LavaGlob>(),
                NPC.GetAttackDamage_ForProjectiles(GlobDamage, GlobDamage * 0.8f), 3f, Main.myPlayer,
                NPC.GetAttackDamage_ForProjectiles(PuddleDamage, PuddleDamage * 0.8f));
        }

        // ---------- прыжок ----------

        private void UpdateLeap()
        {
            if (!Server)
                return;
            float before = _pose.Head.X, now = LeapPoint(LeapDistance, out _).X;
            foreach (float share in DripSpots)
            {
                float x = LandAt * share;
                if (before > x && now <= x)
                    Projectile.NewProjectile(NPC.GetSource_FromAI(), ToWorld(new Vector2(x, _pose.Head.Y + 30f)), Vector2.UnitY,
                        ModContent.ProjectileType<LavaDrip>(), NPC.GetAttackDamage_ForProjectiles(PuddleDamage, PuddleDamage * 0.8f), 0f, Main.myPlayer);
            }
            // Последнее кольцо ушло под лаву
            if (now <= LandAt + 6f && _rings > 0 && Timer > 60f && !AnyRingOut())
                SetState(EState.Lurk);
        }

        private bool AnyRingOut()
        {
            for (int i = 0; i < _rings; i++)
                if (Exposed(i))
                    return true;
            return false;
        }

        // ---------- половина здоровья ----------

        // Крючья в земле — самое время: камень с него слетает от ударов
        private bool TryCrack()
        {
            if (!Server || _bare || NPC.life > NPC.lifeMax * RageLife)
                return false;
            SetState(EState.Crack);
            return true;
        }

        private void UpdateCrack()
        {
            if (!Server)
                return;
            for (int i = 0; i < MidFightShards; i++)
                if (Passed(108 + i * 12))
                    DropMidFight();
            if (Timer < CrackTicks)
                return;
            _bare = true;
            SetState(EState.Wind);
        }

        private void UpdateSink()
        {
            if (Server && Timer >= (Param > 0f ? PullOutTicks : 0) + SinkTicks)
                SetState(EState.Lurk);
        }
    }
}
