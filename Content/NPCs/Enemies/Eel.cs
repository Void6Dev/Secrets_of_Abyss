using System;
using Terraria;
using Terraria.ModLoader;
using Terraria.ID;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SoADev.Common.Graphics;
using SoADev.Common.Utils;
using SoADev.Content.Biomes;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Materials.MonsterDrops;

namespace SoADev.Content.NPCs.Enemies
{
    // Угорь. Пока его не потревожили, лежит кольцом с погашенными огнями. Проснувшись, кружит змейкой,
    // заходит за спину и ждёт чистой воды для рывка: за игроком должно быть место, иначе врежется.
    //   • Замах виден зарядом по телу; за AimLockTicks до рывка прицел заперт — тут и уходить.
    //   • Рывок в стену оглушает его самого, долгая разрядка без защиты.
    //   • Ниже половины здоровья бьёт дважды: второй замах короче, разрядка после него дольше.
    //   • Несколько угрей бросаются по одному, остальные отплывают и ждут очереди.
    // Хитбокс только на голове — тело рисуется мешем по следу головы.
    // Эффекты движения, заряда и разряда — Eel.Fx.cs
    internal partial class Eel : ModNPC, IStunReactive, IOwnHellfire
    {
        private enum EelState
        {
            Swim,
            Windup,
            Dash,
            Recover,
            Lurk
        }

        // Лист 192x48 на кадр, пиксели 2x2 (арт 96x24, как вся Террария). Состояния — свои кадры:
        // плавание (волна от головы к хвосту, хвост доигрывает взмах), замах (пасть раскрывается,
        // плавники и жабры топорщатся — последний кадр держится), рывок (плавники прижаты,
        // пасть открыта, хвост дрожит), разрядка (пасть обвисла, плавники опущены).
        // На кончике хвоста фонарь: заряд рождается в нём и бежит к голове.
        // Исходник — Docs/art_sources/Eel.aseprite (96x24, слои eel и glow, экспорт --scale 2), маска свечения — Eel_Glow.png
        private const int FrameCount = 20;
        private const int SwimFrames = 8;
        private const int WindupFirst = 8;
        private const int DashFirst = 12;
        private const int RecoverFirst = 16;
        private const int StateFrames = 4;
        private const int DashFrameTicks = 3;
        private const int RecoverFrameTicks = 9;
        private const int HitboxSize = 28;

        // Скорости — как в NPC.velocity: в воде игра двигает мобов вдвое медленнее
        private const float SwimSpeed = 6.5f;
        private const float FlankSpeedup = 1.35f;
        private const float SwimInertia = 20f;
        private const float OrbitRadius = 240f;
        private const float OrbitBreath = 35f;         // круг то шире, то уже
        private const float WaitRadius = 330f;         // ждёт, пока бьёт сородич
        private const float WeaveFrequency = 0.07f;
        private const float WeaveAngle = 0.55f;
        private const float WallLook = 56f;
        private const float KinDistance = 110f;

        // Засада
        private const float LurkRadius = 44f;          // меньше — тело не укладывается в кольцо
        private const float LurkSpeed = 1.8f;
        private const float LurkNear = 300f;
        private const float LurkFar = 640f;
        private const float WakeRange = 250f;
        private const float WakeStirRange = 430f;      // отсюда чует только того, кто движется или бьёт
        private const float WakeStirSpeed = 2.7f;
        private const int LurkMaxTicks = 900;
        private const int WakeTicks = 45;

        // Рывок
        private const float StrikeRange = 310f;
        private const float StrikeOvershoot = 70f;     // проносится мимо игрока
        private const float DashSpeedMin = 24f;
        private const float DashSpeedMax = 32f;
        private const float DashDrag = 0.98f;
        private const float DashReach = 11.4f;         // px пути в воде на единицу скорости за DashTicks
        private const float DashPace = 12f;            // px за тик в среднем — для упреждения
        private const float LeadLimit = 120f;
        private const int WindupTicks = 45;
        private const int ChainWindupTicks = 28;
        private const int AimLockTicks = 9;
        private const int DashTicks = 30;
        private const int RecoverTicks = 45;
        private const int ChainRecoverTicks = 65;
        private const int SlamTicks = 80;
        private const float SlamSpeed = 11f;           // скорость в стену, с которой глушит
        private const int CooldownTicks = 130;
        private const int FlankPatience = 80;          // столько ищет заход со спины
        private const int ClearPatience = 170;         // столько — место за игроком
        private const float ChainRange = 420f;
        private const float ChainLife = 0.5f;

        // Увёртка от удара
        private const float DodgeSpeed = 14f;
        private const int DodgeCooldown = 100;

