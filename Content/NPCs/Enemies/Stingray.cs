using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Utils;
using SoADev.Content.Biomes;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Accessories;
using SoADev.Content.Items.Materials.MonsterDrops;
using SoADev.Content.Projectiles;

namespace SoADev.Content.NPCs.Enemies
{
    // Скат верхних вод Ничьего берега. Скользит мимо игрока с одной стороны на другую, тягу даёт взмах крыльев.
    // Между проходами заносит хвост над головой, и на крыльях загораются глазки. Дальше одно из двух:
    //   • издали — разряд из жала (StingrayBolt): летит по прямой, скат отлетает от отдачи;
    //   • вблизи — выпад жалом вперёд через голову: бьёт сильнее тела и травит.
    // После атаки выдохся: глазки гаснут, защиты нет.
    // Раскадровка замаха — Stingray.Clips.cs, отрисовка и эффекты — Stingray.Fx.cs
    internal partial class Stingray : ModNPC, IStunReactive, IDrawsOwnBody
    {
        private enum RayState
        {
            Glide,
            ShotWindup,
            StingWindup,
            Sting,
            Recover
        }

        // Скорости — как в NPC.velocity: в воде игра двигает мобов вдвое медленнее
        private const float GlideSpeed = 9f;
        private const float GlideSteer = 0.05f;
        private const float ArriveDistance = 120f;
        private const float FlapSpeed = 0.085f;        // кадров за тик, плюс доля от скорости
        private const float FlapPerSpeed = 0.012f;
        private const float PassDistance = 270f;
        private const float PassHeight = -60f;
        private const float StingApproach = 110f;
        private const float CrossHeight = 125f;
        private const float MaxPitch = 0.5f;
        private const float MaxAimPitch = 0.75f;
        private const int BlockedTicksToTurn = 40;

        private const float SightRange = 520f;
        private const float StingRange = 165f;
        private const int FirstCooldown = 60;
        private const int CooldownMin = 100;
        private const int CooldownMax = 160;
        private const int StingPatience = 200;         // не подобрался за столько — стреляет

        private const int AimLockTicks = 8;
        private const float ShotSpeed = 10.5f;
        private const float ShotLeadTicks = 14f;
        private const float ShotRecoil = 9f;
        private const float DrawBack = 0.08f;          // пока хвост натянут, скат чуть сдаёт назад
        private const int ShotDamage = 20;
        private const int ShotRecoverTicks = 40;

        private const int StingHitTicks = 16;
        private const float LungeSpeed = 30f;
        private const float LungeDrag = 0.91f;
        private const int StingBoxSize = 34;
        private const float StingDamageScale = 1.35f;
        private const int StingRecoverTicks = 50;
        private const int PoisonTicks = 300;

        private const float SpawnChanceInTideWater = 0.2f;
        private const int StingareeDropChance = 20;

        // NPC.ai синхронизирует ваниль
        private RayState State
        {
            get => (RayState)NPC.ai[0];
            set => NPC.ai[0] = (float)value;
        }

        private ref float Timer => ref NPC.ai[1];

        // Знак — с какой стороны от игрока держится; 2 по модулю — следующим будет удар жалом, 1 — выстрел
        private ref float Plan => ref NPC.ai[2];
        private ref float Cooldown => ref NPC.ai[3];

        private int Side => Plan < 0f ? -1 : 1;
        private bool WantsSting => Math.Abs(Plan) > 1.5f;

        private float _swimPhase;
        private int _blockedTicks;
        private Vector2 _aim;

        private bool TailRaised => State is RayState.ShotWindup or RayState.StingWindup;
        private int WindupTicks => State == RayState.StingWindup ? StingWindupTicks : ShotWindupTicks;
        private int Elapsed => (State == RayState.Sting ? StingTicks : WindupTicks) - (int)Timer;
        private bool StingOut => State == RayState.Sting && Elapsed < StingHitTicks;

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
            NPCID.Sets.TrailCacheLength[Type] = 6;
            NPCID.Sets.TrailingMode[Type] = 3;
            NPCID.Sets.SpecificDebuffImmunity[Type][BuffID.Electrified] = true;
            NPCID.Sets.SpecificDebuffImmunity[Type][BuffID.Poisoned] = true;

            NPCID.Sets.NPCBestiaryDrawModifiers icon = new() { Velocity = 1f, Scale = 0.6f, PortraitScale = 0.9f };
            NPCID.Sets.NPCBestiaryDrawOffset.Add(Type, icon);
        }

