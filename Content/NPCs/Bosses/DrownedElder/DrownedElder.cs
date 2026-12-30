using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Common.Systems.Loot;
using SoADev.Common.Utils;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Consumables;
using SoADev.Content.Items.Consumables.Keys;
using SoADev.Content.Items.Placeables;
using SoADev.Content.NPCs.Enemies;
using SoADev.Content.Projectiles;

namespace SoADev.Content.NPCs.Bosses
{
    // Утонувший староста: мини-босс кровавой луны у озера деревни (Docs/Story.md, «Кровавая луна»).
    // Встаёт из озера после полуночи (BloodTideSystem), раз за ночь. Волочит вырванную причальную сваю.
    //   Slam  — сваей из-за спины в землю: удар на длину сваи и волна по земле и воде в обе стороны
    //           (ElderWave, перепрыгивается). Во второй половине здоровья — сразу второй удар;
    //   Leap  — прыжок к игроку с ударом в месте приземления (зона показана);
    //   Cast  — невод (ElderNet): накрыл — тянет к себе на швартове и бьёт; мимо — лежит силком;
    //   Dive  — нырнул, бурун идёт под игрока, выпрыгивает рядом (зона показана).
    //   Зов на CallLife здоровья: три удара колокола, из воды встают тягуны и держат его швартовами.
    //   Пока цела хоть одна верёвка, он врос в землю, бьёт волнами и почти не получает урона.
    //   Перерубил все (или убил тягунов) — падает на колено: StaggerTicks без защиты. Не успел — рвётся сам.
    // Днём или без игроков уходит в воду. Добитый раздувается и лопается (.Swell.cs).
    // Атаки — в .Attacks.cs, рисунок и звук — в .Visuals.cs.
    // Пространство имён без папки: иначе оно совпало бы с именем класса
    [AutoloadBossHead]
    public partial class DrownedElder : ModNPC, INetThrower, ILineHolder, IStunReactive, IDrawsOwnBody, IHidesBody
    {
        internal enum EState
        {
            Rise, Stalk, Slam, Leap, Cast, Reel, Call, Moored, Stagger, Dive, Roar, Leave, Swell
        }

        // Первая встреча — до Глаза Ктулху; Grown — после печати I (BloodTideSystem)
        private const int LifeMax = 1300;
        private const int LifeMaxGrown = 2800;
        private const int Defense = 7;
        private const int DefenseGrown = 14;
        private const int ContactDamage = 20;
        private const float GrownDamage = 1.5f;
        private const float MooredDamageTaken = 0.2f;
        private const float StaggerDamageTaken = 1.3f;
        private static readonly float[] CallLife = [0.7f, 0.35f];
        private const float PhaseTwoLife = 0.5f;

        private const float WalkSpeed = 1.5f;
        private const float WalkSpeedPhaseTwo = 2.1f;
        private const float MaxStepUp = 34f;
        private const float HopVelocity = -7.5f;
        private const float LoseRange = 2600f;      // никого ближе — уходит
        private const int LoseTicks = 240;
        private const float CatchToss = -4.5f;   // предметы падают медленно: это около 100 px вверх
        private const int BodyTilesW = 3;
        private const int BodyTilesH = 5;

        internal EState State
        {
            get => (EState)NPC.ai[0];
            private set => NPC.ai[0] = (float)value;
        }

        private ref float Timer => ref NPC.ai[1];
        private ref float Param => ref NPC.ai[2];
        private ref float Cooldown => ref NPC.ai[3];

        private ArcHop _hop;
        private int _calls;            // сколько раз уже звал
        private bool _phaseTwo;
        private int _prey = -1;
        private int _lost;
        private int _unreached;        // сколько тиков игрок недосягаем
        private EState _lastAttack;
        private bool _flying;          // в прошлом тике летел по дуге, которая кончается на земле
        private const float KeepTimerWithin = 20f;
        private Vector3 _own = new(-1f, 0f, 0f);   // свои состояние, таймер и Param на конец тика

        private static bool Server => Main.netMode != NetmodeID.MultiplayerClient;
        private bool Grounded => NPC.velocity.Y == 0f || NPC.collideY && NPC.oldVelocity.Y > 0f;
        private bool PhaseTwo => _phaseTwo;
        // Встаёт из воды и ревёт с именем на экране: игроки замерли (BossIntroHold)
        private bool InIntro => State == EState.Rise || State == EState.Roar && Param > 0f;
        public bool BodyHidden => Submerged;
        private bool Submerged => State == EState.Rise && Timer <= RiseBoilTicks
            || State == EState.Dive && Timer > DiveHopTicks && Timer <= DiveHopTicks + DiveTicks
            || State == EState.Leave && Param > 0f && Timer > DiveHopTicks;

