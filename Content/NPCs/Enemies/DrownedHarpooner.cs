using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Accessories;
using SoADev.Content.Items.Materials;
using SoADev.Content.Biomes;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Tools;
using SoADev.Content.Projectiles.Harpooner;

namespace SoADev.Content.NPCs.Enemies
{
    // Утонувший гарпунщик: водолаз в латунном шлеме, спустился за экспедицией и не поднялся.
    // Ритм «прицел — выстрел — без гарпуна»:
    //   прицел: вскидывает гарпунное ружьё, последние LockTicks прицел уже не следит — можно уйти вбок;
    //   выстрел: гарпун на верёвке летит по прямой (HarpoonerHarpoon), и пока он не вернулся,
    //   ружьё пустое — это окно. Дальше три исхода:
    //     попал в игрока — тянет его к себе (HarpoonHookPlayer) и бьёт гарпуном с ружья. Вырваться: любой рывок
    //       или набить HaulBreakDamage урона, пока тянет, — тогда его самого шатает;
    //     воткнулся в стену — подтягивается к гарпуну сам: так он перебирается между палубами,
    //       а пока висит на верёвке — без защиты;
    //     ушёл в пустоту — сматывает верёвку, самое длинное окно.
    //   Вплотную — тычок заряженным ружьём без выстрела.
    // Спрайты рисованные: кадр 0 и руки с ружьём — от руки, кадры 1–10 собраны из кадра 0
    // сдвигом корпуса и ног. В листе тело без рук; руки с ружьём —
    // отдельная текстура, её здесь поворачиваем вокруг плеча, заряженный гарпун торчит из дула.
    // Верёвку от дула рисует сам снаряд. Весь показ (свечение иллюминатора, шланг, шаги, куски
    // при смерти) — в DrownedHarpooner.Visuals.cs
    internal partial class DrownedHarpooner : ModNPC, IStunReactive, IDrawsOwnBody
    {
        internal enum HState
        {
            Wander,
            Approach,
            Windup,
            Throw,
            Unarmed,   // гарпун в полёте или возвращается
            Reel,      // подтягивается к воткнутому гарпуну
            Haul,      // тянет зацепленного игрока
            Strike,    // тычок древком
            Dazed
        }

        // Кадры листа (56x64): 0 стоит, 1–4 ход, 5 прицел, 6 отдача, 7 тянет верёвку,
        // 8 тычок, 9 оглушён, 10 висит на верёвке
        private const int FrameCount = 11;
        private const int FrameIdle = 0;
        private const int FrameWalkFirst = 1;
        private const int WalkFrames = 4;
        private const int FrameWindup = 5;
        private const int FrameThrow = 6;
        private const int FrameHaul = 7;
        private const int FrameStrike = 8;
        private const int FrameDazed = 9;
        private const int FrameReel = 10;
        private const int FrameW = 56;
        private const int FrameH = 64;

        // Плечо в кадре (мировые px от левого верхнего угла, лицом вправо)
        private static readonly Vector2[] Shoulders =
        [
            new(35, 31), new(35, 31), new(35, 33), new(35, 31), new(35, 33),
            new(37, 33), new(33, 33), new(31, 33), new(39, 33), new(37, 35), new(35, 31)
        ];

        // Руки с ружьём (DrownedHarpooner_Gun): точки от плеча вдоль ствола, px, ствол вправо
        internal const string GunTexture = "SoADev/Content/NPCs/Enemies/DrownedHarpooner_Gun";
        private static readonly Vector2 GunOrigin = new(5f, 7f);       // плечо в текстуре
        private static readonly Vector2 Muzzle = new(44f, 0f);          // отсюда идёт верёвка
        private static readonly Vector2 SpearCenter = new(36f, 0f);     // заряженный гарпун торчит из дула
        private static readonly Vector2 SpearTip = new(59f, 0f);