        private const float UnreachableDepth = 190f;   // игрок на берегу — держится глубже
        private const int LandingTiles = 14;
        private const int DashDamageBonus = 14;
        private const float SpawnChanceInTideWater = 0.3f;
        private const float FlopDetectVelocityY = -3f;

        // Тело: точки позвоночника от центра головы к хвосту. Спрайт 192 px в масштабе 2x,
        // центр головы на 16 px от кончика морды
        private const int SpinePoints = 23;
        private const float SpineSpacing = 8f;
        private const float HeadCenterFrameX = 16f;
        private const float SpineResetDistance = 400f;
        private const float SpineMaxBend = 0.4f;     // рад между соседними отрезками
        private const float NeckTurn = 0.4f;         // рад за тик
        private const float NeckAimTurn = 0.12f;
        private const float LoopRoom = 90f;          // сколько места нужно петле разворота
        private const float NeckStunTurn = 0.02f;
        private const float FacingThreshold = 0.25f;
        private const float CoilAmplitude = 9f;
        private const float CoilWaves = 1.25f;
        private const float DashTrailWidth = 16f;
        private const int LightEveryNthPoint = 4;

        private static readonly Color GlowColor = new(110, 215, 255);
        private static readonly string[] GoreNames = ["EelHead", "EelBody", "EelTail"];
        private static Asset<Texture2D> glowTexture;

        private enum Strike
        {
            First,
            Second,
            Slammed     // врезался: разрядка длиннее, эффекты другие
        }

        // Состояние, таймер, сторона облёта и который это рывок — в NPC.ai, ваниль сама их синхронизирует
        private EelState State
        {
            get => (EelState)NPC.ai[0];
            set => NPC.ai[0] = (float)value;
        }

        private ref float Timer => ref NPC.ai[1];
        private ref float OrbitDirection => ref NPC.ai[2];

        private Strike Attack
        {
            get => (Strike)NPC.ai[3];
            set => NPC.ai[3] = (float)value;
        }

        private Vector2 aim;
        private bool woken;          // только сервер: в засаду ложится один раз
        private int dodgeCooldown;   // только сервер

        // Чисто клиентская косметика, по сети не ходит. Массив создаётся лениво:
        // ModNPC клонируется поверхностно, инициализатор поля разделил бы его между угрями
        private Vector2[] spine;
        private bool spineReady;
        private float neck;         // куда от головы уходит шея
        private int neckTicks;      // тактов с прошлой отрисовки
        private int bodyFacing = -1;
        private float lastFlopVelocityY;

        private int WindupLength => Attack == Strike.Second ? ChainWindupTicks : WindupTicks;
        private float WindupProgress => State == EelState.Windup ? 1f - Timer / WindupLength : 0f;
        private float DashStrength => State == EelState.Dash ? Timer / DashTicks : 0f;

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
            NPCID.Sets.NPCBestiaryDrawModifiers value = new()
            {
                Velocity = 1f
            };
            NPCID.Sets.NPCBestiaryDrawOffset.Add(Type, value);

            if (!Main.dedServ)
                glowTexture = ModContent.Request<Texture2D>(Texture + "_Glow");
        }

        public override void SetDefaults()
        {
            NPC.width = HitboxSize;
            NPC.height = HitboxSize;
            // Уровень до Короля Краба: контакт не выше, чем у самого босса (26)
            NPC.damage = 26;
            NPC.defense = 10;
            NPC.lifeMax = 200;
            NPC.HitSound = SoundID.NPCHit1;
            NPC.DeathSound = SoundID.NPCDeath1;
            NPC.value = 150f;
            NPC.knockBackResist = 0.8f;
            NPC.aiStyle = -1;
            NPC.noGravity = true;

            SpawnModBiomes = [ModContent.GetInstance<NobodysShoreBiome>().Type];
        }

