using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.Chat;
using Terraria.DataStructures;
using Terraria.GameContent.Bestiary;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Common.Systems.Loot;
using SoADev.Common.Utils;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Materials.Ores;
using SoADev.Content.Items.Weapons;

namespace SoADev.Content.NPCs.Bosses
{
    // Лавовый червь — редкий зверь Преисподней, с него падают Эссенция лавы и Инферно-сюрикен. Живёт
    // в глубоких лавовых озёрах, чаще всего в большом (LavaLairSystem — там же появление). Можно выудить
    // на Жареного червяка (WormBaitPlayer).
    //
    // Всё время в лаве; наружу выходит, только чтобы напасть:
    //   Lurk  — плывёт под лавой, сервер выбирает место и атаку;
    //   Feel  — над лавой стоят усики, перед броском дрожат и клонятся к игроку, лава кипит;
    //   Burst — вынырнул, крючья раскрылись. Дальше бросок (Wind → Lunge) или плевок (Spit);
    //   Lunge — попал: Hold, тащит в лаву, вырываются клавишами движения или уроном по червю
    //           (LavaWormGripPlayer). Мимо: крючья застряли в земле (Stuck) — время бить;
    //   Leap  — всё тело перелетает через игрока и ныряет по другую сторону;
    //   Crack — на половине здоровья камень трескается и слетает. Дальше быстрее, бросков два
    //           подряд, но голая лава принимает больше урона;
    //   Sink  — уходит в лаву.
    //
    // Поза — чистая функция состояния и таймера (.Pose.cs), поэтому по сети едет только состояние.
    // Следующее состояние выбирает сервер, клиент доигрывает своё до конца и ждёт.
    // Атаки — .Attacks.cs, рисунок и звук — .Visuals.cs, попадания по телу — LavaWormBody
    public partial class LavaWorm : ModNPC, IOwnHellfire
    {
        internal enum EState { Lurk, Feel, Burst, Wind, Lunge, Hold, Stuck, Spit, Leap, Crack, Sink }
        internal enum EAttack { Grab, Spit, Leap }

        private const int LifeMax = 3200;
        private const int Defense = 16;
        private const int ContactDamage = 44;
        private const float BareDamageTaken = 1.25f;
        private const float StuckDamageTaken = 1.2f;
        private const float RageLife = 0.5f;
        private const int MidFightShards = 3;
        private const int KillShardsMin = 9, KillShardsMax = 12;
        private const float LoseRange = 1500f;
        private const int LoseTicks = 420;

        internal EState State
        {
            get => (EState)NPC.ai[0];
            private set => NPC.ai[0] = (float)value;
        }

        private ref float Timer => ref NPC.ai[1];
        private ref float Param => ref NPC.ai[2];      // вариант состояния: у Feel — атака, у Stuck и Sink — см. там
        internal int Held => State == EState.Hold ? (int)NPC.ai[3] : -1;

        private Vector2 _base;          // точка на поверхности лавы, откуда он торчит
        private int _side = 1;          // 1 — смотрит влево (как нарисован), -1 — вправо
        private Vector2 _aim;           // куда бьёт бросок, мир
        private float _landX;           // где ныряет прыжок, мир
        private bool _bare;             // камень уже слетел
        private EAttack _lastAttack = EAttack.Leap;
        private int _lost;
        private int _holdLife;

        private static bool Server => Main.netMode != NetmodeID.MultiplayerClient;
        private bool Hidden => ToWorld(_pose.Head).Y > _base.Y - 6f && !(State == EState.Leap && _rings > 0 && Exposed(_rings / 2));

        public override string Texture => "SoADev/Content/NPCs/Bosses/LavaWorm/LavaWorm";

        public override void SetStaticDefaults()
        {
            NPCID.Sets.MPAllowedEnemies[Type] = true;
            NPCID.Sets.TeleportationImmune[Type] = true;
            NPCID.Sets.MustAlwaysDraw[Type] = true;
            foreach (int buff in (int[])[BuffID.Confused, BuffID.OnFire, BuffID.OnFire3, BuffID.Burning])
                NPCID.Sets.SpecificDebuffImmunity[Type][buff] = true;
            NPCID.Sets.NPCBestiaryDrawOffset.Add(Type, new NPCID.Sets.NPCBestiaryDrawModifiers
            {
                CustomTexturePath = Texture,
                Scale = 0.5f,
                PortraitScale = 0.5f,
                Position = new Vector2(14f, 18f),
                PortraitPositionYOverride = 20f,
            });
        }