        // Ходьба
        private const float WanderSpeed = 0.7f;
        private const float WalkSpeed = 1.3f;
        private const float Accel = 0.1f;
        private const float HopVelocity = -6.5f;

        // Бой
        private const float NoticeRange = 560f;
        private const float ThrowRange = 400f;
        private const float MinThrowRange = 96f;
        private const float StrikeRange = 64f;     // вплотную — тычок, а не бросок
        private const int WindupTicks = 36;
        private const int LockTicks = 12;           // последние тики замаха прицел не следит
        private const int ThrowPoseTicks = 14;
        private const float RecoilSlide = 2.2f;
        internal const float ThrowSpeed = 14f;
        private const int UnarmedMaxTicks = 240;   // страховка: гарпун пропал — через 4 с снова с гарпуном
        private const int ThrowCooldown = 75;
        private const int StrikeWindbackTicks = 14;
        private const int StrikeRecoverTicks = 24;   // выпад 8 тиков + замер после него
        private const float StrikeLunge = 4.5f;

        // Подтяжка игрока
        private const int HaulMaxTicks = 100;
        private const float HaulStrikeRange = 46f;   // игрок отцепляется на 34 px — тычок с выпадом достаёт
        private const int HaulBreakDamage = 30;   // столько урона, пока тянет, — и его шатает
        private const int HaulBreakDazeTicks = 75;
        private const int DashBreakDazeTicks = 60;

        // Подтяжка себя к гарпуну
        private const float ReelSpeed = 9f;
        private const int ReelMaxTicks = 80;
        private const int LandDazeTicks = 40;

        private const int ContactDamage = 18;
        private const int StrikeDamage = 28;
        // Гарпун — это крючок, главный урон — тычок в конце. Ваниль удваивает урон вражеских снарядов
        // (и ещё раз в Expert), поэтому здесь половина: ~14 в Classic, ~24 в Expert
        private const int HarpoonDamage = 7;
        private const int HarpoonDamageExpert = 6;

        // NPC.ai синхронизирует ваниль
        internal HState State
        {
            get => (HState)NPC.ai[0];
            private set => NPC.ai[0] = (float)value;
        }

        private ref float Timer => ref NPC.ai[1];
        private ref float Param => ref NPC.ai[2];      // замах — угол прицела; оглушение — длительность; брожение — длина отрезка
        private ref float Cooldown => ref NPC.ai[3];   // до следующего броска

        private const int RaiseTicks = 8;           // вскидывает ружьё к прицелу столько тиков

        private int _haulLife;      // только сервер: здоровье на начале подтяжки
        private int _haulPlayer = -1;
        private Vector2 _reelLastPos;
        private int _reelStuck;

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
            // Послеобразы, пока летит на верёвке или делает выпад
            NPCID.Sets.TrailCacheLength[Type] = AfterimageCount;
            NPCID.Sets.TrailingMode[Type] = 1;
            NPCID.Sets.NPCBestiaryDrawModifiers drawModifiers = new() { Velocity = 1f };
            NPCID.Sets.NPCBestiaryDrawOffset.Add(Type, drawModifiers);
        }