        public override void Unload()
        {
            glowTexture = null;
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Ocean,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.Eel.Bestiary")
            ]);
        }

        public override void FindFrame(int frameHeight)
        {
            int frame;
            switch (State)
            {
                case EelState.Windup:
                    // Пасть раскрывается за первые ~80% замаха, дальше держится раскрытой
                    frame = WindupFirst + Math.Min(StateFrames - 1, (int)(WindupProgress * StateFrames * 1.25f));
                    break;
                case EelState.Dash:
                    NPC.frameCounter = (NPC.frameCounter + 1.0) % (StateFrames * DashFrameTicks);
                    frame = DashFirst + (int)(NPC.frameCounter / DashFrameTicks);
                    break;
                case EelState.Recover:
                    NPC.frameCounter = (NPC.frameCounter + 1.0) % (StateFrames * RecoverFrameTicks);
                    frame = RecoverFirst + (int)(NPC.frameCounter / RecoverFrameTicks);
                    break;
                default:
                    // Волна по телу бежит быстрее, когда угорь плывёт быстрее: в разгоне хвост бьёт чаще
                    double pace = State == EelState.Lurk ? 0.45 : 1.0 + NPC.velocity.Length() * 0.12;
                    NPC.frameCounter = (NPC.frameCounter + pace / 8.0) % SwimFrames;
                    frame = (int)NPC.frameCounter;
                    break;
            }
            NPC.frame.Y = frame * frameHeight;
        }

        public override float SpawnChance(NPCSpawnInfo spawnInfo)
        {
            // SpawnModBiomes влияет только на бестиарий, биом проверяем сами
            if (!spawnInfo.Player.InModBiome<NobodysShoreBiome>() || !spawnInfo.Water)
                return 0f;
            return SpawnChanceInTideWater;
        }

        public override void ModifyNPCLoot(NPCLoot npcLoot)
        {
            npcLoot.Add(ItemDropRule.Common(ModContent.ItemType<Ichthyofang>(), 2, 1, 3));
        }

        public override void OnHitPlayer(Player target, Player.HurtInfo hurtInfo)
        {
            target.AddBuff(BuffID.Electrified, 150);
            StartShockArc(target);
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            if (NPC.life > 0)
            {
                SpawnHurtFx(hit);
                return;
            }

            SpawnDeathFx();

            // Куски — голова, середина и хвост там, где их видно на изогнутом теле
            for (int i = 0; i < GoreNames.Length; i++)
            {
                Vector2 piecePosition = BodyPoint(i / (float)(GoreNames.Length - 1));
                Gore.NewGore(NPC.GetSource_Death(), piecePosition, NPC.velocity * 0.5f,
                    Mod.Find<ModGore>(GoreNames[i]).Type);
            }

            for (int i = 0; i < 14; i++)
            {
                Vector2 sparkPosition = BodyPoint(Main.rand.NextFloat());
                Dust spark = Dust.NewDustDirect(sparkPosition - new Vector2(4f), 8, 8, DustID.Electric,
                    2.5f * Main.rand.NextFloatDirection(), -2.5f, 0, default, 0.7f);
                spark.noGravity = true;
            }
        }

        public override void AI()
        {
            NPC.defense = State == EelState.Recover ? 0 : NPC.defDefense;

            if (!NPC.wet)
            {
                UpdateOutOfWater();
                return;
            }

            NPC.TargetClosest(faceTarget: false);
            Player target = Main.player[NPC.target];

            if (target.dead || !target.active)
            {
                // Цели нет — медленно уплывает и деспавнится
                NPC.EncourageDespawn(120);
                // Начатый рывок и разрядку доигрывает, замах бросает: иначе застыл бы в них с искрами
                switch (State)
                {
                    case EelState.Dash:
                        UpdateDash(target);
                        return;
                    case EelState.Recover:
                        UpdateRecover(target);
                        return;
                    case EelState.Windup:
                    case EelState.Lurk:
                        State = EelState.Swim;
                        Attack = Strike.First;
                        Timer = CooldownTicks;
                        NPC.netUpdate = true;
                        break;
                }
                Vector2 drift = SeaHunting.SteerClear(NPC, new Vector2(NPC.direction * SwimSpeed * 0.6f, 1.5f), WallLook);
                NPC.velocity = (NPC.velocity * (SwimInertia - 1f) + drift) / SwimInertia;
                return;
            }

            // Сторону облёта выбирает сервер, иначе клиенты кружили бы угря в разные стороны
            if (OrbitDirection == 0f && Main.netMode != NetmodeID.MultiplayerClient)
            {
                OrbitDirection = Main.rand.NextBool() ? 1f : -1f;
                NPC.netUpdate = true;
            }

            if (dodgeCooldown > 0)
                dodgeCooldown--;

            switch (State)
            {
                case EelState.Lurk:
                    UpdateLurk(target);
                    break;
                case EelState.Swim:
                    UpdateSwim(target);
                    break;
                case EelState.Windup:
                    UpdateWindup(target);
                    break;
                case EelState.Dash:
                    UpdateDash(target);
                    break;
                case EelState.Recover:
                    UpdateRecover(target);
                    break;
            }
        }

        // --- Засада ---

        // Лежит кольцом: голова медленно идёт по кругу, тело укладывается за ней само
        private void UpdateLurk(Player target)
        {
            Timer++;
            NPC.damage = NPC.defDamage;
            float side = OrbitDirection == 0f ? 1f : OrbitDirection;
            float speed = MathHelper.Lerp(NPC.velocity.Length(), LurkSpeed, 0.08f);
            NPC.velocity = NPC.velocity.SafeNormalize(Vector2.UnitX).RotatedBy(side * speed * 0.5f / LurkRadius) * speed;
            FaceTowards(NPC.Center + NPC.velocity);

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            if (NPC.justHit)
                Dodge(target);
            else if (!Stirred(target) && Timer < LurkMaxTicks)
                return;

            State = EelState.Swim;
            Timer = WakeTicks;
            NPC.netUpdate = true;
        }

        private bool Stirred(Player target)
        {
            float distance = NPC.Distance(target.Center);
            if (distance > WakeStirRange || !Sees(target))
                return false;
            return distance < WakeRange || target.itemAnimation > 0 || SeaHunting.Motion(target).Length() > WakeStirSpeed;
        }

        private bool TryLurk(Player target)
        {
            if (woken)
                return false;
            float distance = NPC.Distance(target.Center);
            if (distance > LurkFar)
                return false;

            // Застали врасплох или негде лечь — сразу охотится
            woken = true;
            float room = LurkRadius * 2f + NPC.width;
            Vector2 corner = NPC.Center - new Vector2(room / 2f);
            if (distance < LurkNear || NPC.justHit || Collision.SolidCollision(corner, (int)room, (int)room)
                || !Collision.WetCollision(corner, (int)room, 8))
                return false;

            State = EelState.Lurk;
            Timer = 0f;
            NPC.netUpdate = true;
            return true;
        }

        // --- Охота ---

        private void UpdateSwim(Player target)
        {
            NPC.damage = NPC.defDamage;
            bool reachable = CanReach(target);
            bool waiting = reachable && KinAttacks(target);

            // Ниже нуля — сколько уже ищет удобный заход; чужой рывок этот счёт не тратит
            Timer = waiting ? Math.Max(Timer - 1f, 0f) : Timer - 1f;
            bool behind = Behind(target);
            bool flanking = reachable && !waiting && Timer <= CooldownTicks / 3f && !behind;

            float radius = waiting ? WaitRadius : OrbitRadius + OrbitBreath * (float)Math.Sin((Main.GameUpdateCount + NPC.whoAmI * 91) * 0.017f);
            Vector2 center = target.Center;
            if (!reachable)
                center.Y += UnreachableDepth;
            OrbitAround(center, radius, flanking ? SwimSpeed * FlankSpeedup : SwimSpeed);
            FaceTowards(NPC.Center + NPC.velocity);

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            if (NPC.justHit && dodgeCooldown <= 0)
                Dodge(target);
            if (TryLurk(target) || Timer > 0f || !reachable || waiting)
                return;

            float distance = NPC.Distance(target.Center);
            if (distance > StrikeRange || !Sees(target))
                return;

            bool clear = SeaHunting.FreeRun(NPC.Center, NPC.DirectionTo(target.Center), distance + StrikeOvershoot, HitboxSize - 8)
                >= distance + StrikeOvershoot;
            float patience = -Timer;
            if (!clear && patience < ClearPatience || !behind && patience < FlankPatience)
                return;

            EnterWindup(Strike.First);
        }

        // Игрок стоит спиной
        private bool Behind(Player target) => (NPC.Center.X - target.Center.X) * target.direction < 0f;

        private bool Sees(Player target)
            => Collision.CanHitLine(NPC.position, NPC.width, NPC.height, target.position, target.width, target.height);

        // За тем, кто на берегу, прыгает, только если приземлится обратно в воду
        private bool CanReach(Player target)
        {
            if (target.wet)
                return true;
            float side = Math.Sign(target.Center.X - NPC.Center.X);
            return SeaHunting.WaterBelow(target.Center, LandingTiles)
                && SeaHunting.WaterBelow(target.Center + new Vector2(side * StrikeOvershoot, 0f), LandingTiles);
        }

        // Сородич уже замахнулся на того же игрока.
        private bool KinAttacks(Player target)
        {
            foreach (NPC other in Main.ActiveNPCs)
            {
                if (other.whoAmI != NPC.whoAmI && other.ModNPC is Eel { State: EelState.Windup or EelState.Dash } && other.target == target.whoAmI)
                    return true;
            }
            return false;
        }

        // Удар пришёлся в кружащего угря — отскакивает вбок и меняет сторону облёта
        private void Dodge(Player target)
        {
            dodgeCooldown = DodgeCooldown;
            OrbitDirection = OrbitDirection > 0f ? -1f : 1f;
            Vector2 radial = (NPC.Center - target.Center).SafeNormalize(Vector2.UnitX);
            Vector2 away = radial.RotatedBy(MathHelper.PiOver2 * OrbitDirection) + radial * 0.35f;
            NPC.velocity = SeaHunting.SteerClear(NPC, away.SafeNormalize(Vector2.UnitX) * DodgeSpeed, WallLook * 1.5f);
            NPC.netUpdate = true;
        }

        // --- Атака ---

        private void EnterWindup(Strike strike)
        {
            Attack = strike;
            State = EelState.Windup;
            aim = Vector2.Zero;
            Timer = WindupLength;
            NPC.netUpdate = true;
        }

        // Телеграф: отплывает назад, сворачиваясь в S, по телу от хвоста к голове бежит заряд
        private void UpdateWindup(Player target)
        {
            Timer--;
            NPC.damage = NPC.defDamage;

            Vector2 away = (NPC.Center - target.Center).SafeNormalize(Vector2.UnitX);
            if (away.Y < 0f && HeadOutOfWater())
                away.Y = 0.5f;
            NPC.velocity = (NPC.velocity * 9f + away * 2f) / 10f;
            FaceTowards(target.Center);

            if (Timer > AimLockTicks || aim == Vector2.Zero)
                aim = SeaHunting.Lead(target, NPC.Distance(target.Center) / DashPace, LeadLimit);
            if (Timer > 0f)
                return;

            State = EelState.Dash;
            Timer = DashTicks;
            // Скорость — по расстоянию: рывок всегда проносится чуть дальше цели
            Vector2 toAim = aim - NPC.Center;
            // (в воздухе ход вдвое длиннее, поэтому за тем, кто не в воде, — самый слабый)
            float speed = target.wet ? MathHelper.Clamp((toAim.Length() + StrikeOvershoot) / DashReach, DashSpeedMin, DashSpeedMax) : DashSpeedMin;
            NPC.velocity = toAim.SafeNormalize(Vector2.UnitX) * speed;
            NPC.damage = NPC.defDamage + DashDamageBonus;
            NPC.netUpdate = true;
        }

        // Скорость не перезаписываем — рывок плавно затухает, нокбэк и тайлы работают честно
        private void UpdateDash(Player target)
        {
            Timer--;
            if (HitWall())
            {
                Slam();
                return;
            }

            NPC.velocity *= DashDrag;
            FaceTowards(NPC.Center + NPC.velocity);
            SpawnDashSpark();
            if (Timer > 0f)
                return;

            if (WantsSecond(target))
                EnterWindup(Strike.Second);
            else
                EnterRecover(Attack == Strike.Second ? ChainRecoverTicks : RecoverTicks);
        }

        private bool WantsSecond(Player target)
        {
            return Attack == Strike.First && NPC.life < NPC.lifeMax * ChainLife && NPC.wet && target.active && !target.dead
                && NPC.Distance(target.Center) < ChainRange && CanReach(target) && Sees(target);
        }

        // Врезался головой, а не проскользил вдоль: важна скорость именно в стену
        private bool HitWall()
            => NPC.collideX && Math.Abs(NPC.oldVelocity.X) > SlamSpeed || NPC.collideY && Math.Abs(NPC.oldVelocity.Y) > SlamSpeed;

        private void Slam()
        {
            Vector2 into = NPC.oldVelocity;
            NPC.velocity = new Vector2(NPC.collideX ? -into.X : into.X, NPC.collideY ? -into.Y : into.Y) * 0.25f;
            Attack = Strike.Slammed;
            EnterRecover(SlamTicks);
            NPC.netUpdate = true;
        }

        // Разряжен: защита 0 (см. начало AI), свечение гаснет, дрейфует по инерции
        private void UpdateRecover(Player target)
        {
            Timer--;
            NPC.damage = Attack == Strike.Slammed ? 0 : NPC.defDamage;
            NPC.velocity *= 0.92f;

            if (Timer > 0f)
                return;

            State = EelState.Swim;
            Attack = Strike.First;
            Timer = CooldownTicks;
            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                OrbitDirection = SideToBack(target);
                NPC.netUpdate = true;
            }
        }

        // Кружит туда, откуда ближе к спине игрока; изредка — наоборот
        private float SideToBack(Player target)
        {
            Vector2 now = NPC.Center - target.Center;
            Vector2 back = new(-target.direction, 0f);
            float side = now.X * back.Y - now.Y * back.X >= 0f ? 1f : -1f;
            return Main.rand.NextBool(5) ? -side : side;
        }

        // Оглушение молотом — поза разрядки: свечение гаснет, дрейфует, защиты нет
        public bool TryEnterStun(int ticks)
        {
            Attack = Strike.First;
            EnterRecover(ticks);
            NPC.netUpdate = true;
            return true;
        }

        private void EnterRecover(int ticks)
        {
            State = EelState.Recover;
            Timer = ticks;
        }

        private void UpdateOutOfWater()
        {
            // Рывок продолжается и вне воды: выпрыгивает по дуге и падает обратно
            if (State == EelState.Dash && Timer > 0f)
            {
                Timer--;
                if (HitWall())
                {
                    Slam();
                    return;
                }
                NPC.velocity.Y += 0.25f;
                FaceTowards(NPC.Center + NPC.velocity);
                SpawnDashSpark();

                if (Timer <= 0f)
                    EnterRecover(RecoverTicks);
                return;
            }

            // Врезался в берег — сперва лежит оглушённый
            if (State == EelState.Recover && Attack == Strike.Slammed && Timer > 0f)
            {
                Timer--;
                NPC.damage = 0;
                NPC.velocity.X *= 0.95f;
                NPC.velocity.Y = Math.Min(NPC.velocity.Y + 0.3f, 10f);
                return;
            }

            // Иначе бьётся на суше, как рыба, и прыжками пробирается к ближайшей воде
            State = EelState.Swim;
            Attack = Strike.First;
            NPC.damage = NPC.defDamage;
            NPC.velocity.Y = Math.Min(NPC.velocity.Y + 0.3f, 10f);

            // Прыжок пришёл от сервера пакетом — клиент узнаёт его по резкой смене скорости
            if (Main.netMode == NetmodeID.MultiplayerClient && lastFlopVelocityY >= 0f && NPC.velocity.Y < FlopDetectVelocityY)
                PlayFlopEffects();

            // Случайный прыжок решает только сервер, клиенты получают его через netUpdate
            bool grounded = NPC.velocity.Y == 0f || NPC.collideY;
            if (grounded && Main.netMode != NetmodeID.MultiplayerClient)
            {
                NPC.velocity.Y = Main.rand.NextFloat(-6.5f, -3.5f);
                int side = SeaHunting.WaterSide(NPC.Center, 40);
                NPC.velocity.X = side == 0 ? Main.rand.NextFloat(2f, 5f) * (Main.rand.NextBool() ? 1 : -1) : side * Main.rand.NextFloat(3.5f, 5.5f);
                FaceTowards(NPC.Center + NPC.velocity);
                NPC.netUpdate = true;
                PlayFlopEffects();
            }

            lastFlopVelocityY = NPC.velocity.Y;
        }

        // Облёт по кругу: касательная плюс поправка к радиусу, поверх — змеиное виляние.
        // Издалека поправка перевешивает, и угорь подходит по спирали
        private void OrbitAround(Vector2 center, float radius, float speed)
        {
            Vector2 fromCenter = NPC.Center - center;
            Vector2 radial = fromCenter.SafeNormalize(Vector2.UnitX);
            Vector2 tangent = radial.RotatedBy(MathHelper.PiOver2 * OrbitDirection);
            float radialError = (fromCenter.Length() - radius) / radius;

            Vector2 direction = (tangent - radial * MathHelper.Clamp(radialError * 2f, -1f, 3f)).SafeNormalize(tangent) + AwayFromKin();
            float weave = (float)Math.Sin((Main.GameUpdateCount + NPC.whoAmI * 37) * WeaveFrequency) * WeaveAngle;
            Vector2 desired = direction.SafeNormalize(tangent).RotatedBy(weave) * speed;

            // Обычным плаванием из воды не выталкиваемся: у поверхности прижимаемся вниз
            if (desired.Y < 0f && HeadOutOfWater())
                desired.Y = 1f;
            desired = SeaHunting.SteerClear(NPC, desired, WallLook);

            NPC.velocity = (NPC.velocity * (SwimInertia - 1f) + desired) / SwimInertia;
        }

        // Угри не слипаются в один клубок
        private Vector2 AwayFromKin()
        {
            Vector2 push = Vector2.Zero;
            foreach (NPC other in Main.ActiveNPCs)
            {
                float distance = NPC.Distance(other.Center);
                if (other.whoAmI != NPC.whoAmI && other.type == Type && distance < KinDistance)
                    push += (NPC.Center - other.Center).SafeNormalize(Vector2.UnitY) * (1f - distance / KinDistance);
            }
            return push;
        }

        private void SpawnDashSpark()
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            Dust trail = Dust.NewDustDirect(NPC.position, NPC.width, NPC.height, DustID.Electric);
            trail.velocity = NPC.velocity * 0.2f;
            trail.scale = 0.9f;
            trail.noGravity = true;
        }

        private void PlayFlopEffects()
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            SoundEngine.PlaySound(SoundID.NPCHit1 with { Volume = 0.3f, Pitch = 0.6f }, NPC.Center);
            for (int i = 0; i < 4; i++)
            {
                Dust splash = Dust.NewDustDirect(NPC.position, NPC.width, NPC.height, DustID.Water);
                splash.velocity = new Vector2(Main.rand.NextFloatDirection() * 2f, -Main.rand.NextFloat(1f, 3f));
            }
        }

        private bool HeadOutOfWater()
        {
            return !Collision.WetCollision(NPC.position - new Vector2(0f, 16f), NPC.width, 8);
        }

        private void FaceTowards(Vector2 point)
        {
            NPC.direction = point.X >= NPC.Center.X ? 1 : -1;
            NPC.spriteDirection = NPC.direction;
        }

        public override void PostAI()
        {
            if (Main.dedServ)
                return;

            UpdateFx();
            neckTicks = Math.Min(neckTicks + 1, 10);
            if (!spineReady)
                return;

            for (int i = 0; i < SpinePoints; i += LightEveryNthPoint)
                Lighting.AddLight(spine[i], GlowColor.ToVector3() * (GlowIntensity(i / (float)(SpinePoints - 1)) * 0.75f));
        }

        // --- Тело ---

        // Точка на теле: 0 — голова, 1 — кончик хвоста. До первой отрисовки тела нет — берём центр
        private Vector2 BodyPoint(float progress)
        {
            if (!spineReady)
                return NPC.Center;
            return spine[(int)Math.Round(MathHelper.Clamp(progress, 0f, 1f) * (SpinePoints - 1))];
        }

        // Тело тянется за головой как верёвка постоянной длины. Считается в отрисовке, а не в AI:
        // к этому моменту голова уже сдвинута на скорость тика, и тело не отстаёт от хитбокса
        private void UpdateSpine()
        {
            spine ??= new Vector2[SpinePoints];

            if (!spineReady || Vector2.Distance(spine[0], NPC.Center) > SpineResetDistance)
            {
                Vector2 tailward = new(-(NPC.direction == 0 ? 1 : NPC.direction), 0f);
                for (int i = 0; i < SpinePoints; i++)
                    spine[i] = NPC.Center + tailward * (SpineSpacing * i);
                neck = tailward.ToRotation();
                spineReady = true;
            }

            spine[0] = NPC.Center;
            TurnNeck();
            LimitBend();

            // Сторона, куда смотрит спрайт, меняется с запасом, чтобы на вертикали тело не мигало
            Vector2 headDirection = (spine[0] - spine[1]).SafeNormalize(Vector2.Zero);
            if (headDirection.X > FacingThreshold)
                bodyFacing = 1;
            else if (headDirection.X < -FacingThreshold)
                bodyFacing = -1;
        }

        // Шея поворачивает не быстрее NeckTurn за тик. На замахе она разворачивает голову к цели:
        // видно, куда ударит, и рывок не уходит хвостом вперёд. Оглушённый держит шею, как врезался.
        // Такты копит PostAI: отрисовка идёт и на паузе
        private void TurnNeck()
        {
            Vector2 trail = spine[1] - spine[0];
            float goal = trail.LengthSquared() > 1f ? trail.ToRotation() : neck;
            float rate = NeckTurn;
            if (State == EelState.Windup)
            {
                Vector2 look = aim != Vector2.Zero ? aim : Main.player[NPC.target].Center;
                goal = (spine[0] - look).ToRotation();
                rate = NeckAimTurn;
                // У поверхности разворачивается низом, у дна — верхом: иначе петля тела висит над водой или в грунте
                float side = (float)Math.Sin(neck + MathHelper.WrapAngle(goal - neck) / 2f);
                bool roomAbove = Collision.WetCollision(spine[0] - new Vector2(24f, LoopRoom), 48, 8);
                bool roomBelow = !Collision.SolidCollision(spine[0] - new Vector2(24f, 0f), 48, (int)LoopRoom);
                if (side < -0.3f && !roomAbove && roomBelow)
                    goal = MathHelper.PiOver2;
                else if (side > 0.3f && !roomBelow && roomAbove)
                    goal = -MathHelper.PiOver2;
            }
            else if (State == EelState.Recover && Attack == Strike.Slammed)
                rate = NeckStunTurn;
            neck = Utils.AngleTowards(neck, goal, rate * neckTicks);
            neckTicks = 0;
        }

        // Каждый отрезок держится направления предыдущего, ближнего к голове: тело заворачивает
        // дугой вслед за шеей, а не складывается веером, когда голова толкает его назад
        private void LimitBend()
        {
            float previous = neck;
            for (int i = 1; i < SpinePoints; i++)
            {
                float angle = (spine[i] - spine[i - 1]).ToRotation();
                if (i > 1)
                    previous += MathHelper.Clamp(MathHelper.WrapAngle(angle - previous), -SpineMaxBend, SpineMaxBend);
                spine[i] = spine[i - 1] + previous.ToRotationVector2() * SpineSpacing;
            }
        }

        // Яркость пятен: 0 — голова, 1 — хвост. В засаде тлеет один фонарь на хвосте, и пробуждение
        // бежит от него к голове. Дальше — спокойное мерцание, волна заряда
        // от хвоста к голове на замахе, полный накал в рывке, почти ноль после разряда
        private float GlowIntensity(float progress)
        {
            float time = Main.GlobalTimeWrappedHourly;
            switch (State)
            {
                case EelState.Windup:
                    float front = 1f - WindupProgress;
                    float wave = (float)Math.Exp(-(progress - front) * (progress - front) / 0.01f);
                    return 0.5f + WindupProgress * 0.5f + wave;
                case EelState.Dash:
                    return 1.1f;
                case EelState.Recover:
                    return 0.08f + 0.12f * Math.Max(0f, (float)Math.Sin(time * 40f + progress * 9f));
                default:
                    float calm = 0.65f + 0.2f * (float)Math.Sin(time * 2.5f + progress * 8f);
                    float lamp = progress > 0.9f ? 0.55f + 0.25f * (float)Math.Sin(time * 1.3f) : 0.07f;
                    return MathHelper.Lerp(lamp, calm, MathHelper.Clamp(fxAlert * 2f - (1f - progress), 0f, 1f));
            }
        }

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            Texture2D texture = TextureAssets.Npc[Type].Value;

            // В бестиарии — обычный кадр: позвоночника у иконки нет, и её батч не мировой
            if (NPC.IsABestiaryIconDummy)
            {
                SpriteEffects effects = NPC.spriteDirection == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
                spriteBatch.Draw(texture, NPC.Center - screenPos, NPC.frame, drawColor, 0f,
                    NPC.frame.Size() / 2f, NPC.scale, effects, 0f);
                spriteBatch.Draw(glowTexture.Value, NPC.Center - screenPos, NPC.frame, SoAVfx.Additive(Color.White * 0.6f), 0f,
                    NPC.frame.Size() / 2f, NPC.scale, effects, 0f);
                return false;
            }

            UpdateSpine();

            // Перед позвоночником — кончик морды, он на HeadCenterFrameX впереди центра головы
            Span<Vector2> points = stackalloc Vector2[SpinePoints + 1];
            Span<float> frameX = stackalloc float[SpinePoints + 1];
            Span<float> offsets = stackalloc float[SpinePoints + 1];
            float[] glow = new float[SpinePoints + 1];

            Vector2 headDirection = (spine[0] - spine[1]).SafeNormalize(new Vector2(bodyFacing, 0f));
            points[0] = spine[0] + headDirection * HeadCenterFrameX;
            frameX[0] = 0f;
            float coil = WindupProgress;
            for (int i = 0; i <= SpinePoints; i++)
            {
                if (i > 0)
                {
                    points[i] = spine[i - 1];
                    frameX[i] = Math.Min(HeadCenterFrameX + (i - 1) * SpineSpacing, NPC.frame.Width);
                }

                float progress = frameX[i] / NPC.frame.Width;
                offsets[i] = CoilAmplitude * coil * (float)Math.Sin(progress * MathHelper.TwoPi * CoilWaves) * progress;
                glow[i] = GlowIntensity(progress);
            }

            Vector2[] lightPoints = points.ToArray();
            bool flip = bodyFacing == 1;

            SoAVfx.BeginPixelImmediate(spriteBatch);

            DrawDashChannel();
            float dash = DashStrength;
            if (dash > 0f)
            {
                SoATrail.Draw(points,
                    progress => DashTrailWidth * (1f - progress),
                    progress => GlowColor * (dash * (1f - progress)),
                    TrailStyle.Tide);
            }

            SpriteSpine.Draw(texture, NPC.frame, points, frameX, offsets, flip, i =>
            {
                Color light = Lighting.GetColor(lightPoints[i].ToTileCoordinates());
                return NPC.GetAlpha(NPC.GetNPCColorTintedByBuffs(light));
            });

            // Маска хранит свои цвета: орган голубой, глаз красный — тонировать не нужно
            SpriteSpine.Draw(glowTexture.Value, NPC.frame, points, frameX, offsets, flip,
                i => SoAVfx.Additive(Color.White * MathHelper.Clamp(glow[i], 0f, 1f)));

            SoAVfx.EndPixelBatch(spriteBatch);

            DrawArcs(spriteBatch);

            // Ореол у головы нарастает к концу замаха — последнее предупреждение перед рывком
            if (coil > 0f)
            {
                Texture2D halo = SoAVfx.SoftGlow;
                float size = 70f * coil;
                Main.EntitySpriteDraw(halo, points[0] - screenPos, null, SoAVfx.Additive(GlowColor * (0.55f * coil)), 0f,
                    halo.Size() / 2f, size / halo.Width, SpriteEffects.None, 0);
            }

            return false;
        }
    }
}
