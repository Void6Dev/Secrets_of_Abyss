using System;
using Microsoft.Xna.Framework;
using SoADev.Common.Utils;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Players;
using SoADev.Common.Systems;
using SoADev.Common.Systems.JungleLake;
using SoADev.Content.Dusts;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.NPCs.Enemies
{
    // Болотная пиранья — засадный хищник озера. Цикл: затаилась в глубине, подкралась под
    // добычу, поднялась и на секунду высунула морду, выстрелила, вцепилась. С берега вода
    // глухая: пока рыба под ней, видна только рябь, и курсор её тоже не находит. Нырнул сам —
    // вода мутная, но прозрачная (SwampHazeFx.Dive): рыбу видно тенью, вглубь всё хуже.
    // Вода густая: в ней рывок гаснет линейно с пройденным путём (v = скорость - WaterDrag * путь),
    // поэтому прыгает она только от самой поверхности. Кто сам полез в воду, тот уже не добыча
    // на берегу: рыба не крадётся, а идёт на него в лоб, быстро (Hunt), и с короткого замаха
    // бьёт рывком. Вцепившись на берегу, тащит в озеро (PiranhaHoldPlayer). Обратно падает
    // сквозь блоки — прямо в озеро.
    // Решает сервер, смены фаз уходят через ai[]; укус считает клиент укушенного
    internal class SwampPiranha : ModNPC
    {
        private enum Phase { Lurk, Stalk, Coil, Rise, Peek, Lunge, Latch, Recover, Hunt }

        // Густая вода и полёт
        private const float LungeSpeed = 14f;
        private const float WaterDrag = 0.04f;
        private const float AirGravity = 0.42f;
        private const float MaxFallSpeed = 14f;
        private const float MinExitSpeed = 6f;          // медленнее этого из воды не выходит
        private const float ReentryBrake = 0.4f;        // шлепок о густую воду при падении обратно
        private const float LungeSpentSpeed = 3f;

        // Засада
        private const float LurkDepth = 112f;
        private const float StalkDepth = 88f;
        private const float LurkSpeed = 0.3f;
        private const float StalkSpeed = 1.5f;
        private const float WaterResponse = 0.03f;      // в жиже ход набирается и гасится медленно
        private const float AwareRange = 30f * 16f;
        private const float LoseRange = 40f * 16f;
        private const float MaxReach = 18f * 16f;
        private const int PatienceMin = 100;
        private const int PatienceMax = 260;
        private const int LungeMaxTicks = 90;
        private const int RecoverTicks = 120;

        // Добыча в воде: погоня в лоб и бросок с короткого замаха
        private const float HuntSpeed = 7f;
        private const float HuntResponse = 0.07f;
        private const float HuntBelowSurface = 18f;     // за добычей у самого зеркала не выныривает
        private const float DartRange = 9f * 16f;
        private const int HuntMinTicks = 20;
        private const int CoilWindupTicks = 22;
        private const int CoilAimLockTicks = 8;
        private const int WaterRecoverTicks = 45;       // промах по добыче в воде — в погоню почти сразу

        // Предупреждение перед броском
        private const float RiseSpeed = 3.5f;
        private const float RiseResponse = 0.1f;
        private const int RiseMaxTicks = 90;
        private const float PeekDepth = 14f;            // центр под водой, над ней торчит только морда
        private const float PeekTiltMin = 0.8f;
        private const float PeekTiltMax = 1.4f;
        private const int WindupTicks = 60;
        private const int AimLockTicks = 14;            // прицел застыл заранее — окно, чтобы уйти с линии
        private const float LeadTicks = 8f;

        // Падение обратно
        private const float LakeInset = 4f * 16f;       // с краю чаши воды может не оказаться
        private const float ReturnSpeed = 6f;
        private const float BelowBedMargin = 20f * 16f;

        // Захват
        private const float MouthReach = 28f;
        private const float LatchOffset = 28f;
        private const float MaxLatchDistance = 500f;
        private const int LatchTicks = 200;
        private const int BiteEvery = 46;
        private const int ShakeOffNeeded = 8;
        private const int ShakesPerHit = 3;             // удар по рыбе разжимает пасть сильнее рывков
        private const int YankEvery = 40;               // на берегу бьётся и дёргает к воде
        private const float FlipLift = 22f;             // перебираясь на сторону воды, рыба идёт дугой над добычей

        // Анимация — цикл из 4 кадров (5-й в листе повторяет 1-й); чем ближе к броску, тем чаще
        private const int LoopFrames = 4;
        private const int IdleFrameTicks = 8;
        private const int TenseFrameTicks = 6;
        private const int FastFrameTicks = 4;

        private Phase State
        {
            get => (Phase)NPC.ai[0];
            set => NPC.ai[0] = (float)value;
        }

        private ref float Timer => ref NPC.ai[1];
        private ref float Shakes => ref NPC.ai[2];
        private ref float Extra => ref NPC.ai[3];       // терпение в подкрадывании, сторона в захвате

        private bool _wasSubmerged = true;
        private Phase _heardPhase;      // фаза прошлого тика: звуки по смене фазы, на каждом клиенте свои
        private bool _wasWet = true;
        private Vector2 _strikePoint;
        private bool _prevJump;
        private int _prevDir;
        private int _lastLife = -1;
        private float _latchX;                          // смещение от добычи в захвате — плавно, при смене стороны

        public override void SetStaticDefaults()
        {
            Main.npcFrameCount[Type] = 5;
        }

        public override void SetDefaults()
        {
            // Хитбокс по телу, без плавников и хвоста
            // Кадр 68x48 (уменьшена 21.12: была 112x80, втрое больше ванильной)
            NPC.width = 60;
            NPC.height = 32;
            DrawOffsetY = 6f;

            NPC.damage = 28;
            NPC.defense = 6;
            NPC.lifeMax = 110;
            NPC.HitSound = SoundID.NPCHit1;
            NPC.DeathSound = SoundID.NPCDeath1;
            NPC.value = 200f;
            NPC.knockBackResist = 0.25f;
            NPC.noGravity = true;               // тяжесть — своя, вода и воздух считаются в AI
            NPC.waterMovementSpeed = 1f;        // ванильно 0.5 — сломало бы расчёт дальности рывка
            NPC.aiStyle = -1;
        }

        public override void SetBestiary(BestiaryDatabase database, BestiaryEntry bestiaryEntry)
        {
            bestiaryEntry.Info.AddRange(
            [
                BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.Jungle,
                new FlavorTextBestiaryInfoElement("Mods.SoADev.NPCs.SwampPiranha.Bestiary")
            ]);
        }

        public override float SpawnChance(NPCSpawnInfo spawnInfo)
        {
            if (!spawnInfo.Water || !JungleLakeWorldData.IsNear(spawnInfo.SpawnTileX, spawnInfo.SpawnTileY, 6))
                return 0f;

            return 0.12f;
        }

        public override void ModifyNPCLoot(NPCLoot npcLoot)
        {
            npcLoot.Add(ItemDropRule.Common(ItemID.Hook, 25));
        }

        // Касание не ранит: весь урон — укусы в захвате
        public override bool CanHitPlayer(Player target, ref int cooldownSlot) => false;

        // Под глухой водой рыбу не должны выдавать ни подпись под курсором, ни полоска здоровья.
        // Только клиент: что видно, решает его вода
        private bool Concealed => State != Phase.Peek && State != Phase.Latch && InWater(NPC.Center)
            && SwampHazeFx.Opaque > 0.5f;

        public override void ModifyHoverBoundingBox(ref Rectangle boundingBox)
        {
            if (Concealed)
                boundingBox = Rectangle.Empty;
        }

        public override bool? DrawHealthBar(byte hbPosition, ref float scale, ref Vector2 position) =>
            Concealed ? false : null;

        public override void AI()
        {
            bool submerged = InWater(NPC.Center);
            SurfaceCrossing(submerged);
            PhaseSounds();
            Timer++;

            bool authority = Main.netMode != NetmodeID.MultiplayerClient;
            if (authority && !submerged && State is Phase.Lurk or Phase.Stalk or Phase.Coil or Phase.Rise or Phase.Peek or Phase.Hunt)
                Enter(Phase.Recover);

            // В воздухе блоки не мешают; в воде коллизия включается, когда хитбокс вышел из тайлов
            NPC.noTileCollide = State == Phase.Latch
                || (State is Phase.Lunge or Phase.Recover
                    && (!submerged || Collision.SolidCollision(NPC.position, NPC.width, NPC.height)));

            switch (State)
            {
                case Phase.Lurk: Lurk(authority); break;
                case Phase.Stalk: Stalk(authority); break;
                case Phase.Coil: Coil(authority); break;
                case Phase.Rise: Rise(authority); break;
                case Phase.Peek: Peek(authority); break;
                case Phase.Lunge: Lunge(authority, submerged); break;
                case Phase.Latch: Latch(authority); break;
                case Phase.Recover: Recover(authority, submerged); break;
                case Phase.Hunt: Hunt(authority); break;
            }

            NPC.spriteDirection = NPC.direction;
        }

        private void Enter(Phase next)
        {
            State = next;
            Timer = 0f;
            Shakes = 0f;
            NPC.netUpdate = true;
        }

        private void Lurk(bool authority)
        {
            Swim(new Vector2(NPC.Center.X + MathF.Sin(Timer * 0.02f) * 30f, SurfaceY() + LurkDepth), LurkSpeed);
            TiltWithSwim();

            if (!authority)
                return;

            NPC.TargetClosest(false);
            if (NPC.HasValidTarget && NPC.Distance(Main.player[NPC.target].Center) < AwareRange)
            {
                if (PreyInWater(Main.player[NPC.target]))
                {
                    Enter(Phase.Hunt);
                    return;
                }
                Enter(Phase.Stalk);
                Extra = Main.rand.Next(PatienceMin, PatienceMax);
            }
        }

        private void Stalk(bool authority)
        {
            if (authority)
            {
                NPC.TargetClosest(false);
                if (!NPC.HasValidTarget || NPC.Distance(Main.player[NPC.target].Center) > LoseRange)
                {
                    Enter(Phase.Lurk);
                    return;
                }
                if (PreyInWater(Main.player[NPC.target]))
                {
                    Enter(Phase.Hunt);
                    return;
                }
            }

            Player target = Main.player[NPC.target];
            Swim(new Vector2(target.Center.X, SurfaceY() + StalkDepth), StalkSpeed);
            FaceTarget(target);
            TiltWithSwim();

            if ((int)Timer % 12 == 0)
                Ripple(-0.12f, 3);

            // Шумная добыча торопит: кто шлёпает по мелководью или носится по берегу, тот выдаёт себя
            if (target.wet || Math.Abs(target.velocity.X) > 2.5f)
                Timer++;

            if (authority && Timer >= Extra && CanReach(target, new Vector2(NPC.Center.X, SurfaceY() + PeekDepth)))
                Enter(Phase.Rise);
        }

        // Добыча сама в воде: рыба идёт на неё в лоб, быстро, — от зеркала тянется след ряби.
        // Подойдя, бьёт рывком с короткого замаха (Coil); задела пастью ещё на ходу — вцепилась
        private void Hunt(bool authority)
        {
            if (authority)
            {
                NPC.TargetClosest(false);
                if (!NPC.HasValidTarget || NPC.Distance(Main.player[NPC.target].Center) > LoseRange)
                {
                    Enter(Phase.Lurk);
                    return;
                }
                if (!PreyInWater(Main.player[NPC.target]))
                {
                    Enter(Phase.Stalk);
                    Extra = PatienceMin * 0.5f;
                    return;
                }
            }

            Player target = Main.player[NPC.target];
            Vector2 goal = target.Center;
            goal.Y = Math.Max(goal.Y, SurfaceY() + HuntBelowSurface);
            Swim(goal, HuntSpeed, HuntResponse);

            if (Math.Abs(NPC.velocity.X) > 1f)
                NPC.direction = Math.Sign(NPC.velocity.X);
            else
                FaceTarget(target);
            float heading = MathHelper.Clamp((NPC.velocity * NPC.direction).ToRotation(), -0.7f, 0.7f);
            NPC.rotation = MathHelper.Lerp(NPC.rotation, heading, 0.15f);

            if ((int)Timer % 5 == 0 && NPC.Center.Y - SurfaceY() < 70f)
                Ripple(-0.35f, 3, droplets: 1);

            if (!authority || TryLatch(target, NPC.velocity))
                return;

            if (Timer >= HuntMinTicks && NPC.Distance(target.Center) < DartRange
                && Collision.CanHitLine(NPC.position, NPC.width, NPC.height, target.position, target.width, target.height))
                Enter(Phase.Coil);
        }

        private void Coil(bool authority)
        {
            if (!NPC.HasValidTarget)
            {
                if (authority)
                    Enter(Phase.Lurk);
                return;
            }

            Player target = Main.player[NPC.target];
            Vector2 toTarget = NPC.DirectionTo(target.Center);
            FaceTarget(target);

            // Тормозит с погони, подаётся назад и дрожит — замах короткий, но видный
            Swim(NPC.Center - toTarget * 50f, 0.8f, 0.2f);
            NPC.rotation = (toTarget * NPC.direction).ToRotation() + MathF.Sin(Timer * 1.3f) * 0.1f;

            if ((int)Timer % 5 == 0)
                Ripple(-0.4f, 3, droplets: 3);

            Windup(authority, target, CoilWindupTicks, CoilAimLockTicks);
        }

        // Подъём к поверхности: разгон в густой воде гаснет, прыгать надо от самого верха
        private void Rise(bool authority)
        {
            if (!NPC.HasValidTarget)
            {
                if (authority)
                    Enter(Phase.Lurk);
                return;
            }

            float goalY = SurfaceY() + PeekDepth;
            FaceTarget(Main.player[NPC.target]);
            Swim(new Vector2(NPC.Center.X, goalY), RiseSpeed, RiseResponse);
            TiltWithSwim();

            if ((int)Timer % 6 == 0)
                Ripple(-0.3f, 3, droplets: 1);

            if (authority && (NPC.Center.Y <= goalY + 6f || Timer >= RiseMaxTicks))
                Enter(Phase.Peek);
        }

        // Морда над водой, рыба смотрит на добычу: это и есть предупреждение игроку
        private void Peek(bool authority)
        {
            if (!NPC.HasValidTarget)
            {
                if (authority)
                    Enter(Phase.Lurk);
                return;
            }

            Player target = Main.player[NPC.target];
            bool aimLocked = Timer > WindupTicks - AimLockTicks;
            if (!aimLocked)
                FaceTarget(target);

            Swim(new Vector2(NPC.Center.X, SurfaceY() + PeekDepth), 1.5f, 0.2f);

            float aimRotation = (NPC.DirectionTo(target.Center) * NPC.direction).ToRotation();
            float tilt = MathHelper.Clamp(-aimRotation * NPC.direction, PeekTiltMin, PeekTiltMax);
            NPC.rotation = MathHelper.Lerp(NPC.rotation, -tilt * NPC.direction, 0.18f);
            if (aimLocked)
                NPC.rotation += MathF.Sin(Timer * 1.6f) * 0.08f;

            if ((int)Timer % 8 == 0)
                Ripple(-0.25f, 3, droplets: 2);

            Windup(authority, target, WindupTicks, AimLockTicks);
        }

        private void Windup(bool authority, Player target, int windupTicks, int aimLockTicks)
        {
            if (!authority)
                return;

            if ((int)Timer == windupTicks - aimLockTicks)
                _strikePoint = target.Center + target.velocity * LeadTicks;

            if (Timer < windupTicks)
                return;

            if (CanReach(target, NPC.Center))
            {
                Launch(_strikePoint);
                Enter(Phase.Lunge);
            }
            else
            {
                Enter(Phase.Stalk);
                Extra = PatienceMin * 0.5f;
            }
        }

        private void Launch(Vector2 point)
        {
            Vector2 to = point - NPC.Center;
            float distance = to.Length();
            float waterPath = WaterPathTo(NPC.Center, point);

            // Поправка на падение: считается только воздушная часть пути
            float flight = MathHelper.Clamp(distance / (LungeSpeed * 0.7f), 4f, 40f);
            float airTicks = Math.Max(0f, flight - waterPath / (LungeSpeed * 0.8f));
            Vector2 aim = to;
            aim.Y -= 0.5f * AirGravity * airTicks * airTicks;

            NPC.velocity = aim.SafeNormalize(-Vector2.UnitY) * LungeSpeed;
            if (Math.Abs(NPC.velocity.X) > 0.5f)
                NPC.direction = Math.Sign(NPC.velocity.X);
        }

        private void Lunge(bool authority, bool submerged)
        {
            // Ванилла режет ход по X вдвое при выходе из воды — прыжок бы не долетал
            if (_wasWet && !NPC.wet)
                NPC.velocity.X *= 2f;
            _wasWet = NPC.wet;

            if (submerged)
            {
                NPC.velocity *= 1f - WaterDrag;
            }
            else
            {
                NPC.velocity.Y = Math.Min(NPC.velocity.Y + AirGravity, MaxFallSpeed);
                NPC.velocity.X *= 0.995f;
            }

            if (Math.Abs(NPC.velocity.X) > 0.5f)
                NPC.direction = Math.Sign(NPC.velocity.X);
            NPC.rotation = (NPC.velocity * NPC.direction).ToRotation();

            if (!authority)
                return;

            if (NPC.HasValidTarget && TryLatch(Main.player[NPC.target], NPC.velocity))
                return;

            Vector2 mouth = Mouth(NPC.velocity);

            // Первые тики флаги столкновений ещё со стойки: сжимаясь, рыба могла упереться в дно.
            // Над водой хитбокс сквозь блоки, иначе берег срезал бы прыжок; преграду чует только морда
            bool spent = submerged && NPC.velocity.Length() < LungeSpentSpeed;
            bool crashed = submerged && Timer > 3f && (NPC.collideX || NPC.collideY);
            bool headbutt = !submerged && NPC.velocity.Y < 0f && Collision.SolidCollision(mouth - new Vector2(6f), 12, 12);
            bool apex = !submerged && NPC.velocity.Y > 1f;
            if (spent || crashed || headbutt || apex || Timer >= LungeMaxTicks)
                Enter(Phase.Recover);
        }

        private void Latch(bool authority)
        {
            Player target = Main.player[NPC.target];
            bool lost = !NPC.HasValidTarget || NPC.Distance(target.Center) > MaxLatchDistance;

            if (authority)
            {
                if (!lost)
                    CountShakes(target);

                if (lost || Timer >= LatchTicks || Shakes >= ShakeOffNeeded)
                {
                    Release(target);
                    return;
                }
            }
            else if (lost)
            {
                return;
            }

            // На берегу рыба держится со стороны воды — так видно, куда она тащит. Сторона
            // сменилась — перебирается дугой над добычей
            bool ashore = !target.wet;
            int side = Extra >= 0f ? 1 : -1;
            int toWater = PiranhaHoldPlayer.ToWater(target.Center);
            if (authority && ashore && toWater != 0 && toWater != side)
            {
                side = toWater;
                Extra = side;
                NPC.netUpdate = true;
            }

            if (Timer <= 1f)
                _latchX = side * LatchOffset;
            _latchX = MathHelper.Lerp(_latchX, side * LatchOffset, 0.2f);
            float over = 1f - Math.Abs(_latchX) / LatchOffset;
            NPC.direction = _latchX >= 0f ? -1 : 1;
            // Ваниль ещё сдвинет NPC на скорость — ставим на тик раньше
            NPC.Center = target.Center + new Vector2(_latchX, 4f - over * FlipLift) - target.velocity;
            NPC.velocity = target.velocity;

            // На берегу бьётся всем телом, раз в YankEvery — рывок к воде
            int sinceYank = ((int)Timer + YankEvery / 2) % YankEvery;
            bool yank = ashore && sinceYank == 0;
            float kick = ashore ? MathF.Exp(-sinceYank / 5f) * 0.6f : 0f;
            NPC.rotation = MathF.Sin(Timer * (ashore ? 0.45f : 0.9f)) * (ashore ? 0.3f : 0.12f) - kick * NPC.direction;
            target.GetModPlayer<PiranhaHoldPlayer>().Hold(yank);

            if (yank && Main.netMode != NetmodeID.Server)
            {
                SoundEngine.PlaySound(SoundID.NPCHit1 with { Pitch = -0.5f, Volume = 0.7f }, NPC.Center);
                for (int i = 0; i < 6; i++)
                {
                    Dust.NewDust(NPC.position, NPC.width, NPC.height, ModContent.DustType<SwampSplash>(),
                        Main.rand.NextFloat(-3f, 3f), Main.rand.NextFloat(-4f, -1f));
                }
            }

            bool biteNow = ((int)Timer - 1) % BiteEvery == 0;
            if (!biteNow)
                return;

            if (NPC.target == Main.myPlayer)
            {
                int damage = Timer <= 1f ? NPC.damage : NPC.damage / 2;
                target.Hurt(PlayerDeathReason.ByNPC(NPC.whoAmI), damage, -side, knockback: 0f);
            }

            if (Main.netMode != NetmodeID.Server)
            {
                for (int i = 0; i < 8; i++)
                    Dust.NewDust(target.position, target.width, target.height, DustID.Blood, -side * 2f, -2f);
            }
        }

        // Управление игрока синхронизируется само, поэтому рывки сервер видит без пакетов
        private void CountShakes(Player target)
        {
            int dir = target.controlLeft ? -1 : target.controlRight ? 1 : 0;
            if (target.controlJump && !_prevJump)
                Shakes++;
            if (dir != 0 && dir != _prevDir)
                Shakes++;
            _prevJump = target.controlJump;
            _prevDir = dir;

            if (_lastLife >= 0 && NPC.life < _lastLife)
                Shakes += ShakesPerHit;
            _lastLife = NPC.life;
        }

        private void Release(Player target)
        {
            int side = NPC.Center.X >= target.Center.X ? 1 : -1;
            Enter(Phase.Recover);
            NPC.velocity = new Vector2(side * 6f, -3f);
            _prevJump = false;
            _prevDir = 0;
            _lastLife = -1;
        }

        private void Recover(bool authority, bool submerged)
        {
            if (submerged)
            {
                NPC.velocity *= 0.93f;
                TiltWithSwim();
                int rest = NPC.HasValidTarget && PreyInWater(Main.player[NPC.target]) ? WaterRecoverTicks : RecoverTicks;
                if (authority && Timer >= rest)
                    Enter(Phase.Lurk);
                return;
            }

            // Падает сквозь блоки и по пути доворачивает к чаше озера
            float leftEdge = JungleLakeWorldData.LeftX * 16f + LakeInset;
            float rightEdge = Math.Max(leftEdge, JungleLakeWorldData.RightX * 16f - LakeInset);
            float offLake = MathHelper.Clamp(NPC.Center.X, leftEdge, rightEdge) - NPC.Center.X;

            NPC.velocity.X = MathHelper.Lerp(NPC.velocity.X, MathHelper.Clamp(offLake * 0.06f, -ReturnSpeed, ReturnSpeed), 0.1f);
            NPC.velocity.Y = Math.Min(NPC.velocity.Y + AirGravity, MaxFallSpeed);

            // Пока не над водой, ниже её уровня не опускается, иначе ушла бы в землю мимо озера
            if (Math.Abs(offLake) > 16f && NPC.Center.Y > JungleLakeWorldData.WaterTopY * 16f - 32f)
                NPC.velocity.Y = Math.Min(NPC.velocity.Y, 0f);

            if (Math.Abs(NPC.velocity.X) > 0.5f)
                NPC.direction = Math.Sign(NPC.velocity.X);
            NPC.rotation = (NPC.velocity * NPC.direction).ToRotation();

            // Озеро могли осушить: падать больше некуда
            if (authority && NPC.Center.Y > JungleLakeWorldData.BedY * 16f + BelowBedMargin)
            {
                NPC.active = false;
                NPC.netUpdate = true;
            }
        }

        private Vector2 Mouth(Vector2 heading) =>
            NPC.Center + heading.SafeNormalize(Vector2.UnitX * NPC.direction) * MouthReach;

        // Пасть задела добычу — вцепилась. Решает сервер
        private bool TryLatch(Player target, Vector2 heading)
        {
            if (!Utils.CenteredRectangle(Mouth(heading), new Vector2(22f)).Intersects(target.Hitbox)
                || target.GetModPlayer<PiranhaHoldPlayer>().Held)
                return false;

            Enter(Phase.Latch);
            Extra = NPC.Center.X >= target.Center.X ? 1f : -1f;
            NPC.velocity = Vector2.Zero;
            return true;
        }

        // Добыча в воде озера по пояс и глубже — шлёпанье по щиколотку не в счёт
        private static bool PreyInWater(Player player) =>
            player.wet && !player.lavaWet && !player.honeyWet && !player.shimmerWet
            && InWater(player.Center + new Vector2(0f, 8f)) && SwampWater.Contains(player.Center);

        // Хватает ли разгона: сначала гасит вода, потом над поверхностью тянет вниз
        private bool CanReach(Player target, Vector2 from)
        {
            Vector2 to = target.Center - from;
            float distance = to.Length();
            if (distance > MaxReach || !Collision.CanHitLine(from - NPC.Size * 0.5f, NPC.width, NPC.height, target.position, target.width, target.height))
                return false;

            float waterPath = WaterPathTo(from, target.Center);
            float exitSpeed = LungeSpeed - WaterDrag * waterPath;
            if (exitSpeed < MinExitSpeed)
                return false;
            if (InWater(target.Center))
                return true;

            float height = SurfaceY() - target.Center.Y;
            float airPath = distance - waterPath;
            float energy = exitSpeed * exitSpeed / AirGravity;
            return energy * 0.5f >= height && energy >= airPath;
        }

        private float WaterPathTo(Vector2 from, Vector2 point)
        {
            Vector2 to = point - from;
            float distance = to.Length();
            if (InWater(point) || to.Y >= -1f)
                return distance;

            float depth = Math.Max(0f, from.Y - SurfaceY());
            return Math.Min(distance, depth * distance / -to.Y);
        }

        private void Swim(Vector2 goal, float speed, float response = WaterResponse)
        {
            Vector2 desired = goal - NPC.Center;
            if (desired.Length() > speed)
                desired = desired.SafeNormalize(Vector2.Zero) * speed;
            NPC.velocity += (desired - NPC.velocity) * response;
        }

        private void FaceTarget(Player target)
        {
            NPC.direction = target.Center.X >= NPC.Center.X ? 1 : -1;
        }

        private void TiltWithSwim()
        {
            float tilt = MathHelper.Clamp(NPC.velocity.Y * NPC.direction * 0.2f, -0.25f, 0.25f);
            NPC.rotation = MathHelper.Lerp(NPC.rotation, tilt, 0.08f);
        }

        private static bool InWater(Vector2 point)
        {
            Tile tile = Framing.GetTileSafely(point.ToTileCoordinates());
            return tile.LiquidAmount > 0 && tile.LiquidType == LiquidID.Water
                && point.Y % 16f >= 16f * (1f - tile.LiquidAmount / 255f);
        }

        private float SurfaceY()
        {
            Point tile = NPC.Center.ToTileCoordinates();
            int y = tile.Y;
            for (int i = 0; i < 80 && Framing.GetTileSafely(tile.X, y - 1).LiquidAmount > 0; i++)
                y--;
            return y * 16f + 16f * (1f - Framing.GetTileSafely(tile.X, y).LiquidAmount / 255f);
        }

        private void Ripple(float impulse, int halfWidth, int droplets = 0)
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            SwampWaterSurface.Poke(NPC.Center.X, impulse, halfWidth);
            float surface = SurfaceY();
            for (int i = 0; i < droplets; i++)
            {
                Dust.NewDust(new Vector2(NPC.Center.X - 30f, surface - 4f), 60, 4, ModContent.DustType<SwampSplash>(),
                    Main.rand.NextFloat(-1f, 1f), Main.rand.NextFloat(-3f, -1f));
            }
        }

        // Морда показалась — пузыри; поджалась под водой — тоже; рывок — свист и щелчок челюстей;
        // вцепилась — хруст; промахнулась — пасть щёлкает впустую
        private void PhaseSounds()
        {
            Phase was = _heardPhase;
            _heardPhase = State;
            if (was == State || Main.netMode == NetmodeID.Server)
                return;

            switch (State)
            {
                case Phase.Peek:
                    SoundEngine.PlaySound(SoundID.Item85 with { Volume = 0.3f, Pitch = -0.2f, PitchVariance = 0.15f, MaxInstances = 3 }, NPC.Center);
                    break;
                case Phase.Coil:
                    SoundEngine.PlaySound(SoundID.Item85 with { Volume = 0.3f, Pitch = -0.5f, PitchVariance = 0.15f, MaxInstances = 3 }, NPC.Center);
                    break;
                case Phase.Lunge:
                    SoundEngine.PlaySound(SoundID.Item1 with { Volume = 0.6f, Pitch = 0.5f, PitchVariance = 0.1f }, NPC.Center);
                    SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Volume = 0.4f, Pitch = 0.7f }, NPC.Center);
                    break;
                case Phase.Latch:
                    SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Volume = 0.75f, Pitch = 0.45f }, NPC.Center);
                    SoundEngine.PlaySound(SoundID.Item2 with { Volume = 0.5f, Pitch = -0.3f }, NPC.Center);
                    break;
                case Phase.Recover when was == Phase.Latch: // стряхнули
                    SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Volume = 0.45f, Pitch = 0.9f }, NPC.Center);
                    SoundEngine.PlaySound(SoundID.Item1 with { Volume = 0.45f, Pitch = 0.3f, PitchVariance = 0.1f }, NPC.Center);
                    break;
                case Phase.Recover when was == Phase.Lunge:
                    SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Volume = 0.35f, Pitch = 0.85f }, NPC.Center);
                    break;
            }
        }

        private void SurfaceCrossing(bool submerged)
        {
            bool crossed = submerged != _wasSubmerged;
            _wasSubmerged = submerged;
            if (!crossed)
                return;

            if (submerged && State == Phase.Lunge)
                NPC.velocity *= ReentryBrake;

            if (Main.netMode == NetmodeID.Server || NPC.velocity.Length() < 3f)
                return;

            SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.3f }, NPC.Center);
            SwampWaterSurface.Poke(NPC.Center.X, -1.4f, 5);
            for (int i = 0; i < 26; i++)
            {
                Dust.NewDust(new Vector2(NPC.Center.X - 40f, NPC.Center.Y - 8f), 80, 16, ModContent.DustType<SwampSplash>(),
                    Main.rand.NextFloat(-5f, 5f), Main.rand.NextFloat(-11f, -4f));
            }
        }

        public override void FindFrame(int frameHeight)
        {
            int frameTicks = State switch
            {
                Phase.Lurk => IdleFrameTicks,
                Phase.Lunge or Phase.Latch or Phase.Hunt => FastFrameTicks,
                _ => TenseFrameTicks
            };

            if (++NPC.frameCounter >= frameTicks)
            {
                NPC.frameCounter = 0;
                NPC.frame.Y = (NPC.frame.Y / frameHeight + 1) % LoopFrames * frameHeight;
            }
        }

        public override void HitEffect(NPC.HitInfo hit)
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            int count = NPC.life <= 0 ? 24 : 5;
            for (int i = 0; i < count; i++)
            {
                Dust.NewDust(NPC.position, NPC.width, NPC.height, DustID.Blood,
                    hit.HitDirection, -1f);
            }

            // Кадр рисует ваниль: середина кадра на 14 px выше низа хитбокса (DrawOffsetY 6), повёрнут
            // на NPC.rotation, PNG смотрит влево
            if (NPC.life <= 0)
                BodyGores.Burst(NPC, "SwampPiranha", BodyGores.SwampPiranha,
                    new Vector2(NPC.Center.X, NPC.Bottom.Y - 14f + NPC.gfxOffY), new Vector2(34f, 24f), 68,
                    NPC.spriteDirection == 1, hit, NPC.rotation);
        }
    }
}