        public override void SetDefaults()
        {
            NPC.width = 46;
            NPC.height = 30;
            NPC.damage = 22;
            NPC.defense = 8;
            NPC.lifeMax = 150;
            NPC.HitSound = SoundID.NPCHit1;
            NPC.DeathSound = SoundID.NPCDeath1;
            NPC.value = 130f;
            NPC.knockBackResist = 0.5f;
            NPC.aiStyle = -1;
            NPC.noGravity = true;

            SpawnModBiomes = [ModContent.GetInstance<NobodysShoreBiome>().Type];
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Ocean,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.Stingray.Bestiary")
            ]);
        }

        public override float SpawnChance(NPCSpawnInfo spawnInfo)
            => spawnInfo.Player.InModBiome<NobodysShoreBiome>() && spawnInfo.Water ? SpawnChanceInTideWater : 0f;

        public override void ModifyNPCLoot(NPCLoot npcLoot)
        {
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<Ichthyofang>(), 2, 1, 3));
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<Stingaree>(), StingareeDropChance));
        }

        // --- Поведение ---

        public override void AI()
        {
            NPC.defense = State == RayState.Recover ? 0 : NPC.defDefense;
            if (Cooldown > 0f)
                Cooldown--;

            // Первый план выбирает сервер, иначе у каждого клиента скат плыл бы в свою сторону
            if (Plan == 0f && Main.netMode != NetmodeID.MultiplayerClient)
            {
                Cooldown = FirstCooldown;
                NewPlan(Main.rand.NextBool() ? 1 : -1);
            }

            if (!NPC.wet)
            {
                UpdateOutOfWater();
                return;
            }

            // Начатую атаку доводит до того, на кого замахнулся
            if (State == RayState.Glide)
                NPC.TargetClosest(faceTarget: false);
            Player target = Main.player[NPC.target];
            bool lost = !target.active || target.dead;
            if (lost && TailRaised)
                Enter(RayState.Glide, 0);

            switch (State)
            {
                case RayState.Glide when lost:
                    NPC.EncourageDespawn(120);
                    Swim(NPC.Center + new Vector2(NPC.direction * PassDistance, 0f), NPC.Center);
                    break;
                case RayState.Glide:
                    UpdateGlide(target);
                    break;
                case RayState.ShotWindup:
                case RayState.StingWindup:
                    UpdateWindup(target);
                    break;
                case RayState.Sting:
                    UpdateSting();
                    break;
                case RayState.Recover:
                    UpdateRecover();
                    break;
            }
        }

        private void UpdateGlide(Player target)
        {
            Timer++;
            float height = PassHeight + 45f * MathF.Sin(Timer * 0.03f + NPC.whoAmI);
            Vector2 place = WantsSting
                ? target.Center + new Vector2(Side * StingApproach, -20f)
                : target.Center + new Vector2(Side * PassDistance, height);
            // Ещё не на своей стороне — проходит над головой, а у поверхности под ногами, но не сквозь игрока
            if ((NPC.Center.X - target.Center.X) * Side < StingApproach / 2f)
            {
                bool roomAbove = Collision.WetCollision(target.Center - new Vector2(8f, CrossHeight + 24f), 16, 16);
                place = target.Center + new Vector2(Side * StingApproach, roomAbove ? -CrossHeight : CrossHeight);
            }
            Swim(place, target.Center);

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            // Упёрся в стену — заходит с другой стороны
            _blockedTicks = NPC.collideX || NPC.collideY ? _blockedTicks + 1 : Math.Max(0, _blockedTicks - 1);
            if (_blockedTicks > BlockedTicksToTurn)
            {
                _blockedTicks = 0;
                Plan = -Plan;
                NPC.netUpdate = true;
            }

            float distance = NPC.Distance(target.Center);
            if (Cooldown > 0f || distance > SightRange
                || !Collision.CanHitLine(NPC.position, NPC.width, NPC.height, target.position, target.width, target.height))
                return;

            // На берег за игроком не выпрыгивает — туда только стреляет
            bool close = distance < StingRange && target.wet;
            if (close)
                Enter(RayState.StingWindup, StingWindupTicks);
            else if (!WantsSting || !target.wet || Timer > StingPatience)
                Enter(RayState.ShotWindup, ShotWindupTicks);
        }

        // Плывёт к точке. Тянет только на взмахе вниз, на подъёме крыльев скользит
        private void Swim(Vector2 place, Vector2 lookAt)
        {
            float speed = NPC.velocity.Length();
            _swimPhase = (_swimPhase + FlapSpeed + speed * FlapPerSpeed) % SwimFrames;
            float thrust = _swimPhase >= SwimFrames / 2f ? 1.5f : 0.6f;

            Vector2 toPlace = place - NPC.Center;
            Vector2 desired = toPlace.SafeNormalize(Vector2.Zero) * GlideSpeed * Math.Min(1f, toPlace.Length() / ArriveDistance);
            if (desired.Y < 0f && NearSurface())
                desired.Y = 1f;
            NPC.velocity = Vector2.Lerp(NPC.velocity, desired, GlideSteer * thrust);
            BounceOffWalls();

            // На ходу смотрит вперёд, у своего места — на игрока
            float look = Math.Abs(NPC.velocity.X) > 2.5f ? NPC.velocity.X : lookAt.X - NPC.Center.X;
            if (Math.Abs(look) > 0.5f)
                Face(Math.Sign(look));
            Pitch(MathF.Atan2(NPC.velocity.Y, Math.Abs(NPC.velocity.X) + 3f), MaxPitch, 0.1f);
        }

        // Замах общий: хвост взводится, потом жало находит цель. В последние тики прицел заперт — можно уйти
        private void UpdateWindup(Player target)
        {
            Timer--;
            Vector2 toTarget = target.Center - NPC.Center;
            Face(toTarget.X >= 0f ? 1 : -1);
            NPC.velocity *= 0.93f;
            if (State == RayState.StingWindup)
                NPC.velocity -= toTarget.SafeNormalize(Vector2.Zero) * 0.25f;
            else if (Elapsed > ShotWindupTicks / 2)
                NPC.velocity -= toTarget.SafeNormalize(Vector2.Zero) * DrawBack;
            if (NPC.velocity.Y < 0f && NearSurface())
                NPC.velocity.Y = 0f;

            if (Timer > AimLockTicks)
            {
                float lead = State == RayState.ShotWindup ? ShotLeadTicks : 0f;
                _aim = target.Center + target.velocity * lead;
            }
            Vector2 toAim = _aim - NPC.Center;
            Pitch(MathF.Atan2(toAim.Y, Math.Abs(toAim.X)) - (State == RayState.ShotWindup ? StrikeDip : 0f), MaxAimPitch, 0.18f);

            if (Timer > 0f)
                return;
            if (State == RayState.StingWindup)
                Lunge();
            else
                Shoot();
        }

        private void Shoot()
        {
            Vector2 tip = FramePoint(StrikeTip);
            Vector2 direction = (_aim - tip).SafeNormalize(new Vector2(NPC.direction, 0f));
            NPC.velocity = -direction * ShotRecoil;
            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                int damage = NPC.GetAttackDamage_ForProjectiles(ShotDamage, ShotDamage * 0.75f);
                Projectile.NewProjectile(NPC.GetSource_FromAI(), tip, direction * ShotSpeed,
                    ModContent.ProjectileType<StingrayBolt>(), damage, 2f, Main.myPlayer);
            }
            Enter(RayState.Recover, ShotRecoverTicks);
        }

        // Остриё на кадре удара выше тела, поэтому целит не серединой, а линией жала
        private void Lunge()
        {
            Vector2 toAim = _aim - NPC.Center;
            Pitch(MathF.Atan2(toAim.Y, Math.Abs(toAim.X)), MaxAimPitch, 1f);
            Vector2 above = new Vector2(0f, StrikeTip.Y - BodyOrigin.Y).RotatedBy(NPC.rotation);
            NPC.velocity = (toAim - above).SafeNormalize(new Vector2(NPC.direction, 0f)) * LungeSpeed;
            Enter(RayState.Sting, StingTicks);
        }

        private void UpdateSting()
        {
            Timer--;
            NPC.velocity *= LungeDrag;
            if (Timer <= 0f)
                Enter(RayState.Recover, StingRecoverTicks);
        }

        private void UpdateRecover()
        {
            Timer--;
            NPC.velocity *= 0.95f;
            NPC.velocity.Y += 0.02f;
            _swimPhase = (_swimPhase + FlapSpeed * 0.6f) % SwimFrames;
            Pitch(0f, MaxPitch, 0.06f);
            if (Timer <= 0f)
                FinishAttack();
        }

        // После атаки проходит мимо игрока на другую сторону
        private void FinishAttack()
        {
            Enter(RayState.Glide, 0);
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            Cooldown = Main.rand.Next(CooldownMin, CooldownMax);
            NewPlan(-Side);
        }

        private void NewPlan(int side)
        {
            Plan = side * (Main.rand.NextBool() ? 2 : 1);
            NPC.netUpdate = true;
        }

        private void Enter(RayState state, int ticks)
        {
            State = state;
            Timer = ticks;
            NPC.netUpdate = true;
        }

        // Оглушение молотом — та же поза, что после атаки: погас, дрейфует, без защиты
        public bool TryEnterStun(int ticks)
        {
            Enter(RayState.Recover, ticks);
            return true;
        }

        // На суше выпад доигрывает по дуге, потом бьётся, как рыба
        private void UpdateOutOfWater()
        {
            NPC.velocity.Y = Math.Min(NPC.velocity.Y + 0.3f, 10f);
            if (State == RayState.Sting)
            {
                UpdateSting();
                return;
            }

            if (State != RayState.Glide)
                Enter(RayState.Glide, 0);
            _swimPhase = (_swimPhase + 0.3f) % SwimFrames;
            Pitch(0f, MaxPitch, 0.1f);
            bool grounded = NPC.velocity.Y == 0f || NPC.collideY;
            if (!grounded)
                return;
            NPC.velocity.X *= 0.8f;
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            NPC.velocity = new Vector2(Main.rand.NextFloat(2f, 4.5f) * Main.rand.NextBool().ToDirectionInt(), Main.rand.NextFloat(-6f, -3.5f));
            Face(Math.Sign(NPC.velocity.X));
            NPC.netUpdate = true;
        }

        private void BounceOffWalls()
        {
            if (NPC.collideX)
                NPC.velocity.X = -NPC.oldVelocity.X * 0.5f;
            if (NPC.collideY)
                NPC.velocity.Y = -NPC.oldVelocity.Y * 0.5f;
        }

        private bool NearSurface() => !Collision.WetCollision(NPC.position - new Vector2(0f, 26f), NPC.width, 8);

        private void Face(int direction)
        {
            // Поворачивается зеркалом: наклон тоже меняет знак, иначе нос дёргался бы
            if (NPC.direction == -direction)
                NPC.rotation = -NPC.rotation;
            NPC.direction = direction;
            NPC.spriteDirection = direction;
        }

        // pitch > 0 — нос вниз, в какую бы сторону скат ни смотрел
        private void Pitch(float pitch, float limit, float speed)
            => NPC.rotation = MathHelper.Lerp(NPC.rotation, MathHelper.Clamp(pitch, -limit, limit) * NPC.direction, speed);

        // Точка кадра (лицом влево) — в мир, с поворотом и отражением
        private Vector2 FramePoint(Vector2 framePoint)
        {
            Vector2 local = framePoint - BodyOrigin;
            if (NPC.spriteDirection == 1)
                local.X = -local.X;
            return NPC.Center + new Vector2(0f, NPC.gfxOffY) + local.RotatedBy(NPC.rotation) * NPC.scale;
        }

        // --- Урон ---

        private Rectangle StingBox => Utils.CenteredRectangle(FramePoint(Elapsed < StrikeTicks ? StrikeTip : HoldTip), new Vector2(StingBoxSize));

        public override bool ModifyCollisionData(Rectangle victimHitbox, ref int immunityCooldownSlot,
            ref MultipliableFloat damageMultiplier, ref Rectangle npcHitbox)
        {
            if (StingOut && victimHitbox.Intersects(StingBox))
            {
                npcHitbox = StingBox;
                damageMultiplier *= StingDamageScale;
            }
            return true;
        }

        public override void OnHitPlayer(Player target, Player.HurtInfo hurtInfo)
        {
            if (!StingOut || !target.Hitbox.Intersects(StingBox))
                return;
            target.AddBuff(BuffID.Poisoned, PoisonTicks);
            StingHitFx(target.Center);
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            SpawnHurtFx(hit);
            if (NPC.life <= 0)
                BodyGores.Burst(NPC, "Stingray", BodyGores.Stingray, NPC.Center + new Vector2(0f, NPC.gfxOffY), BodyOrigin,
                    FrameWidth, NPC.spriteDirection == 1, hit, NPC.rotation);
        }
    }
}