        public override void SetDefaults()
        {
            NPC.width = 28;
            NPC.height = 58;
            NPC.damage = ContactDamage;
            NPC.defense = 10;
            NPC.lifeMax = 160;
            NPC.HitSound = SoundID.NPCHit4 with { Pitch = -0.35f, Volume = 0.8f }; // латунь гудит
            NPC.DeathSound = SoundID.NPCDeath2;
            NPC.value = 200f;
            NPC.knockBackResist = 0.4f;
            NPC.aiStyle = -1;

            SpawnModBiomes = [ModContent.GetInstance<NobodysShoreBiome>().Type];
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Ocean,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.DrownedHarpooner.Bestiary")
            ]);
        }

        public override float SpawnChance(NPCSpawnInfo spawnInfo)
        {
            // SpawnModBiomes влияет только на бестиарий, биом проверяем сами. Ходит по дну и по палубам —
            // и в воде, и на суше; днём редко, ночью чаще, в кровавую луну ещё чаще
            if (!spawnInfo.Player.InModBiome<NobodysShoreBiome>())
                return 0f;
            if (Main.bloodMoon)
                return 0.3f;
            return Main.dayTime ? 0.06f : 0.18f;
        }

        private const int HarpoonHookDropChance = 20;
        private const int RubberGloveDropChance = 10;

        public override void ModifyNPCLoot(NPCLoot npcLoot)
        {
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<Rubber>(), 2, 1, 4));
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<HarpoonHook>(), HarpoonHookDropChance));
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<RubberGlove>(), RubberGloveDropChance));
        }

        private bool Server => Main.netMode != NetmodeID.MultiplayerClient;

        private bool Grounded => NPC.velocity.Y == 0f || NPC.collideY && NPC.oldVelocity.Y > 0f;

        internal bool Armed => State is not (HState.Throw or HState.Unarmed or HState.Reel or HState.Haul);

        private void SetState(HState state, float param = 0f)
        {
            State = state;
            Timer = 0f;
            Param = param;
            NPC.netUpdate = true;
        }

        // ---------- ИИ ----------

        public override void AI()
        {
            NPC.TargetClosest(faceTarget: false);
            // Только что заспавнился и сразу потерял цель — ещё ни разу не повернулся: 0 ломает позу
            if (NPC.direction == 0)
                NPC.direction = 1;
            Player target = Main.player[NPC.target];
            bool targetValid = target.active && !target.dead;

            NPC.defense = State is HState.Reel or HState.Dazed ? 0 : NPC.defDefense;
            // От defDamage, а не константой: в нём уже масштаб Expert/Master
            NPC.damage = State switch
            {
                HState.Strike when !StrikeWindingBack => NPC.defDamage * StrikeDamage / ContactDamage,
                HState.Reel => 0,
                _ => NPC.defDamage
            };
            NPC.knockBackResist = State is HState.Windup or HState.Haul or HState.Strike or HState.Reel ? 0f : 0.4f;
            NPC.noGravity = State == HState.Reel;
            // По дну шагает тяжело; на верёвке вода его не держит
            NPC.waterMovementSpeed = State == HState.Reel ? 1f : 0.6f;

            Timer++;
            _tremble = Main.rand.NextVector2Circular(0.6f, 0.3f);
            if (Cooldown > 0f)
                Cooldown--;

            switch (State)
            {
                case HState.Wander:
                    UpdateWander(target, targetValid);
                    break;
                case HState.Approach:
                    UpdateApproach(target, targetValid);
                    break;
                case HState.Windup:
                    UpdateWindup(target, targetValid);
                    break;
                case HState.Throw:
                    // Отдача сдвигает его на полшага назад, дальше сапоги тормозят
                    if (Timer == 1 && Grounded)
                        NPC.velocity.X = -Math.Sign(Math.Cos(Param)) * RecoilSlide;
                    NPC.velocity.X *= 0.82f;
                    if (Timer == 1 && Main.netMode != NetmodeID.Server)
                        FireEffects();
                    if (Server && Timer >= ThrowPoseTicks)
                        SetState(HState.Unarmed);
                    break;
                case HState.Unarmed:
                    UpdateUnarmed(target, targetValid);
                    break;
                case HState.Reel:
                    UpdateReel();
                    break;
                case HState.Haul:
                    UpdateHaul();
                    break;
                case HState.Strike:
                    UpdateStrike();
                    break;
                case HState.Dazed:
                    if (Timer == 1f && Param == HaulBreakDazeTicks && Main.netMode != NetmodeID.Server) // отбили: верёвка хлестнула назад
                        SoundEngine.PlaySound(SoundID.Item10 with { Pitch = 0.4f, Volume = 0.6f }, NPC.Center);
                    NPC.velocity.X *= 0.85f;
                    if (Server && Timer >= Param)
                        SetState(targetValid ? HState.Approach : HState.Wander, 30f);
                    break;
            }

            if (State is not (HState.Reel or HState.Strike))
                Collision.StepUp(ref NPC.position, ref NPC.velocity, NPC.width, NPC.height, ref NPC.stepSpeed, ref NPC.gfxOffY);

            NPC.spriteDirection = NPC.direction;
            UpdateGunFacing();

            if (Main.netMode != NetmodeID.Server)
                UpdateVisuals();
        }

        // Смотрит из иллюминатора: лучи к голове, середине и ногам игрока, хватит одного свободного.
        // Одна линия центр — центр по тайловой сетке цеплялась за любой блок между ними
        private bool Sees(Player target, float range)
        {
            if (Vector2.Distance(NPC.Center, target.Center) >= range)
                return false;
            Vector2 eye = BodyPoint(PortholeCenter);
            return Clear(eye, target.Top + new Vector2(0f, 6f))
                || Clear(eye, target.Center)
                || Clear(eye, target.Bottom - new Vector2(0f, 6f))
                || Clear(NPC.Center, target.Center);

            static bool Clear(Vector2 from, Vector2 to) => Collision.CanHitLine(from, 1, 1, to, 1, 1);
        }

        private void Walk(float speed)
        {
            NPC.velocity.X = MathHelper.Clamp(NPC.velocity.X + Math.Sign(speed - NPC.velocity.X) * Accel,
                -Math.Abs(speed), Math.Abs(speed));
            if (Math.Abs(NPC.velocity.X - speed) < Accel)
                NPC.velocity.X = speed;
        }

        private void UpdateWander(Player target, bool targetValid)
        {
            if (targetValid && Sees(target, NoticeRange))
            {
                if (Server)
                    SetState(HState.Approach);
                return;
            }

            if (!targetValid)
                NPC.EncourageDespawn(300);

            if (Server && Timer >= Math.Abs(Param))
            {
                NPC.direction = Main.rand.NextBool() ? 1 : -1;
                int length = Main.rand.Next(90, 240);
                SetState(HState.Wander, Main.rand.NextBool(3) ? -length : length);
                return;
            }

            Walk(Param < 0f ? 0f : NPC.direction * WanderSpeed);
            if (Grounded && NPC.collideX)
                NPC.velocity.Y = HopVelocity;
        }

        private void UpdateApproach(Player target, bool targetValid)
        {
            if (!targetValid || !Sees(target, NoticeRange * 1.3f))
            {
                if (Server)
                    SetState(HState.Wander, 60f);
                return;
            }

            int side = target.Center.X > NPC.Center.X ? 1 : -1;
            NPC.direction = side;
            float distance = Vector2.Distance(target.Center, NPC.Center);

            if (Server && Cooldown <= 0f && Grounded)
            {
                if (distance < StrikeRange)
                {
                    SetState(HState.Strike);
                    return;
                }
                if (distance > MinThrowRange && distance < ThrowRange && Sees(target, ThrowRange))
                {
                    SetState(HState.Windup, AimAt(target));
                    return;
                }
            }

            // Вплотную не лезет — ждёт отката, стоя рядом
            Walk(distance < StrikeRange * 0.8f ? 0f : side * WalkSpeed);
            if (Grounded && NPC.collideX)
                NPC.velocity.Y = HopVelocity;
        }

        private float AimAt(Player target) => (target.Center - ShoulderWorld(FrameWindup)).ToRotation();

        // Прицел: ведёт за игроком, последние LockTicks — замер. Стреляет по прямой
        private void UpdateWindup(Player target, bool targetValid)
        {
            NPC.velocity.X *= 0.8f;
            if (Timer == 1 && Main.netMode != NetmodeID.Server)
                SoundEngine.PlaySound(SoundID.Unlock with { Pitch = -0.2f, Volume = 0.6f }, NPC.Center); // взвёл

            if (Server && targetValid && Timer < WindupTicks - LockTicks)
            {
                Param = AimAt(target);
                if (Timer % 8 == 0)
                    NPC.netUpdate = true;
            }
            NPC.direction = Math.Cos(Param) >= 0 ? 1 : -1;

            // Прицел замер: блик на наконечнике, иллюминатор вспыхивает
            if (Timer == WindupTicks - LockTicks && Main.netMode != NetmodeID.Server)
                LockEffects();

            if (!Server || Timer < WindupTicks)
                return;

            // Гарпун вылетает с того места, где лежал на ружье
            Vector2 dir = Param.ToRotationVector2();
            Vector2 from = GunPoint(SpearCenter, FrameWindup);
            int damage = NPC.GetAttackDamage_ForProjectiles(HarpoonDamage, HarpoonDamageExpert);
            Projectile.NewProjectile(NPC.GetSource_FromAI(), from, dir * ThrowSpeed,
                ModContent.ProjectileType<HarpoonerHarpoon>(), damage, 2f, Main.myPlayer, ai0: 0f, ai1: NPC.whoAmI, ai2: -1f);
            SetState(HState.Throw, Param); // угол остаётся — ружьё смотрит туда же, пока отдача
        }

        // Гарпун в полёте или возвращается: стоит и выбирает верёвку
        private void UpdateUnarmed(Player target, bool targetValid)
        {
            NPC.velocity.X *= 0.85f;
            if (targetValid)
                NPC.direction = target.Center.X > NPC.Center.X ? 1 : -1;
            if (Server && (Timer > UnarmedMaxTicks || Timer > 20 && FindHarpoon() == null))
                Rearm();
        }

        // Летит к воткнутому гарпуну. Долетел, упёрся или верёвка пропала — отцепился и встал
        private void UpdateReel()
        {
            // Верёвка натянулась. Здесь, а не в OnHarpoonStuck: тот зовётся только на сервере
            if (Timer == 1f && Main.netMode != NetmodeID.Server)
                SoundEngine.PlaySound(SoundID.Item10 with { Pitch = -0.8f, Volume = 0.5f }, NPC.Center);
            Projectile harpoon = FindHarpoon();
            if (harpoon == null)
            {
                if (Server)
                    EndReel(null);
                return;
            }

            Vector2 to = harpoon.Center - NPC.Center;
            float dist = to.Length();
            NPC.direction = to.X >= 0f ? 1 : -1;
            float speed = Math.Min(ReelSpeed, 2f + Timer * 0.6f);
            NPC.velocity = to / Math.Max(dist, 1f) * Math.Min(speed, dist);

            if (Main.netMode != NetmodeID.Server && NPC.wet && Main.rand.NextBool(3))
            {
                Dust bubble = Dust.NewDustDirect(NPC.position, NPC.width, NPC.height, DustID.BreatheBubble);
                bubble.velocity = -NPC.velocity * 0.1f;
            }

            if (!Server)
                return;

            _reelStuck = Vector2.Distance(NPC.position, _reelLastPos) < 1f ? _reelStuck + 1 : 0;
            _reelLastPos = NPC.position;
            if (dist < 30f || _reelStuck > 6 || Timer > ReelMaxTicks)
                EndReel(harpoon);
        }

        private void EndReel(Projectile harpoon)
        {
            harpoon?.Kill();
            NPC.noGravity = false;
            NPC.velocity *= 0.3f;
            Cooldown = ThrowCooldown;
            SetState(HState.Dazed, LandDazeTicks);
        }

        // Тянет зацепленного игрока. Сам игрок двигается на своём клиенте (HarpoonHookPlayer);
        // здесь — решение: дотянул — тычок, набили урона — шатается, слишком долго — бросает
        private void UpdateHaul()
        {
            NPC.velocity.X *= 0.7f;
            Player victim = _haulPlayer >= 0 ? Main.player[_haulPlayer] : null;
            if (victim != null)
                NPC.direction = victim.Center.X > NPC.Center.X ? 1 : -1;

            if (Main.netMode != NetmodeID.Server && Timer % 12 == 1)
                SoundEngine.PlaySound(SoundID.Item10 with { Pitch = -0.7f, Volume = 0.35f }, NPC.Center);

            if (!Server)
                return;

            Projectile harpoon = FindHarpoon();
            if (victim == null || !victim.active || victim.dead || harpoon == null
                || (int)harpoon.ai[0] != HarpoonerHarpoon.StateHooked)
            {
                if (harpoon != null)
                    HarpoonerHarpoon.StartReturn(harpoon);
                SetState(HState.Unarmed);
                return;
            }

            if (_haulLife - NPC.life >= HaulBreakDamage)
            {
                // Набили урона, пока тянул: верёвка выскальзывает, его шатает
                HarpoonerHarpoon.StartReturn(harpoon);
                Cooldown = ThrowCooldown;
                SetState(HState.Dazed, HaulBreakDazeTicks);
                return;
            }

            if (Vector2.Distance(victim.Center, NPC.Center) < HaulStrikeRange)
            {
                // Дотянул: гарпун снова на ружье — и тычок им
                harpoon.Kill();
                SetState(HState.Strike, 1f);
                return;
            }

            if (Timer > HaulMaxTicks)
            {
                HarpoonerHarpoon.StartReturn(harpoon);
                SetState(HState.Unarmed);
            }
        }

        // Тычок ружьём с гарпуном: отвёл назад, выпад вперёд. Param = 1 — после подтяжки (без отвода)
        private void UpdateStrike()
        {
            bool fromHaul = Param > 0f;
            int windback = fromHaul ? 4 : StrikeWindbackTicks;
            if (Timer < windback)
            {
                NPC.velocity.X *= 0.7f;
                if (!fromHaul && Timer == 1 && Main.netMode != NetmodeID.Server)
                    SoundEngine.PlaySound(SoundID.Item1 with { Pitch = -0.5f, Volume = 0.5f }, NPC.Center);
            }
            else if (Timer < windback + 8)
            {
                NPC.velocity.X = NPC.direction * StrikeLunge;
                if (Timer == windback && Main.netMode != NetmodeID.Server)
                    SoundEngine.PlaySound(SoundID.Item7 with { Pitch = -0.4f }, NPC.Center);
            }
            else
            {
                NPC.velocity.X *= 0.8f;
            }

            if (Server && Timer >= windback + StrikeRecoverTicks)
            {
                Cooldown = ThrowCooldown;
                SetState(HState.Approach);
            }
        }

        // Timer у тычка идёт от 0; кадр отвода — пока не выпад
        private bool StrikeWindingBack => Timer < (Param > 0f ? 4 : StrikeWindbackTicks);

        // ---------- связь с гарпуном (сервер) ----------

        internal Projectile FindHarpoon()
        {
            int type = ModContent.ProjectileType<HarpoonerHarpoon>();
            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (p.type == type && (int)p.ai[1] == NPC.whoAmI)
                    return p;
            }
            return null;
        }

        internal void Rearm()
        {
            if (State is HState.Unarmed or HState.Throw)
            {
                Cooldown = ThrowCooldown;
                SetState(HState.Approach);
            }
        }

        internal void OnHarpoonStuck()
        {
            if (State is not (HState.Throw or HState.Unarmed))
                return;
            _reelLastPos = NPC.position;
            _reelStuck = 0;
            SetState(HState.Reel);
            NPC.velocity.Y = -2f; // отрывается от земли
        }

        internal void OnHarpoonHooked(int player)
        {
            if (State is not (HState.Throw or HState.Unarmed))
                return;
            _haulPlayer = player;
            _haulLife = NPC.life;
            SetState(HState.Haul);
        }

        // Игрок рывком вырвал гарпун: верёвка дёргает гарпунщика, его шатает
        internal void OnHarpoonYanked()
        {
            if (State != HState.Haul)
                return;
            NPC.velocity = new Vector2(NPC.direction * 3f, -3f); // рванули в сторону игрока
            Cooldown = ThrowCooldown;
            SetState(HState.Dazed, DashBreakDazeTicks);
        }

        // Оглушение молотом: гарпун (если не в руке) возвращается, сам шатается
        public bool TryEnterStun(int ticks)
        {
            Projectile harpoon = FindHarpoon();
            if (harpoon != null)
                HarpoonerHarpoon.StartReturn(harpoon);
            NPC.noGravity = false;
            SetState(HState.Dazed, ticks);
            return true;
        }

        // ---------- поза: точки тела, наклон, ружьё ----------

        private int CurrentFrame => Math.Clamp(NPC.frame.Y / Math.Max(1, NPC.frame.Height), 0, FrameCount - 1);

        // Точка тела в мире. local — мировые px от левого верхнего угла кадра 0, лицом вправо.
        // upperBody: в позах корпус сдвинут на столько же, на сколько плечо, — точка едет с ним
        // (шлем, клапан, баллон); ноги и сапоги стоят на месте
        internal Vector2 BodyPoint(Vector2 local, int frame = -1, Vector2? bottom = null, bool upperBody = true)
        {
            frame = frame < 0 ? CurrentFrame : Math.Clamp(frame, 0, FrameCount - 1);
            if (upperBody)
                local += Shoulders[frame] - Shoulders[0];
            local -= new Vector2(FrameW / 2f, FrameH);
            if (NPC.direction == -1)
                local.X = -local.X;
            local = local.RotatedBy(BodyTilt);
            return (bottom ?? NPC.Bottom + new Vector2(0f, NPC.gfxOffY)) + local;
        }

        // Плечо в мире для кадра (по умолчанию — текущего): ось, вокруг которой поворачивается ружьё
        internal Vector2 ShoulderWorld(int frame = -1, Vector2? bottom = null) => BodyPoint(Shoulders[0], frame, bottom);

        // Наклон всего тела от сапог, рад (+ по часовой). Только от состояния и таймера — плечо,
        // а с ним дуло и верёвка, у сервера и клиентов одни
        internal float BodyTilt => State switch
        {
            HState.Reel => MathHelper.Clamp(NPC.velocity.X * 0.05f, -0.4f, 0.4f),
            HState.Dazed => (float)Math.Sin(Timer * 0.4f) * 0.08f * Math.Max(0f, 1f - Timer / Math.Max(1f, Param)),
            // Тянет — откинулся назад и на каждом перехвате откидывается ещё
            HState.Haul => -NPC.direction * (0.05f + (Timer % 12 < 6 ? 0.035f : 0f)),
            HState.Strike => NPC.direction * (StrikeWindingBack ? -0.05f : 0.07f),
            _ => 0f
        };

        private float _gunFacing;   // показанный угол ствола относительно взгляда (+ вниз), догоняет цель

        // Куда должен смотреть ствол относительно взгляда. Прицел и отдача — по Param; на верёвке —
        // вдоль верёвки; иначе ружьё у пояса горизонтально (так оно и нарисовано — без лесенки от поворота)
        private float GunFacingTarget()
        {
            float facing;
            switch (State)
            {
                case HState.Windup:
                case HState.Throw:
                    return MathHelper.WrapAngle(NPC.direction == 1 ? Param : MathHelper.Pi - Param);
                case HState.Haul:
                case HState.Reel:
                case HState.Unarmed:
                    Projectile harpoon = FindHarpoon();
                    if (harpoon == null)
                    {
                        facing = 0f;
                        break;
                    }
                    float world = (harpoon.Center - ShoulderWorld()).ToRotation();
                    facing = NPC.direction == 1 ? world : MathHelper.Pi - world;
                    break;
                case HState.Dazed:
                    facing = 0.35f;
                    break;
                default:
                    facing = 0f;
                    break;
            }
            // Через спину не целится
            return MathHelper.Clamp(MathHelper.WrapAngle(facing), -1.4f, 1.2f);
        }

        // Ружьё не прыгает между позами: вскидывает к прицелу, ведёт за гарпуном, опускает после тычка.
        // На замере прицела и в отдаче — точно по Param: гарпун вылетает ровно из нарисованного дула
        private void UpdateGunFacing()
        {
            float rate = State switch
            {
                HState.Windup when Timer >= WindupTicks - LockTicks => 1f,
                HState.Windup => Timer > RaiseTicks ? 0.5f : 0.3f,
                HState.Throw => 1f,
                HState.Strike => 0.5f,
                _ => 0.2f
            };
            _gunFacing = MathHelper.Lerp(_gunFacing, GunFacingTarget(), rate);
        }

        // Куда смотрит ствол, мировой угол
        internal float GunAngle()
        {
            float facing = _gunFacing + RecoilKick;
            return NPC.direction == 1 ? facing : MathHelper.Pi - facing;
        }

        // Выстрел подбрасывает ствол, и он опускается обратно
        private float RecoilKick => State == HState.Throw
            ? -0.28f * (float)Math.Pow(Math.Max(0f, 1f - Timer / ThrowPoseTicks), 2)
            : 0f;

        // Смещение ружья вдоль ствола: взвод, отдача, отвод и выпад тычка, рывки, пока выбирает верёвку
        private float GunPush()
        {
            switch (State)
            {
                case HState.Windup:
                    return Timer < 7 ? -2.5f * (float)Math.Sin(Timer / 7f * MathHelper.Pi) : 0f;
                case HState.Throw:
                    return -5f * Math.Max(0f, 1f - Timer / ThrowPoseTicks);
                case HState.Strike:
                    return StrikeWindingBack ? -4f : 6f;
                case HState.Haul:
                    return Timer % 12 < 6 ? -2f : 0f;
                default:
                    return 0f;
            }
        }

        // Точка на ружье (px от плеча вдоль ствола, ствол вправо) в мире
        internal Vector2 GunPoint(Vector2 local, int frame = -1)
        {
            float angle = GunAngle();
            local.X += GunPush();
            if (NPC.direction == -1)
                local.Y = -local.Y;   // ружьё отражено по вертикали — «вниз» остаётся вниз
            return ShoulderWorld(frame) + local.RotatedBy(angle);
        }

        // Отсюда идёт верёвка
        internal Vector2 MuzzleWorld() => GunPoint(Muzzle);

        public override void FindFrame(int frameHeight)
        {
            int previous = CurrentFrame;
            float speed = Math.Abs(NPC.velocity.X);
            int frame;
            switch (State)
            {
                case HState.Windup:
                    frame = FrameWindup;
                    break;
                case HState.Throw:
                    frame = FrameThrow;
                    break;
                case HState.Haul:
                    frame = FrameHaul;
                    break;
                case HState.Strike:
                    frame = StrikeWindingBack ? FrameHaul : FrameStrike;
                    break;
                case HState.Dazed:
                    frame = FrameDazed;
                    break;
                case HState.Reel:
                    frame = FrameReel;
                    break;
                default:
                    if (!Grounded || speed < 0.1f)
                    {
                        frame = FrameIdle;
                        NPC.frameCounter = 0.0;
                        break;
                    }
                    NPC.frameCounter += 1.0 + speed * 0.5;
                    frame = FrameWalkFirst + (int)(NPC.frameCounter / 9.0) % WalkFrames;
                    break;
            }
            NPC.frame.Y = frame * frameHeight;

            if (frame != previous && !NPC.IsABestiaryIconDummy && Main.netMode != NetmodeID.Server)
                OnFrameChanged(frame);
        }
    }
}