        // Верёвки сейчас держат старосту — считает каждый у себя по живым швартовам
        internal bool Anchored => State == EState.Moored && _lines > 0;
        private int _lines;

        public override string Texture => "SoADev/Content/NPCs/Bosses/DrownedElder/DrownedElder";
        public override string BossHeadTexture => Texture + "_Head_Boss";

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
            NPCID.Sets.MPAllowedEnemies[Type] = true;
            NPCID.Sets.TeleportationImmune[Type] = true;
            NPCID.Sets.SpecificDebuffImmunity[Type][BuffID.Confused] = true;
            NPCID.Sets.NPCBestiaryDrawOffset.Add(Type, new NPCID.Sets.NPCBestiaryDrawModifiers
            {
                Position = new Vector2(4f, 30f),
                PortraitPositionYOverride = 22f,
                Scale = 0.8f,
            });
        }

        public override void SetDefaults()
        {
            NPC.width = 52;
            NPC.height = 92;
            bool grown = BloodTideSystem.Grown;
            NPC.damage = grown ? (int)(ContactDamage * GrownDamage) : ContactDamage;
            NPC.defense = grown ? DefenseGrown : Defense;
            NPC.lifeMax = grown ? LifeMaxGrown : LifeMax;
            NPC.knockBackResist = 0f;
            NPC.aiStyle = -1;
            NPC.value = Item.buyPrice(gold: 2);
            NPC.HitSound = SoundID.NPCHit18 with { Pitch = -0.45f, Volume = 0.8f };
            NPC.DeathSound = SoundID.NPCDeath10 with { Pitch = -0.5f };
            NPC.npcSlots = 6f;
            NPC.rarity = 3;
            NPC.lavaImmune = true;
            NPC.waterMovementSpeed = 1f;
        }

