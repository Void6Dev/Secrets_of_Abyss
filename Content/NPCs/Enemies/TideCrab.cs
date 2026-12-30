using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using SoADev.Common.Utils;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameContent.Bestiary;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Content.Biomes;
using SoADev.Content.Buffs;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.NPCs.Enemies
{
    // Приливный краб: ритм «защита — выпад — открыт».
    // Бегает боком перебежками; вблизи приседает в стойку: панцирь светлеет, удары звенят
    // и проходят на четверть. Из стойки — привстаёт (телеграф) и бросается боком с щелчком,
    // после выпада шатается без защиты — это окно. Раз за жизнь, когда ранен, зарывается
    // в грунт, бежит под землёй (виден только след) и выскакивает у игрока за спиной.
    // Стойка держит только удары спереди — в поднятую клешню; со спины бьётся в полную.
    // Кто долбит клешню вплотную — получает контрщелчок: миг блика, короткий рывок вперёд.
    // Игрок на уступе или в прыжке рядом (иногда и просто издали) — краб приседает
    // и прыгает на него по дуге с упреждением; после приземления открыт.
    // Спрайт рисуется руками в Aseprite: вид сбоку, смотрит вправо, клешня — толстый конус
    // без запястья. Кадр 0 и клешни поз 5–8 — ручные; остальные кадры собраны из них
    // (ноги кадра 0 двигаются парами как целые спрайты). Старый генератор v3 —
    // Docs/art_refs/tidecrab/make_tidecrab.py. Наросты и глаза светятся (TideCrab_Glow)
    internal class TideCrab : ModNPC, IStunReactive, IDrawsOwnBody, IHidesBody
    {
        private enum CrabState
        {
            Wander,
            Approach,
            Guard,
            Windup,
            Lunge,
            Recover,
            Burrow,
            Emerge,
            Counter,
            Crouch,
            Leap
        }

        // Кадры листа: 0 стоит, 1–4 ход, 5 стойка, 6 замах, 7 выпад (клешня раскрыта),
        // 8 щелчок, 9 оглушён, 10 присел перед прыжком, 11 в прыжке, 12 моргнул (стоя).
        // Ход: 1 и 3 — пара ног ставится (панцирь на пиксель ниже), 2 и 4 — другая пара поднята
        public const int FrameCount = 13;
        private const int FrameIdle = 0;
        private const int FrameWalkFirst = 1;
        private const int WalkFrames = 4;
        private const int FrameGuard = 5;
        private const int FrameWindup = 6;
        private const int FrameLungeOpen = 7;
        private const int FrameSnap = 8;
        private const int FrameDazed = 9;
        private const int FrameCrouch = 10;
        private const int FrameLeap = 11;
        private const int FrameBlink = 12;
        private const int BlinkPeriod = 200;
        private const int BlinkTicks = 6;

        // На сколько px клешня в кадре ниже, чем в кадре 0 (для того, что держится в клешне)
        public static readonly int[] ClawDropPx = { 0, 2, 0, 2, 0, 0, 0, 0, 0, 2, 2, 0, 0 };

        // Кадр 68x44: тело с клешнёй в покое — левее центра, справа запас под выдвинутую
        // клешню. Хитбокс садится на краба, а не на пустоту перед ним
        private const float BodyCenterFrameX = 30f;

        // Ходьба
        private const float WanderSpeed = 1.1f;
        private const float ScuttleSpeed = 2.7f;
        private const float Accel = 0.18f;
        private const int DartTicks = 30;            // перебежка: 30 тиков бег, 12 — замер
        private const int DartPause = 12;
        private const float HopVelocity = -5.5f;

        // Бой
        private const float NoticeRange = 480f;
        private const float GuardRange = 120f;
        private const int GuardMinTicks = 40;
        private const int GuardMaxTicks = 75;
        private const float GuardDamageMultiplier = 0.25f;
        private const int WindupTicks = 14;
        private const int LungeTicks = 22;
        private const float LungeSpeed = 8.5f;
        private const float LungeHop = -3.5f;
        private const int LungeDamageBonus = 10;
        private const int RecoverTicks = 45;
        private const int ContactDamage = 16;

        // Зарывание
        private const float BurrowLifeFraction = 0.35f;
        private const int SinkTicks = 20;
        private const float BurrowSpeed = 7f;
        private const int BurrowMaxTicks = 180;
        private const float EmergeBehind = 56f;       // на сколько px за спиной игрока вылезает
        private const float EmergeVelocity = -7.5f;
        private const int EmergeTicks = 24;
        private const int EmergeDamageBonus = 8;
        private const int RiseTicks = 5;              // на вылете тело ещё выходит из грунта

        // Контрщелчок из стойки
        private const float CounterReach = 110f;      // дальше — бьют издалека, отвечать нечем
        private const int CounterTellTicks = 6;
        private const int CounterTicks = 18;
        private const float CounterSpeed = 6.5f;
        private const int CounterDamageBonus = 8;
        private const int CounterCooldownTicks = 90;
        private const int GuardAfterCounter = 30;

        // Прыжок
        private const float LedgeHeight = 40f;        // игрок выше настолько — «на уступе»
        private const float LeapMinRange = 48f;
        private const float LeapMaxRange = 300f;
        private const int CrouchTicks = 18;
        private const float LeapGravity = 0.3f;       // ванильная гравитация NPC
        private const float LeapMaxSpeedX = 8.5f;
        private const int LeapMaxTicks = 90;
        private const int LeapDamageBonus = 12;
        private const int LandOpenTicks = 30;
        private const int LeapCooldownMin = 150;
        private const int LeapCooldownMax = 240;

        private static Asset<Texture2D> glowTexture;

        private static readonly Color GuardGlint = new(200, 220, 255);

        // NPC.ai синхронизирует ваниль
        private CrabState State
        {
            get => (CrabState)NPC.ai[0];
            set => NPC.ai[0] = (float)value;
        }

        private ref float Timer => ref NPC.ai[1];
        private ref float Duration => ref NPC.ai[2];    // длительность стойки / брожения, решает сервер; < 0 — отрезок отдыха
        private ref float BurrowUsed => ref NPC.ai[3];

        // Перезарядки решает только сервер — синхронизировать не нужно
        private int counterCooldown;
        private int leapCooldown = LeapCooldownMin;

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = FrameCount;
            if (!Main.dedServ)
                glowTexture = ModContent.Request<Texture2D>(Texture + "_Glow");
        }

        public override void Unload()
        {
            glowTexture = null;
        }

        // Маска свечения листа: наросты и глаза (общая с вором ключа)
        public static void DrawGlow(SpriteBatch spriteBatch, NPC npc, Vector2 at, float rotation, Vector2 origin,
            Vector2 scale, SpriteEffects flip, float strength = 1f)
        {
            if (glowTexture == null)
                return;
            float pulse = 0.7f + 0.15f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * 2.4f + npc.whoAmI);
            spriteBatch.Draw(glowTexture.Value, at, npc.frame, SoAVfx.Additive(Color.White * (pulse * strength)),
                rotation, origin, scale, flip, 0f);
        }

        public override void SetDefaults()
        {
            NPC.width = 44;
            NPC.height = 26;
            NPC.damage = ContactDamage;
            NPC.defense = 8;
            NPC.lifeMax = 55;
            NPC.HitSound = CrabSounds.KingHit with { Pitch = 0.55f, Volume = 0.4f };   // хитин, а не металл
            NPC.DeathSound = SoundID.NPCDeath1;
            NPC.value = 40f;
            NPC.knockBackResist = 0.5f;
            NPC.aiStyle = -1;

            SpawnModBiomes = [ModContent.GetInstance<NobodysShoreBiome>().Type];
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Ocean,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.TideCrab.Bestiary")
            ]);
        }

        public override float SpawnChance(NPCSpawnInfo spawnInfo)
        {
            // Только суша Ничьего берега
            if (!spawnInfo.Player.InModBiome<NobodysShoreBiome>() || spawnInfo.Water)
                return 0f;
            return 0.3f;
        }

        private bool Server => Main.netMode != NetmodeID.MultiplayerClient;

        private bool Grounded => NPC.velocity.Y == 0f || NPC.collideY && NPC.oldVelocity.Y > 0f;

        private CrabState _heardState;     // состояние прошлого тика: звук «заметил» на каждом клиенте
        private bool _entered;             // первый тик состояния на этой машине: удар ставит его до ИИ, и Timer == 1 клиент не видит
        private float _groundY;            // поверхность, из-под которой вылезает
        private Vector2 _tremble;          // дрожь поз: новая на тик, а не на кадр рисования

        private void SetState(CrabState state, float duration = 0f)
        {
            State = state;
            Timer = 0f;
            Duration = duration;
            NPC.netUpdate = true;
        }

        public override void AI()
        {
            NPC.TargetClosest(faceTarget: false);
            Player target = Main.player[NPC.target];
            bool targetValid = target.active && !target.dead;

            NPC.defense = State == CrabState.Recover ? 0 : NPC.defDefense;
            // От defDamage, а не константой: в нём уже масштаб Expert/Master
            NPC.damage = State switch
            {
                CrabState.Lunge => NPC.defDamage * (ContactDamage + LungeDamageBonus) / ContactDamage,
                CrabState.Emerge => NPC.defDamage * (ContactDamage + EmergeDamageBonus) / ContactDamage,
                CrabState.Counter => NPC.defDamage * (ContactDamage + CounterDamageBonus) / ContactDamage,
                CrabState.Leap => NPC.defDamage * (ContactDamage + LeapDamageBonus) / ContactDamage,
                CrabState.Burrow => 0,
                _ => NPC.defDamage
            };
            NPC.knockBackResist = State is CrabState.Guard or CrabState.Windup or CrabState.Lunge
                or CrabState.Counter or CrabState.Crouch or CrabState.Leap ? 0f : 0.5f;

            Timer++;
            _tremble = Main.rand.NextVector2Circular(1f, 1f);
            _entered = _heardState != State;
            if (_heardState != State)
            {
                // Заметил игрока — щёлкнул клешнёй
                if (_heardState == CrabState.Wander && State == CrabState.Approach)
                    SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Volume = 0.35f, Pitch = 0.75f }, NPC.Center);
                _heardState = State;
            }
            if (counterCooldown > 0)
                counterCooldown--;
            if (leapCooldown > 0)
                leapCooldown--;

            // Наросты чуть светят сами — краба видно в тёмном берегу
            if (Main.netMode != NetmodeID.Server && State != CrabState.Burrow)
                Lighting.AddLight(NPC.Center, 0.05f, 0.16f, 0.18f);

            // Ранен — один раз за жизнь уходит под землю
            if (Server && BurrowUsed == 0f && targetValid && NPC.life < NPC.lifeMax * BurrowLifeFraction
                && Grounded && State is CrabState.Approach or CrabState.Guard or CrabState.Recover)
            {
                BurrowUsed = 1f;
                SetState(CrabState.Burrow);
            }

            switch (State)
            {
                case CrabState.Wander:
                    UpdateWander(target, targetValid);
                    break;
                case CrabState.Approach:
                    UpdateApproach(target, targetValid);
                    break;
                case CrabState.Guard:
                    UpdateGuard(target, targetValid);
                    break;
                case CrabState.Windup:
                    UpdateWindup(target);
                    break;
                case CrabState.Lunge:
                    UpdateLunge();
                    break;
                case CrabState.Recover:
                    UpdateRecover(target, targetValid);
                    break;
                case CrabState.Burrow:
                    UpdateBurrow(target, targetValid);
                    break;
                case CrabState.Emerge:
                    UpdateEmerge();
                    break;
                case CrabState.Counter:
                    UpdateCounter();
                    break;
                case CrabState.Crouch:
                    UpdateCrouch(target, targetValid);
                    break;
                case CrabState.Leap:
                    UpdateLeap();
                    break;
            }

            if (State is not (CrabState.Burrow or CrabState.Lunge or CrabState.Leap or CrabState.Counter))
                Collision.StepUp(ref NPC.position, ref NPC.velocity, NPC.width, NPC.height, ref NPC.stepSpeed, ref NPC.gfxOffY);

            NPC.spriteDirection = NPC.direction;
        }

        private bool Sees(Player target, float range)
        {
            return Vector2.Distance(NPC.Center, target.Center) < range
                && Collision.CanHitLine(NPC.position, NPC.width, NPC.height, target.position, target.width, target.height);
        }

        private void Run(float speed)
        {
            NPC.velocity.X = MathHelper.Clamp(NPC.velocity.X + Math.Sign(speed - NPC.velocity.X) * Accel,
                -Math.Abs(speed), Math.Abs(speed));
            if (Math.Abs(NPC.velocity.X - speed) < Accel)
                NPC.velocity.X = speed;
        }

        // Бродит по берегу: бег в одну сторону, пауза, разворот у стены и обрыва
        private void UpdateWander(Player target, bool targetValid)
        {
            if (targetValid && Sees(target, NoticeRange))
            {
                if (Server)
                    SetState(CrabState.Approach);
                return;
            }

            if (!targetValid)
                NPC.EncourageDespawn(300);

            if (Server && Timer >= Math.Abs(Duration))
            {
                // Следующий отрезок: направление, длина и отдых — случайные, решает сервер
                NPC.direction = Main.rand.NextBool() ? 1 : -1;
                int length = Main.rand.Next(60, 180);
                SetState(CrabState.Wander, Main.rand.NextBool(3) ? -length : length);
                return;
            }

            bool resting = Duration < 0f;
            Run(resting ? 0f : NPC.direction * WanderSpeed);

            if (Grounded && (NPC.collideX || !GroundAhead()))
            {
                NPC.direction *= -1;
                NPC.velocity.X = 0f;
            }
        }

        // Перебежками к игроку; у стены — подскок
        private void UpdateApproach(Player target, bool targetValid)
        {
            if (!targetValid || !Sees(target, NoticeRange * 1.3f))
            {
                if (Server)
                    SetState(CrabState.Wander, 30f);
                return;
            }

            float distance = Math.Abs(target.Center.X - NPC.Center.X);
            if (Server && Grounded && WantsLeap(target, distance, fromGuard: false))
            {
                NPC.direction = target.Center.X > NPC.Center.X ? 1 : -1;
                SetState(CrabState.Crouch);
                return;
            }

            if (Server && distance < GuardRange && Grounded)
            {
                SetState(CrabState.Guard, Main.rand.Next(GuardMinTicks, GuardMaxTicks + 1));
                return;
            }

            int side = target.Center.X > NPC.Center.X ? 1 : -1;
            NPC.direction = side;
            bool darting = Timer % (DartTicks + DartPause) < DartTicks;
            Run(darting ? side * ScuttleSpeed : 0f);

            if (Grounded && NPC.collideX)
                NPC.velocity.Y = HopVelocity;
        }

        // Стойка: присел, панцирь светлеет, урон режется (ModifyIncomingHit), клешни щёлкают
        private void UpdateGuard(Player target, bool targetValid)
        {
            NPC.velocity.X *= 0.8f;
            // Клешня всё время развёрнута к игроку — обойти можно только быстро
            if (targetValid)
                NPC.direction = target.Center.X > NPC.Center.X ? 1 : -1;

            if (Main.netMode != NetmodeID.Server && Timer % 20 == 1)
                SoundEngine.PlaySound(SoundID.Item10 with { Volume = 0.35f, Pitch = 0.6f }, NPC.Center);

            if (!Server || Timer < Duration)
                return;

            // Игрок запрыгнул повыше — стойка бесполезна, прыгает следом
            if (targetValid && WantsLeap(target, Math.Abs(target.Center.X - NPC.Center.X), fromGuard: true))
            {
                NPC.direction = target.Center.X > NPC.Center.X ? 1 : -1;
                SetState(CrabState.Crouch);
                return;
            }

            if (targetValid && Sees(target, GuardRange * 1.6f))
            {
                NPC.direction = target.Center.X > NPC.Center.X ? 1 : -1;
                SetState(CrabState.Windup);
            }
            else
            {
                SetState(CrabState.Approach);
            }
        }

        // Привстаёт и дрожит — последний миг перед броском
        private void UpdateWindup(Player target)
        {
            NPC.velocity.X *= 0.7f;
            if (Timer < WindupTicks)
                return;

            NPC.velocity = new Vector2(NPC.direction * LungeSpeed, LungeHop);
            SoundEngine.PlaySound(SoundID.Item1 with { Pitch = 0.4f }, NPC.Center);
            SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Volume = 0.55f, Pitch = 0.5f }, NPC.Center);
            SetState(CrabState.Lunge);
        }

        // Скорость не перезаписываем: бросок затухает сам, о стену — сразу открыт
        private void UpdateLunge()
        {
            NPC.velocity.X *= 0.97f;

            if (Main.netMode != NetmodeID.Server && Timer == LungeTicks / 2)
                SoundEngine.PlaySound(SoundID.Item10 with { Volume = 0.6f, Pitch = 0.9f }, NPC.Center);

            if (Server && (Timer >= LungeTicks || NPC.collideX))
                SetState(CrabState.Recover);
        }

        // Шатается без защиты
        private void UpdateRecover(Player target, bool targetValid)
        {
            NPC.velocity.X *= 0.88f;
            // Duration > 0 — оглушение молотом: держится столько, сколько дебафф
            if (Server && Timer >= (Duration > 0f ? Duration : RecoverTicks))
                SetState(targetValid ? CrabState.Approach : CrabState.Wander, 30f);
        }

        // Уходит в грунт: оседает на месте, потом бежит под землёй к точке за спиной игрока
        private void UpdateBurrow(Player target, bool targetValid)
        {
            NPC.noGravity = true;
            NPC.noTileCollide = true;
            NPC.dontTakeDamage = Timer > SinkTicks / 2;
            _groundY = NPC.Bottom.Y;

            if (Timer <= SinkTicks)
            {
                NPC.velocity = Vector2.Zero;
                if (Main.netMode != NetmodeID.Server)
                {
                    if (Timer == 1)
                        SoundEngine.PlaySound(SoundID.Dig, NPC.Center);
                    SpawnGroundDust(NPC.Bottom, 2, 2f);
                }
                return;
            }

            if (!targetValid)
            {
                StartEmerge();
                return;
            }

            float goalX = target.Center.X - target.direction * EmergeBehind;
            // За спиной глухая стена — вылезает перед игроком, а не внутри блоков
            if ((!FindSurface(goalX, NPC.Bottom.Y, out float goalTop) || goalTop > NPC.Bottom.Y)
                && Collision.SolidCollision(new Vector2(goalX - NPC.width / 2f, NPC.position.Y), NPC.width, NPC.height - 2))
                goalX = target.Center.X + target.direction * EmergeBehind;
            float dx = goalX - NPC.Center.X;
            NPC.velocity = new Vector2(Math.Sign(dx) * Math.Min(Math.Abs(dx), BurrowSpeed), 0f);

            // Держим низ хитбокса на поверхности грунта под новой точкой — след идёт по рельефу
            if (FindSurface(NPC.Center.X + NPC.velocity.X, NPC.Bottom.Y, out float surfaceY))
                NPC.Bottom = new Vector2(NPC.Bottom.X, _groundY = surfaceY);

            if (Main.netMode != NetmodeID.Server && Timer % 2 == 0)
                SpawnGroundDust(NPC.Bottom, 1, 1.5f);
            if (Server && Timer % 10 == 0)
                NPC.netUpdate = true;

            if (Server && (Math.Abs(dx) < 12f || Timer > BurrowMaxTicks))
                StartEmerge();
        }

        private void StartEmerge()
        {
            NPC.noGravity = false;
            NPC.noTileCollide = false;
            NPC.dontTakeDamage = false;
            NPC.velocity = new Vector2(0f, EmergeVelocity);
            SetState(CrabState.Emerge);
        }

        // Выскакивает из грунта с фонтаном песка
        private void UpdateEmerge()
        {
            NPC.noGravity = false;
            NPC.noTileCollide = false;
            NPC.dontTakeDamage = false;

            if (Main.netMode != NetmodeID.Server && Timer == 1)
            {
                SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.2f }, NPC.Center);
                SoundEngine.PlaySound(SoundID.Item10 with { Volume = 0.6f, Pitch = 0.9f }, NPC.Center);
                SpawnGroundDust(NPC.Bottom, 18, 5f);
            }

            if (Server && Timer >= EmergeTicks && Grounded)
                SetState(CrabState.Recover);
        }

        // Когда прыгать: игрок на уступе или в воздухе рядом; издалека — изредка, чтобы сократить дистанцию
        private bool WantsLeap(Player target, float distanceX, bool fromGuard)
        {
            if (leapCooldown > 0 || distanceX > LeapMaxRange || !Sees(target, LeapMaxRange * 1.2f))
                return false;
            bool onLedge = target.Bottom.Y < NPC.Bottom.Y - LedgeHeight;
            bool airborne = target.velocity.Y != 0f && distanceX > LeapMinRange && distanceX < LeapMaxRange * 0.6f;
            if (onLedge || airborne)
                return true;
            return !fromGuard && distanceX > GuardRange * 1.5f && Main.rand.NextBool(90);
        }

        // Контрщелчок: миг блика с раскрытой клешнёй, потом короткий рывок вперёд
        private void UpdateCounter()
        {
            if (Timer < CounterTellTicks)
            {
                NPC.velocity.X *= 0.6f;
                if (Main.netMode != NetmodeID.Server && _entered)
                {
                    SoundEngine.PlaySound(SoundID.Item10 with { Volume = 0.7f, Pitch = 1f }, NPC.Center);
                    Vector2 claw = NPC.Center + new Vector2(NPC.direction * 26f, -6f);
                    for (int i = 0; i < 4; i++)
                    {
                        Dust spark = Dust.NewDustPerfect(claw, DustID.SilverCoin,
                            new Vector2(NPC.direction * Main.rand.NextFloat(0.5f, 2f), Main.rand.NextFloat(-2f, 0f)), 0, default, 0.9f);
                        spark.noGravity = true;
                    }
                }
                return;
            }

            if (Timer == CounterTellTicks)
            {
                NPC.velocity = new Vector2(NPC.direction * CounterSpeed, -1.5f);
                if (Main.netMode != NetmodeID.Server)
                {
                    SoundEngine.PlaySound(SoundID.Item1 with { Pitch = 0.6f }, NPC.Center);
                    SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Volume = 0.7f, Pitch = 0.6f }, NPC.Center);
                }
            }
            NPC.velocity.X *= 0.9f;

            if (Server && (Timer >= CounterTicks || NPC.collideX))
                SetState(CrabState.Guard, GuardAfterCounter);
        }

        // Присел: пыль из-под ног, потом прыжок по дуге в точку, где игрок будет
        private void UpdateCrouch(Player target, bool targetValid)
        {
            NPC.velocity.X *= 0.7f;
            if (targetValid)
                NPC.direction = target.Center.X > NPC.Center.X ? 1 : -1;

            if (Main.netMode != NetmodeID.Server && Timer % 6 == 1)
                SpawnGroundDust(NPC.Bottom, 2, 1.2f);

            if (!Server || Timer < CrouchTicks)
                return;

            leapCooldown = Main.rand.Next(LeapCooldownMin, LeapCooldownMax + 1);
            if (!targetValid)
            {
                SetState(CrabState.Wander, 30f);
                return;
            }

            // Время полёта растёт с расстоянием; цель — с упреждением на половину полёта
            float dist = Vector2.Distance(target.Center, NPC.Center);
            float t = MathHelper.Clamp(dist / 7f, 24f, 50f);
            Vector2 goal = target.Bottom + target.velocity * (t * 0.5f);
            Vector2 d = goal - NPC.Bottom;
            float vx = MathHelper.Clamp(d.X / t, -LeapMaxSpeedX, LeapMaxSpeedX);
            float vy = MathHelper.Clamp((d.Y - 0.5f * LeapGravity * t * t) / t, -13f, -4f);
            NPC.velocity = new Vector2(vx, vy);
            NPC.direction = vx >= 0f ? 1 : -1;
            SetState(CrabState.Leap);
        }

        // Летит клешнёй вперёд; приземлился — облако песка и миг беззащитности
        private void UpdateLeap()
        {
            if (Main.netMode != NetmodeID.Server && Timer == 1)
            {
                SoundEngine.PlaySound(SoundID.Item1 with { Pitch = -0.2f }, NPC.Center);
                SpawnGroundDust(NPC.Bottom, 6, 2.5f);
            }

            if (Timer > 4 && Grounded)
            {
                if (Main.netMode != NetmodeID.Server)
                {
                    SoundEngine.PlaySound(SoundID.Dig with { Pitch = -0.4f }, NPC.Bottom);
                    SpawnGroundDust(NPC.Bottom, 14, 3.5f);
                }
                NPC.velocity.X *= 0.3f;
                if (Server)
                    SetState(CrabState.Recover, LandOpenTicks);
                return;
            }

            if (Server && Timer > LeapMaxTicks)
                SetState(CrabState.Recover, LandOpenTicks);
        }

        // Есть ли куда ступить: под передним краем в пределах трёх тайлов вниз
        private bool GroundAhead()
        {
            int x = (int)((NPC.Center.X + NPC.direction * (NPC.width / 2f + 8f)) / 16f);
            int y = (int)(NPC.Bottom.Y / 16f);
            for (int i = 0; i < 3; i++)
            {
                Tile tile = Framing.GetTileSafely(x, y + i);
                if (tile.HasTile && (Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType]))
                    return true;
            }
            return false;
        }

        // Верх грунта под точкой x: первый твёрдый тайл с пустотой над ним, рядом с fromY
        private static bool FindSurface(float x, float fromY, out float surfaceY)
        {
            int tx = (int)(x / 16f);
            int start = (int)(fromY / 16f) - 6;
            for (int ty = start; ty < start + 14; ty++)
            {
                Tile tile = Framing.GetTileSafely(tx, ty);
                Tile above = Framing.GetTileSafely(tx, ty - 1);
                bool solid = tile.HasTile && Main.tileSolid[tile.TileType];
                bool openAbove = !(above.HasTile && Main.tileSolid[above.TileType]);
                if (solid && openAbove)
                {
                    surfaceY = ty * 16f;
                    return true;
                }
            }
            surfaceY = fromY;
            return false;
        }

        private static void SpawnGroundDust(Vector2 at, int count, float speed)
        {
            int type = King_crab.GroundDustType(at + new Vector2(0f, 4f));
            for (int i = 0; i < count; i++)
            {
                Dust dust = Dust.NewDustDirect(at - new Vector2(16f, 4f), 32, 6, type);
                dust.velocity = new Vector2(Main.rand.NextFloat(-1f, 1f) * speed * 0.5f, -Main.rand.NextFloat(0.5f, 1f) * speed);
            }
        }

        // Удар спереди — в клешню: отдача толкает краба назад, против его взгляда
        private bool BlocksFrom(int hitDirection) => State == CrabState.Guard && hitDirection != NPC.direction;

        // Оглушение молотом — та же поза, что после выпада: шатается, защиты нет.
        // Под землёй позы нет — там обычная заморозка
        public bool TryEnterStun(int ticks)
        {
            if (State == CrabState.Burrow)
                return false;
            NPC.noGravity = false;
            NPC.noTileCollide = false;
            NPC.dontTakeDamage = false;
            SetState(CrabState.Recover, ticks);
            return true;
        }

        public override void ModifyIncomingHit(ref NPC.HitModifiers modifiers)
        {
            if (BlocksFrom(modifiers.HitDirection))
            {
                modifiers.FinalDamage *= GuardDamageMultiplier;
                modifiers.Knockback *= 0f;
            }
        }

        public override void FindFrame(int frameHeight)
        {
            float speed = Math.Abs(NPC.velocity.X);
            int frame;
            switch (State)
            {
                case CrabState.Guard:
                    frame = FrameGuard;
                    break;
                case CrabState.Windup:
                    frame = FrameWindup;
                    break;
                case CrabState.Lunge:
                    frame = Timer < LungeTicks / 2 ? FrameLungeOpen : FrameSnap;
                    break;
                case CrabState.Emerge:
                    frame = Grounded ? FrameIdle : FrameLungeOpen;
                    break;
                case CrabState.Counter:
                    frame = Timer < CounterTellTicks ? FrameLungeOpen : FrameSnap;
                    break;
                case CrabState.Crouch:
                    frame = FrameCrouch;
                    break;
                case CrabState.Leap:
                    frame = FrameLeap;
                    break;
                case CrabState.Recover when speed < 0.6f:
                    frame = FrameDazed;
                    break;
                default:
                    if (!Grounded || speed < 0.1f)
                    {
                        frame = (Main.GameUpdateCount + NPC.whoAmI * 53) % BlinkPeriod < BlinkTicks ? FrameBlink : FrameIdle;
                        NPC.frameCounter = 0.0;
                        break;
                    }
                    NPC.frameCounter += 1.0 + speed * 0.6;
                    int step = (int)(NPC.frameCounter / 6.0) % WalkFrames;
                    // Пятится (развернулся к игроку, а скорость ещё старая) — шаги в обратном порядке
                    if (NPC.velocity.X * NPC.spriteDirection < 0f)
                        step = WalkFrames - 1 - step;
                    frame = FrameWalkFirst + step;
                    break;
            }
            NPC.frame.Y = frame * frameHeight;
        }

        // Под землёй его не видно — только след пыли
        public bool BodyHidden => State == CrabState.Burrow && Timer > SinkTicks;

        public override bool PreDraw(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            Texture2D texture = TextureAssets.Npc[Type].Value;
            // При развороте лист отражается, и точка привязки отражается вместе с ним
            float originX = NPC.spriteDirection == -1 ? NPC.frame.Width - BodyCenterFrameX : BodyCenterFrameX;
            Vector2 origin = new(originX, NPC.frame.Height);
            Vector2 at = NPC.Bottom + new Vector2(0f, NPC.gfxOffY) - screenPos;
            SpriteEffects flip = NPC.spriteDirection == -1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;

            if (NPC.IsABestiaryIconDummy)
            {
                spriteBatch.Draw(texture, NPC.Center - screenPos, NPC.frame, drawColor, 0f, NPC.frame.Size() / 2f,
                    NPC.scale, flip, 0f);
                DrawGlow(spriteBatch, NPC, NPC.Center - screenPos, 0f, NPC.frame.Size() / 2f, new Vector2(NPC.scale), flip);
                return false;
            }

            if (BodyHidden)
                return false;

            // Позы — в кадрах; здесь только движение поверх них
            Vector2 scale = Vector2.One;
            float rotation = 0f;
            switch (State)
            {
                case CrabState.Guard:
                    // щелчок клешнёй в такт звуку
                    if (Timer % 20 < 3)
                        scale = new Vector2(1.04f, 0.97f);
                    break;
                case CrabState.Windup:
                    at += _tremble * new Vector2(1f, 0.5f);
                    break;
                case CrabState.Lunge:
                    rotation = NPC.velocity.X * 0.02f;
                    break;
                case CrabState.Counter when Timer < CounterTellTicks:
                    at += _tremble * new Vector2(1f, 0.5f);
                    break;
                case CrabState.Crouch:
                    // сжимается и подрагивает всё сильнее
                    scale = new Vector2(1f + 0.06f * Timer / CrouchTicks, 1f - 0.08f * Timer / CrouchTicks);
                    at.X += _tremble.X * Timer / CrouchTicks;
                    break;
                case CrabState.Leap:
                    // нос вверх на взлёте, вниз на спуске
                    rotation = MathHelper.Clamp(NPC.velocity.Y * 0.035f, -0.35f, 0.35f) * NPC.spriteDirection;
                    break;
                case CrabState.Recover:
                    float daze = Duration > 0f ? Duration : RecoverTicks;
                    rotation = (float)Math.Sin(Timer * 0.5f) * 0.12f * Math.Max(0f, 1f - Timer / daze);
                    break;
            }

            Color color = NPC.GetAlpha(NPC.GetNPCColorTintedByBuffs(drawColor));

            bool rising = State == CrabState.Emerge && Timer < RiseTicks && _groundY > 0f;
            if (State == CrabState.Burrow || rising)
            {
                // Оседает в грунт или вылетает из него: всё ниже поверхности обрезано
                float sink = (rising ? 1f - (Timer + 1f) / (RiseTicks + 1f) : Math.Min(1f, Timer / SinkTicks)) * NPC.frame.Height;
                SoAVfx.BeginClippedAbove(spriteBatch, (rising ? _groundY : NPC.Bottom.Y) + 2f);
                BuffedBody.Draw(spriteBatch, NPC, texture, at + new Vector2(0f, sink), NPC.frame, color, 0f, origin,
                    new Vector2(NPC.scale), flip);
                DrawGlow(spriteBatch, NPC, at + new Vector2(0f, sink), 0f, origin, new Vector2(NPC.scale), flip);
                SoAVfx.EndClipped(spriteBatch);
                return false;
            }

            BuffedBody.Draw(spriteBatch, NPC, texture, at, NPC.frame, color, rotation, origin, scale * NPC.scale, flip);
            DrawGlow(spriteBatch, NPC, at, rotation, origin, scale * NPC.scale, flip, NPC.Opacity);

            // В стойке панцирь отсвечивает — видно, что спереди бить сейчас бесполезно
            if (State == CrabState.Guard)
            {
                float glint = 0.16f + 0.06f * (float)Math.Sin(Timer * 0.3f);
                spriteBatch.Draw(texture, at, NPC.frame, SoAVfx.Additive(GuardGlint * glint), rotation, origin,
                    scale * NPC.scale, flip, 0f);
            }

            return false;
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            bool blocked = BlocksFrom(hit.HitDirection);

            // Долбят клешню вплотную — отвечает щелчком (решает сервер, у него тоже вызывается)
            if (Server && blocked && NPC.life > 0 && counterCooldown <= 0)
            {
                Player target = Main.player[NPC.target];
                if (target.active && !target.dead && Vector2.Distance(target.Center, NPC.Center) < CounterReach)
                {
                    counterCooldown = CounterCooldownTicks;
                    NPC.direction = target.Center.X > NPC.Center.X ? 1 : -1;
                    SetState(CrabState.Counter);
                }
            }

            if (Main.netMode == NetmodeID.Server)
                return;

            // Удар в клешню — звон и искры, а не кровь
            if (blocked && NPC.life > 0)
            {
                SoundEngine.PlaySound(SoundID.Tink with { Pitch = 0.3f }, NPC.Center);
                for (int i = 0; i < 5; i++)
                {
                    Dust spark = Dust.NewDustDirect(NPC.position, NPC.width, NPC.height / 2, DustID.SilverCoin,
                        hit.HitDirection * 2f, -2f);
                    spark.noGravity = true;
                    spark.scale = 0.8f;
                }
                return;
            }

            if (NPC.life <= 0)
                SoundEngine.PlaySound(CrabSounds.KingHit with { Pitch = 0.15f, Volume = 0.6f }, NPC.Center);   // панцирь лопнул
            int count = NPC.life <= 0 ? 12 : 3;
            for (int i = 0; i < count; i++)
            {
                Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.PurpleTorch,
                    hit.HitDirection, -1f, 0, default, 0.9f);
            }

            if (NPC.life <= 0)
                SpawnGores(NPC, hit, BodyCenterFrameX);
        }

        // Панцирь, клешня и лапы — с того места кадра, где были. Краб-вор носит тот же спрайт
        internal static void SpawnGores(NPC npc, NPC.HitInfo hit, float bodyCenterFrameX)
            => BodyGores.Burst(npc, "TideCrab", BodyGores.TideCrab, npc.Bottom + new Vector2(0f, npc.gfxOffY),
                new Vector2(bodyCenterFrameX, 44f), 68, npc.spriteDirection == -1, hit);
    }
}