        public override void SetDefaults()
        {
            NPC.width = 60;
            NPC.height = 60;
            NPC.damage = ContactDamage;
            NPC.defense = Defense;
            NPC.lifeMax = LifeMax;
            NPC.knockBackResist = 0f;
            NPC.aiStyle = -1;
            NPC.noGravity = true;
            NPC.noTileCollide = true;
            NPC.behindTiles = true;         // крючья и тело уходят за блоки берега
            NPC.lavaImmune = true;
            NPC.value = Item.buyPrice(gold: 3);
            NPC.HitSound = LavaWormSounds.Hit;
            NPC.DeathSound = LavaWormSounds.Death;
            NPC.npcSlots = 6f;
            NPC.rarity = 3;
        }

        public override void ApplyDifficultyAndPlayerScaling(int numPlayers, float balance, float bossAdjustment)
            => NPC.lifeMax = (int)(NPC.lifeMax * 0.8f * balance);

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.TheUnderworld,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.LavaWorm.Bestiary")
            ]);
        }

        // Часть осколков слетает в бою, на половине здоровья (DropMidFight); остальное — здесь, каждому своё
        public override void ModifyNPCLoot(NPCLoot npcLoot)
        {
            npcLoot.Add(new DropPerPlayerRule(ModContent.ItemType<LavaShard>(), setup: Toss, min: KillShardsMin, max: KillShardsMax));
            npcLoot.Add(new DropPerPlayerRule(ModContent.ItemType<InfernoShuriken>(), setup: Toss));
        }

        private static void Toss(NPC npc, Item item) => item.velocity = TossToShore(npc);

        public override void OnKill()
        {
            LavaLairSystem.WormKilled();
            NPC.SetEventFlagCleared(ref DownedBossSystem.downedLavaWorm, -1);
            // Он не NPC.boss: сама игра флаг клиентам не разошлёт
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.WorldData);
        }

        public override bool CheckActive() => false;    // уходит сам: некого есть — см. UpdateLurk

        // Сервер: заводит червя под лавой рядом с игроком
        internal static NPC SpawnFor(IEntitySource source, Player player, Vector2 surface)
        {
            int index = NPC.NewNPC(source, (int)surface.X, (int)(surface.Y + LurkDepth), ModContent.NPCType<LavaWorm>(), Target: player.whoAmI);
            if (index >= Main.maxNPCs)
                return null;
            NPC npc = Main.npc[index];
            var worm = (LavaWorm)npc.ModNPC;
            worm._base = surface;
            worm.StartFeel(player, first: true);
            worm.SpawnBody(source);
            return npc;
        }

        private void SpawnBody(IEntitySource source)
        {
            int index = NPC.whoAmI;
            NetMessage.SendData(MessageID.SyncNPC, number: index);  // раньше тела: без головы оно пропадёт
            for (int i = 0; i < LavaWormBody.Count; i++)
            {
                int part = NPC.NewNPC(source, (int)_base.X, (int)(_base.Y + LurkDepth), ModContent.NPCType<LavaWormBody>(),
                    index, index, i);
                if (part < Main.maxNPCs)
                    NetMessage.SendData(MessageID.SyncNPC, number: part);
            }
        }

        // Сервер: червя завели не через SpawnFor (удочка, DragonLens) — ни места в лаве, ни тела у него нет.
        // Встаёт в лаве там, где его поставили, иначе — в ближайшей к игроку
        private bool SettleWhereSpawned(Player target)
        {
            if (OtherWormAlive())
            {
                Vanish();
                return false;
            }
            Point at = NPC.Bottom.ToTileCoordinates();
            if (LavaPools.TrySurface(at.X, at.Y, out Vector2 surface))
            {
                _base = surface;
                _side = target.Center.X <= surface.X ? 1 : -1;
                _lastAttack = EAttack.Grab;
                NPC.ai[3] = FirstFeelTicks;
                SetState(EState.Feel, (float)EAttack.Grab);
            }
            else if (!StartFeel(target, first: true))
            {
                var text = NetworkText.FromKey("Mods.SoADev.NPCs.LavaWorm.NoLava");
                if (Main.netMode == NetmodeID.Server)
                    ChatHelper.BroadcastChatMessage(text, Color.Orange);
                else
                    Main.NewText(text.ToString(), Color.Orange);
                Vanish();
                return false;
            }
            SpawnBody(NPC.GetSource_FromAI());
            return true;
        }

        // Двое выудили разом: остаётся первый
        private bool OtherWormAlive()
        {
            foreach (NPC npc in Main.ActiveNPCs)
                if (npc.type == Type && npc.whoAmI != NPC.whoAmI)
                    return true;
            return false;
        }

        private void Vanish()
        {
            NPC.active = false;
            NPC.netSkip = -1;
            NPC.life = 0;
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.SyncNPC, number: NPC.whoAmI);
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
            if (NPC.target < 0 || NPC.target >= Main.maxPlayers || !Alive(Main.player[NPC.target]) || State == EState.Lurk && Timer % 60 == 0)
                NPC.TargetClosest(false);
            Player target = Main.player[NPC.target];
            if (_base == Vector2.Zero && (!Server || !SettleWhereSpawned(target)))
                return;     // клиент ждёт место от сервера

            ExpireClaim();
            NoticeState();
            Timer++;

            switch (State)
            {
                case EState.Feel: UpdateFeel(target); break;
                case EState.Burst: UpdateBurst(target); break;
                case EState.Wind: UpdateWind(target); break;
                case EState.Lunge: UpdateLunge(); break;
                case EState.Hold: UpdateHold(); break;
                case EState.Stuck: UpdateStuck(); break;
                case EState.Spit: UpdateSpit(target); break;
                case EState.Leap: UpdateLeap(); break;
                case EState.Crack: UpdateCrack(); break;
                case EState.Sink: UpdateSink(); break;
                default: UpdateLurk(target); break;
            }

            NoticeState();
            UpdatePose();
            NPC.velocity = Vector2.Zero;
            NPC.netOffset = Vector2.Zero;   // место считается из позы, сглаживать пакетный сдвиг нечего
            NPC.Center = ToWorld(_pose.Head + Facing(_pose.Angle) * HitboxAhead);
            NPC.dontTakeDamage = Hidden;
            NPC.chaseable = !Hidden;
            NPC.damage = State == EState.Leap || State == EState.Burst && Timer < BurstRise ? NPC.defDamage : 0;
            PlaceBody();
            CarryHeld();
            if (Main.netMode != NetmodeID.Server)
                UpdateVisuals(target);
            _firedUpTo = Timer;
            _ownAi = AiNow;
        }

        // ---------- одноразовые события ----------

        // Состояние меняется и своим кодом, и пакетом; событие тика T срабатывает, когда таймер его
        // перешагнул. Сравнивать таймер на равенство нельзя: пакет его передвигает
        private EState _noticed = (EState)(-1);
        private float _firedUpTo;

        private void NoticeState()
        {
            NPC.HitSound = HitVoice;
            if (_noticed == State)
                return;
            _noticed = State;
            _firedUpTo = -1f;
            // Пакет мог прийти раньше, чем бросок дошёл до земли
            _poseFrom = State == EState.Stuck ? LungePose(LungeTicks) : _pose;
            if (State == EState.Feel)
                _poseFrom = _pose = HiddenPose;
            if (State == EState.Hold)
                _holdLife = NPC.life;
        }

        // Камень звенит, голая лава шипит
        internal SoundStyle HitVoice => _bare ? LavaWormSounds.HitBare : LavaWormSounds.Hit;

        private bool Passed(float tick) => _firedUpTo < tick && Timer >= tick;

        private static bool Alive(Player player) => player.active && !player.dead && !player.ghost;

        // ---------- урон ----------

        public override void ModifyIncomingHit(ref NPC.HitModifiers modifiers)
        {
            if (_bare)
                modifiers.FinalDamage *= BareDamageTaken;
            if (State == EState.Stuck)
                modifiers.FinalDamage *= StuckDamageTaken;
        }

        // Стрела, прошедшая тело насквозь, или взмах меча задевают червя один раз, а не по разу за кольцо
        private const int SameShotTicks = 12;
        private (uint Tick, int Part)[] _shots, _swings;

        private static bool AlreadyHit((uint Tick, int Part)[] hits, int by, int part, int window)
            => hits != null && hits[by].Tick != 0 && hits[by].Part != part && Main.GameUpdateCount - hits[by].Tick < window;

        internal bool? CanBeShot(Projectile projectile, int part)
            => AlreadyHit(_shots, projectile.whoAmI, part, SameShotTicks) ? false : null;

        internal bool? CanBeStruck(Player player, int part)
            => AlreadyHit(_swings, player.whoAmI, part, Math.Max(player.itemAnimationMax, 1)) ? false : null;

        internal void MarkShot(Projectile projectile, int part)
            => (_shots ??= new (uint, int)[Main.maxProjectiles + 1])[projectile.whoAmI] = (Main.GameUpdateCount, part);

        internal void MarkStruck(Player player, int part)
            => (_swings ??= new (uint, int)[Main.maxPlayers + 1])[player.whoAmI] = (Main.GameUpdateCount, part);

        public override bool? CanBeHitByProjectile(Projectile projectile) => CanBeShot(projectile, -1);
        public override bool? CanBeHitByItem(Player player, Item item) => CanBeStruck(player, -1);
        public override void OnHitByProjectile(Projectile projectile, NPC.HitInfo hit, int damageDone) => MarkShot(projectile, -1);
        public override void OnHitByItem(Player player, Item item, NPC.HitInfo hit, int damageDone) => MarkStruck(player, -1);

        // ---------- добыча ----------

        // Летит к ногам игрока: со дна озера его не достать
        private static Vector2 TossToShore(NPC npc)
        {
            const float ticks = 60f;
            const float slowed = 20f;      // предмет теряет 5% скорости по X за тик: весь путь — 20 скоростей
            const float gravity = 0.1f;
            Player player = Main.player[npc.target];
            Vector2 to = player.Bottom + new Vector2(Main.rand.NextFloat(-50f, 50f), 0f) - npc.Center;
            return new Vector2(MathHelper.Clamp(to.X / slowed, -28f, 28f),
                MathHelper.Clamp(to.Y / ticks - gravity * ticks / 2f, -8f, 2f));
        }

        private void DropMidFight()
        {
            int index = Item.NewItem(NPC.GetSource_Loot(), NPC.Hitbox, ModContent.ItemType<LavaShard>(), noBroadcast: true);
            Main.item[index].velocity = TossToShore(NPC);
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.SyncItem, number: index);
        }

        // ---------- сеть ----------

        public override void SendExtraAI(BinaryWriter writer)
        {
            writer.WriteVector2(_base);
            writer.WriteVector2(_aim);
            writer.Write(_landX);
            writer.Write((sbyte)_side);
            writer.Write(_bare);
        }

        public override void ReceiveExtraAI(BinaryReader reader)
        {
            _base = reader.ReadVector2();
            _aim = reader.ReadVector2();
            _landX = reader.ReadSingle();
            _side = reader.ReadSByte();
            _bare = reader.ReadBoolean();
            KeepOwnState();
        }

        // Схватил ли червь игрока и вырвался ли тот, решает машина игрока. Пока сервер об этом не узнал,
        // его пакеты говорят о прошлом: их откладываем, иначе захват мигнёт и сработает дважды
        private const int ClaimTicks = 45;
        private const float KeepTimerWithin = 20f;
        private int _claim;
        private Vector4 _ownAi;
        private Vector4? _refused;

        private Vector4 AiNow
        {
            get => new(NPC.ai[0], NPC.ai[1], NPC.ai[2], NPC.ai[3]);
            set => (NPC.ai[0], NPC.ai[1], NPC.ai[2], NPC.ai[3]) = (value.X, value.Y, value.Z, value.W);
        }

        private void Claim()
        {
            _ownAi = AiNow;
            _refused = null;
            _claim = Server ? 0 : ClaimTicks;
        }

        // Клиент: пакет уже записал в ai состояние сервера
        private void KeepOwnState()
        {
            if (_claim > 0 && (_ownAi.X == (float)EState.Hold) != (State == EState.Hold))
            {
                _refused = AiNow;
                AiNow = _ownAi;
                return;
            }
            _claim = 0;
            _refused = null;
            // То же состояние — таймер не дёргаем, иначе его события повторятся
            if (_ownAi.X == NPC.ai[0] && _ownAi.Z == Param && Math.Abs(_ownAi.Y - Timer) < KeepTimerWithin)
                Timer = _ownAi.Y;
        }

        // Сервер так и не согласился — верим ему
        private void ExpireClaim()
        {
            if (_claim <= 0 || --_claim > 0 || _refused is not { } server)
                return;
            AiNow = server;
            _refused = null;
        }
    }
}