        public override void ApplyDifficultyAndPlayerScaling(int numPlayers, float balance, float bossAdjustment)
            => NPC.lifeMax = (int)(NPC.lifeMax * 0.8f * balance);

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Jungle,
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Events.BloodMoon,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.DrownedElder.Bestiary")
            ]);
        }

        public override void ModifyNPCLoot(NPCLoot npcLoot)
        {
            // Мешок — на любой сложности, каждому участнику свой; его подбрасывает взрывом
            npcLoot.Add(new DropPerPlayerRule(ModContent.ItemType<ElderCatch>(),
                setup: (_, item) => item.velocity = new Vector2(Main.rand.NextFloat(-1.5f, 1.5f), CatchToss)));
            // Реликвия — в Master с него самого, не из мешка
            npcLoot.Add(ItemDropRule.MasterModeCommonDrop(ModContent.ItemType<DrownedElderRelic>()));
            // Ключ от его собственного дома в деревне; потерял — уронит снова
            npcLoot.Add(ItemDropRule.ByCondition(new ResidentKeyDrop(VillageResident.Elder), ModContent.ItemType<ElderKey>()));
        }

        public override void OnKill()
        {
            ReleaseHaulers();
            BloodTideSystem.CloseEye();
            NPC.SetEventFlagCleared(ref DownedBossSystem.downedDrownedElder, -1);
            // Он не NPC.boss: сама игра флаг клиентам не разошлёт
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.WorldData);
        }

        public override bool CheckActive() => false;   // уходит сам (Leave)

        // Сервер: встаёт из озера рядом с игроком
        public static NPC RiseFrom(Terraria.DataStructures.IEntitySource source, WaterShore.Site site)
        {
            Vector2 below = site.Water + new Vector2(0f, HideDepth);
            int index = NPC.NewNPC(source, (int)below.X, (int)below.Y, ModContent.NPCType<DrownedElder>());
            if (index >= Main.maxNPCs)
                return null;
            NPC npc = Main.npc[index];
            var elder = (DrownedElder)npc.ModNPC;
            elder._hop = new ArcHop { From = below, To = site.Land, Height = RiseHeight, Ticks = RiseHopTicks };
            elder.SetState(EState.Rise);
            npc.Bottom = below;
            npc.TargetClosest(false);
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.SyncNPC, number: index);
            return npc;
        }

        public static bool TryFindSite(Vector2 around, int minTiles, int maxTiles, out WaterShore.Site site)
            => WaterShore.TryFindSite(around, minTiles, maxTiles, BodyTilesW, BodyTilesH, out site);

        private const int SpawnedWaterTiles = 20;
        private bool _daySpawned;      // поставили днём — рассвета не ждёт

        // Сервер: старосту завели не через RiseFrom (DragonLens и подобные), дуги выхода у него нет.
        // Встаёт из воды рядом с этим местом; нет воды — ревёт прямо там
        private void SettleWhereSpawned()
        {
            _daySpawned = Main.dayTime;
            if (TryFindSite(NPC.Bottom, 0, SpawnedWaterTiles, out WaterShore.Site site))
            {
                Vector2 below = site.Water + new Vector2(0f, HideDepth);
                _hop = new ArcHop { From = below, To = site.Land, Height = RiseHeight, Ticks = RiseHopTicks };
                NPC.Bottom = below;
                SetState(EState.Rise);
                return;
            }
            if (WaterShore.TryFindFloor(NPC.Bottom - new Vector2(0f, 8f), BodyTilesW, BodyTilesH, 6, 8, 34, out Vector2 floor))
                NPC.Bottom = floor;
            SetState(EState.Roar, 1f);
        }

        private void SetState(EState state, float param = 0f)
        {
            State = state;
            Timer = 0f;
            Param = param;
            if (Server)
                SyncNow();
        }

        // Под обстрелом ваниль придерживает пакеты до полусекунды (netSpam) — смена состояния ждать не может
        private void SyncNow()
        {
            NPC.netUpdate = true;
            NPC.netSpam = 0;
        }

        public override void AI()
        {
            if (NPC.target < 0 || NPC.target >= Main.maxPlayers || !Main.player[NPC.target].active
                || Main.player[NPC.target].dead || Timer % 60 == 0)
                NPC.TargetClosest(false);
            Player target = Main.player[NPC.target];
            bool valid = target.active && !target.dead && Vector2.Distance(target.Center, NPC.Center) < LoseRange;

            if (Server && State == EState.Rise && _hop.Ticks == 0)
                SettleWhereSpawned();

            Timer++;
            if (Cooldown > 0f)
                Cooldown--;
            _lines = State == EState.Moored ? MooringLine.CountOn(NPC.whoAmI) : 0;

            NPC.noGravity = NPC.noTileCollide = false;
            NPC.dontTakeDamage = Submerged || InIntro || State == EState.Swell;
            NPC.defense = State == EState.Stagger ? 0 : NPC.defDefense;
            NPC.damage = Submerged || InIntro || State is EState.Stagger or EState.Leave or EState.Swell ? 0 : NPC.defDamage;

            if (Server && State is not (EState.Leave or EState.Swell))
            {
                bool day = Main.dayTime && !_daySpawned;
                _lost = valid && !day ? 0 : _lost + 1;
                if (day && State is EState.Stalk || _lost > LoseTicks)
                    StartLeave();
            }

            // Пакет увёл из прыжка раньше, чем клиент его доиграл: удар о землю всё равно нужен
            if (!Server && _flying && State is EState.Stalk or EState.Roar)
                ImpactEffects(NPC.Bottom);

            switch (State)
            {
                case EState.Rise: UpdateRise(); break;
                case EState.Slam: UpdateSlam(target); break;
                case EState.Leap: UpdateLeap(target, valid); break;
                case EState.Cast: UpdateCast(target, valid); break;
                case EState.Reel: UpdateReel(); break;
                case EState.Call: UpdateCall(); break;
                case EState.Moored: UpdateMoored(target); break;
                case EState.Stagger: UpdateStagger(); break;
                case EState.Dive: UpdateDive(target, valid); break;
                case EState.Roar: UpdateRoar(); break;
                case EState.Leave: UpdateLeave(); break;
                case EState.Swell: UpdateSwell(); break;
                default: UpdateStalk(target, valid); break;
            }

            if (Main.netMode != NetmodeID.Server)
                UpdatePose();
            _flying = LandingHopTick > 0f;
            _own = new Vector3(NPC.ai[0], Timer, Param);
        }

        // ---------- идёт на игрока и выбирает атаку ----------

        private void UpdateStalk(Player target, bool valid)
        {
            if (!valid)
            {
                NPC.velocity.X *= 0.8f;
                return;
            }

            Vector2 to = target.Center - NPC.Center;
            if (Math.Abs(to.X) > 14f)
                NPC.direction = Math.Sign(to.X);
            float speed = PhaseTwo ? WalkSpeedPhaseTwo : WalkSpeed;
            NPC.velocity.X = MathHelper.Lerp(NPC.velocity.X, Math.Abs(to.X) < 40f ? 0f : NPC.direction * speed, 0.12f);
            if (Grounded && NPC.collideX)
                NPC.velocity.Y = HopVelocity;
            NPC.gfxOffY *= 0.8f;
            NPC.gfxOffY += SoAPhysics.TryStepUp(NPC, MaxStepUp);

            if (!Server)
                return;
            _unreached = Math.Abs(to.X) > 420f || Math.Abs(to.Y) > 130f ? _unreached + 1 : 0;

            float life = NPC.life / (float)NPC.lifeMax;
            if (!_phaseTwo && life < PhaseTwoLife && Grounded)
            {
                _phaseTwo = true;
                SetState(EState.Roar);
                return;
            }
            if (_calls < CallLife.Length && life < CallLife[_calls] && Grounded)
            {
                _calls++;
                SetState(EState.Call);
                return;
            }
            if (Cooldown <= 0f && (Grounded || _unreached > 60))
                ChooseAttack(target, to);
        }

        // Близко — свая, на средней дистанции — прыжок или невод, далеко или высоко — прыжок или
        // через воду. Прошлая атака весит втрое меньше: порядок не заучить, но и подряд одно и то же редко
        private void ChooseAttack(Player target, Vector2 to)
        {
            float dx = Math.Abs(to.X), dy = Math.Abs(to.Y);
            // Стоит на дне: под водой махать нечем, только нырок и прыжок
            bool sunk = WaterShore.IsWater((int)(NPC.Center.X / 16f), (int)(NPC.Top.Y / 16f));
            bool reach = dx < SlamReach && dy < 100f && !sunk;
            bool water = WaterShore.TryFindWater(NPC.Center, 0, DiveWaterTiles, out _)
                && WaterShore.TryFindSite(target.Center, 0, DiveSiteTiles, BodyTilesW, BodyTilesH, out _);

            float slam = reach ? 5f : 0f;
            float leap = dx > 620f ? 0.2f : reach ? 0.5f : 2.2f;
            float cast = !sunk && dx is > 90f and < 460f && to.Y < 160f && !target.HasBuff<NettedDebuff>()
                && Collision.CanHitLine(NPC.Top, 1, 1, target.Center, 1, 1) ? 2.2f : 0f;
            float dive = water ? (sunk || _unreached > 90 ? 6f : reach ? 0.6f : 1.6f) : 0f;

            Weaken(ref slam, EState.Slam);
            Weaken(ref leap, EState.Leap);
            Weaken(ref cast, EState.Cast);
            Weaken(ref dive, EState.Dive);

            float roll = Main.rand.NextFloat(slam + leap + cast + dive);
            EState next = (roll -= slam) < 0f ? EState.Slam
                : (roll -= leap) < 0f ? EState.Leap
                : (roll -= cast) < 0f ? EState.Cast
                : EState.Dive;
            _lastAttack = next;
            _unreached = 0;
            SetState(next);
        }

        private void Weaken(ref float weight, EState attack)
        {
            if (_lastAttack == attack)
                weight *= 0.35f;
        }

        private void EndAttack(int rest)
        {
            Cooldown = PhaseTwo ? rest * 0.65f : rest;
            SetState(EState.Stalk);
        }

        // ---------- урон ----------

        public override void ModifyIncomingHit(ref NPC.HitModifiers modifiers)
        {
            if (Anchored)
                modifiers.FinalDamage *= MooredDamageTaken;
            else if (State == EState.Stagger)
                modifiers.FinalDamage *= StaggerDamageTaken;
        }

        // Молот его не оглушает, но сбивает замах
        public bool TryEnterStun(int ticks)
        {
            if (State is EState.Slam or EState.Cast && Timer < SlamWindup)
                EndAttack(30);
            return true;
        }

        public override bool? CanFallThroughPlatforms()
        {
            if (State is EState.Rise or EState.Leap or EState.Dive)
                return true;
            Player target = Main.player[NPC.target];
            return State == EState.Stalk && target.active && target.Top.Y > NPC.Bottom.Y + 8f;
        }

        // ---------- сеть ----------

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.Write((byte)_calls);
            writer.Write(_phaseTwo);
            writer.Write((short)_prey);
            _hop.Write(writer);
            writer.WriteVector2(_entry);
            writer.WriteVector2(_exit);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            int hopTicks = _hop.Ticks;
            _calls = reader.ReadByte();
            _phaseTwo = reader.ReadBoolean();
            _prey = reader.ReadInt16();
            _hop = ArcHop.Read(reader);
            _entry = reader.ReadVector2();
            _exit = reader.ReadVector2();
            KeepOwnTimer(hopTicks);
        }

        // То же состояние и та же дуга — таймер не дёргаем, иначе его события повторятся или выпадут
        private void KeepOwnTimer(int hopTicks)
        {
            if (_own.X != NPC.ai[0] || _own.Z != Param || hopTicks != _hop.Ticks || Math.Abs(_own.Y - Timer) >= KeepTimerWithin)
                return;
            Timer = _own.Y;
            if (NPC.noTileCollide)
                NPC.netOffset = Vector2.Zero;   // место всё равно посчитает дуга
        }
    }
}
