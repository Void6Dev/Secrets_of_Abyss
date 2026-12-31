using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.UI;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Biomes;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // ==========================================================================================
    //  «ЯРОСТЬ ОКЕАНА» — океан принадлежит королю, и уходить из него нарушителю он не даёт.
    //
    //  Идея: покинув воду, игрок не получает удобную сушу под ноги, а провоцирует древнюю тварь.
    //  Король перестаёт драться «по правилам»: он неуязвим, не тратит обычные атаки и занят
    //  ровно одним — тараном, захватом и броском загнать игрока обратно в свои владения.
    //
    //  Порядок: игрок вышел → предупреждение (RageWarnTicks) → если не вернулся, состояние
    //  OceanRage: разгорание ауры → охота → таран/захват → вернулся в океан → угасание → обычный AI.
    //
    //  Аура — второй проход шейдера SoADev:CrabRage по силуэту КАЖДОЙ части (см. DrawRageOverlay),
    //  поэтому светятся панцирь, ноги, клешни и корона одинаково.
    //  Решения о входе и выходе принимает только сервер: биомные флаги удалённых игроков
    //  на чужих клиентах недостоверны.
    // ==========================================================================================
    public partial class King_crab
    {
        // ---------- ТЕРРИТОРИЯ ----------
        private const int RageWarnTicks = 150;             // 2.5 с предупреждения перед вспышкой
        private const float TerritoryGraceRadius = 900f;   // запас вокруг «дома»: ярость не мигает на границе
        private const int TideOceanEdgeTiles = 380;        // ширина океана у края мира (как в NobodysShoreBiome)

        // ---------- ПЕРЕХОД ----------
        private const int RageIgniteTicks = 45;            // 0.75 с разгорания ауры
        private const int RageCalmTicks = 40;              // и столько же на угасание
        // Фоновый гул, пока король в ярости. Был 2.2 каждые 8 тиков и ещё сверху каждый тик в
        // стадиях: экран трясло всё состояние, и уворачиваться от тарана было труднее, чем надо
        private const float RageShake = 1.5f;
        private const int RageShakeInterval = 16;

        // ---------- ОХОТА ----------
        private const int RageHuntMaxTicks = 90;           // сколько сближается, прежде чем броситься
        private const float RageChaseSpeed = 9.5f;         // скорость преследования
        private const float RageChaseAccel = 0.45f;
        private const float RageFlankOffset = 150f;        // насколько заходит с суши, отрезая путь от океана
        private const float RageChaseDeadzone = 20f;       // мёртвая зона у цели, чтобы не топтался на месте

        // ---------- ОБХОД ПРЫЖКОМ ----------
        // Нужен, когда король ближе к воде, чем игрок: таранить в сторону океана бессмысленно,
        // пока нарушитель НЕ отрезан от воды, поэтому король перепрыгивает его и заходит с суши
        private const int RageFlankMaxTicks = 90;          // предохранитель на прыжок
        private const float RageFlankSpeed = 13f;          // горизонталь обходного прыжка
        private const float RageFlankLaunch = 15f;         // и его высота
        private const float RageFlankSteer = 0.45f;        // подруливание в воздухе

        // ---------- ТАРАН ----------
        private const float RageChargeRange = 700f;        // дальше этого таран не добьёт — сначала сближаемся
        private const int RageChargeWindupTicks = 22;
        private const int RageRamTicks = 42;
        private const float RageRamSpeed = 18f;
        private const float RageRamPush = 17f;             // как далеко отбрасывает тараном
        private const float RageRamLift = 7f;

        // ---------- ЗАХВАТ И БРОСОК ----------
        private const float RageGrabRange = 200f;          // с какой дистанции хватает
        private const int RageGrabHoldTicks = 45;          // сколько держит в клешне
        private const float RageGrabHoldX = 150f;          // где именно держит (от центра тела)
        private const float RageGrabHoldY = -35f;
        private const float RageThrowSpeed = 24f;          // сила броска в сторону океана
        private const float RageThrowLift = 10f;           // и подъём в дуге
        // Без паузы после броска король хватает игрока снова на следующем же тике —
        // тот ещё не успел отлететь из зоны захвата, и бросок гасится повторным захватом
        private const int RageGrabCooldownTicks = 90;

        private const int RageRecoverTicks = 26;
        private const float RageContactPush = 13f;         // отталкивание при обычном касании
        private const int RageContactCooldownTicks = 20;   // чтобы касание не толкало каждый тик

        // Единственный урон всего состояния: король ранит нарушителя ровно один раз — броском.
        // Число фиксированное и по режимам сложности не масштабируется: это не атака, а расплата
        private const int RageThrowDamage = 75;

        // ---------- АУРА ----------
        private const float RageAuraGlowSize = 1.55f;      // диаметр внешнего свечения (доля ширины NPC)
        private const float RageAuraGlowAlpha = 0.5f;
        private const int RageParticleInterval = 3;        // как часто сыплются красные искры

        // ---------- ПОДСТАДИИ ----------
        private const float RageSubIgnite = 0f;   // остановился, аура разгорается
        private const float RageSubHunt = 1f;     // заходит между игроком и сушей
        private const float RageSubCharge = 2f;   // замах тарана
        private const float RageSubRam = 3f;      // сам таран
        private const float RageSubGrab = 4f;     // держит игрока в клешне
        private const float RageSubCalm = 5f;     // аура гаснет, возврат в обычный AI
        private const float RageSubFlank = 6f;    // прыжком заходит за спину, отрезая путь от воды

        // ---------- СОСТОЯНИЕ ----------
        private int _territoryWarnTimer;  // тикает, пока игрок вне владений (только сервер)
        private bool _territoryWarned;    // предупреждение уже показано — не спамим в чат
        private int _rageGrabCooldown;    // пауза после броска, иначе захват зацикливается
        private int _rageContactCooldown; // пауза между толчками, иначе касание толкает каждый тик
        private float _homeX;             // где король вышел в бой: это и есть «его вода»
        private float _rageAura;          // 0..1, косметика: считается на каждом клиенте из State

        private bool InOceanRage => State == CrabState.OceanRage;

        #region Территория

        // Владения короля: океан, Ничей берег и запас вокруг точки, где начался бой
        private bool InTerritory(Player player)
        {
            if (player.ZoneBeach || player.InModBiome<NobodysShoreBiome>())
                return true;

            // Ничей берег — это океан у края мира. Проверяем по мировым данным, а не только
            // по биомному флагу: решение принимает сервер, а модовые флаги игрока туда
            // доезжают не так надёжно, как OceanSide, который сам живёт в мире
            int side = NobodysShoreWorldData.OceanSide;
            int tileX = (int)(player.Center.X / 16f);
            if ((side == -1 && tileX < TideOceanEdgeTiles)
                || (side == 1 && tileX > Main.maxTilesX - TideOceanEdgeTiles))
                return true;

            return Math.Abs(player.Center.X - _homeX) <= TerritoryGraceRadius;
        }

        // Куда гнать нарушителя: к воде, из которой король вышел
        private int OceanDirection(Player player)
        {
            int dir = Math.Sign(_homeX - player.Center.X);
            return dir == 0 ? -NPC.spriteDirection : dir;
        }

        // Сторож территории. Крутится поверх обычного AI и не трогает его состояния:
        // либо копит предупреждение, либо переводит короля в OceanRage
        private void UpdateTerritoryWatch(Player target)
        {
            if (_homeX == 0f)
                _homeX = NPC.Center.X; // первая же мысль короля — где его вода

            // Решает только сервер: у клиентов нет достоверных биомных флагов чужих игроков.
            // Клиенты лишь докручивают присланный счётчик, чтобы пульс виньетки нарастал
            // плавно, а не рывками между синхронизациями.
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                if (_territoryWarnTimer > 0 && _territoryWarnTimer < RageWarnTicks)
                    _territoryWarnTimer++;
                return;
            }
            if (InOceanRage || State == CrabState.Dying)
                return;

            // Из-под земли король владения не сторожит. Раньше ярость входила прямо посреди
            // подкопа или боя свиты (до 90 с на глубине): BeginOceanRage возвращал столкновения
            // туше в толще грунта, и король там застревал, а бой со свитой обрывался.
            // Выберется наружу — начнёт отсчёт заново, с предупреждением
            if (PassingThroughTiles || InTerritory(target))
            {
                ResetTerritoryWarning();
                return;
            }

            _territoryWarnTimer++;

            // Нарушитель видит стрелку к воде и тающую полосу (DrawRageWarning)
            if (!_territoryWarned)
            {
                _territoryWarned = true;
                NPC.netUpdate = true;
            }

            if (_territoryWarnTimer >= RageWarnTicks)
                BeginOceanRage();
        }

        private void ResetTerritoryWarning()
        {
            // Сброс обязан уехать по сети: иначе у клиента счётчик так и останется
            // ненулевым и виньетка будет пульсировать до конца боя
            if (_territoryWarnTimer > 0)
                NPC.netUpdate = true;
            _territoryWarnTimer = 0;
            _territoryWarned = false;
        }

        private void BeginOceanRage()
        {
            _territoryWarnTimer = 0;
            _territoryWarned = false;

            // Под землёй сюда не попадаем (см. UpdateTerritoryWatch), так что столкновения
            // уже на месте; строка — страховка на случай нового стейта, забывшего о них
            NPC.noTileCollide = false;
            EnterState(CrabState.OceanRage, RageIgniteTicks, RageSubIgnite);
        }

        #endregion

        #region Ярость: конечный автомат

        private void AIOceanRage(Player target)
        {
            if (_rageGrabCooldown > 0)
                _rageGrabCooldown--;

            // Вернулся в воду — гасим ярость с любой стадии, кроме уже начатого угасания
            if (SubState != RageSubCalm && Main.netMode != NetmodeID.MultiplayerClient
                && InTerritory(target))
            {
                ReleasePlayer(target);
                EnterSubState(RageSubCalm, RageCalmTicks);
                return;
            }

            RageAmbience();
            RageContactCheck(target);

            switch (SubState)
            {
                case RageSubIgnite: RageIgnite(); break;
                case RageSubHunt: RageHunt(target); break;
                case RageSubCharge: RageCharge(target); break;
                case RageSubRam: RageRam(target); break;
                case RageSubGrab: RageGrab(target); break;
                case RageSubFlank: RageFlank(target); break;
                default: RageCalm(); break;
            }
        }

        // 1. Вспышка: король встаёт как вкопанный, туша наливается энергией
        private void RageIgnite()
        {
            ApplyGravity();
            Brake();

            if (EveryTicks(4))
                ScreenRumble(RageShake * 1.4f);

            if (Timer > 0f)
                return;

            // Удары сердца и финальная вспышка — на метках клипа rage_ignite (OnRageHeartBeat, OnRageFlare)
            EnterSubState(RageSubHunt, RageHuntMaxTicks);
        }

        // 2. Охота: заходит со стороны суши, отрезая нарушителю путь от океана
        private void RageHunt(Player target)
        {
            ApplyGravity();

            int oceanDir = OceanDirection(target);
            // Встаём НЕ на игрока, а за него: тогда таран идёт точно в сторону воды
            float anchorX = target.Center.X - oceanDir * RageFlankOffset;
            RageChase(anchorX);

            FaceTarget(target);

            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            // Дотянулся — хватает. Сразу после броска захват заперт кулдауном,
            // иначе король выдернет игрока обратно, не дав тому отлететь
            if (_rageGrabCooldown <= 0 && NPC.Distance(target.Center) < RageGrabRange)
            {
                EnterSubState(RageSubGrab, RageGrabHoldTicks);
                return;
            }

            // Таранить имеет смысл, ТОЛЬКО когда нарушитель отрезан от воды: он должен быть
            // между королём и океаном. Иначе таран в сторону моря уходит прочь от игрока
            bool cutOff = Math.Sign(target.Center.X - NPC.Center.X) == oceanDir;
            float distX = Math.Abs(target.Center.X - NPC.Center.X);

            if (cutOff && distX < RageChargeRange)
            {
                EnterSubState(RageSubCharge, RageChargeWindupTicks);
                return;
            }

            // Зайти по земле не вышло — перепрыгиваем игрока и отрезаем его от воды
            if (Timer <= 0f)
                BeginFlankLeap(target);
        }

        // 2б. Обходной прыжок: тяжёлый скачок за спину игрока, на сторону суши
        private void BeginFlankLeap(Player target)
        {
            int oceanDir = OceanDirection(target);
            float anchorX = target.Center.X - oceanDir * RageFlankOffset;
            int leapDir = Math.Sign(anchorX - NPC.Center.X);
            if (leapDir == 0)
                leapDir = -oceanDir;

            NPC.velocity.X = leapDir * RageFlankSpeed;
            NPC.velocity.Y = -RageFlankLaunch;
            NPC.direction = NPC.spriteDirection = leapDir;

            EnterSubState(RageSubFlank, RageFlankMaxTicks); // звук и песок толчка — OnStageEntered
        }

        private void RageFlank(Player target)
        {
            ApplyGravity();

            int oceanDir = OceanDirection(target);
            float anchorX = target.Center.X - oceanDir * RageFlankOffset;

            // В воздухе подруливаем к точке за игроком, но мягко — прыжок должен читаться
            int steer = Math.Sign(anchorX - NPC.Center.X);
            NPC.velocity.X = MathHelper.Clamp(NPC.velocity.X + steer * RageFlankSteer,
                -RageFlankSpeed, RageFlankSpeed);

            SpawnRageSparks(2);

            if (!Landed() && Timer > 0f)
                return;

            TriggerImpactRing(NPC.Bottom, 280f, 24f, 1f);
            SpawnSandBurst(NPC.Bottom - new Vector2(90f, 8f), 180, 12, 22, 4f, 2f, 8f);
            ScreenPunch(5f, 16);
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.05f }, NPC.Bottom);
            EnterSubState(RageSubHunt, RageHuntMaxTicks);
        }

        // 3. Замах тарана: приседает, разворачивается в сторону воды
        private void RageCharge(Player target)
        {
            ApplyGravity();
            Brake();
            FaceTarget(target);

            if (EveryTicks(4))
                SpawnSandBurst(NPC.Bottom - new Vector2(90f, 6f), 180, 10, 4, 3f, 1f, 4f);

            if (Timer > 0f)
                return;

            int oceanDir = OceanDirection(target);
            NPC.velocity.X = oceanDir * RageRamSpeed;
            NPC.velocity.Y = -4f;
            NPC.direction = NPC.spriteDirection = oceanDir;
            SoundEngine.PlaySound(CrabSounds.KingBark with { Pitch = -0.1f }, NPC.Center);
            EnterSubState(RageSubRam, RageRamTicks);
        }

        // 4. Таран: идёт тяжёлым тараном к воде, сшибая всё на пути
        private void RageRam(Player target)
        {
            ApplyGravity();

            int oceanDir = OceanDirection(target);
            // Держим ход: гравитация и трение не должны съедать разгон
            NPC.velocity.X = MathHelper.Lerp(NPC.velocity.X, oceanDir * RageRamSpeed, 0.15f);

            PloughGround();
            if (EveryTicks(4))
                ScreenRumble(RageShake * 1.2f);

            bool wall = NPC.collideX;
            if (wall)
            {
                TriggerImpactRing(NPC.Center, 300f, 24f, 1f);
                Vector2 at = NPC.Center + new Vector2(NPC.spriteDirection * NPC.width * 0.5f, 0f);
                Feel(Tier.Heavy, new Vector2(-NPC.spriteDirection, 0f));
                SandImpact(at, Tier.Heavy, -NPC.spriteDirection);
                SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.3f }, at);
                SoundEngine.PlaySound(CrabSounds.ShellEmerge, at);
                ShockBody(new Vector2(-NPC.spriteDirection * 10f, 0f), 2.5f);
                NPC.velocity.X = 0f;
            }

            if (!wall && Timer > 0f)
                return;

            EnterSubState(RageSubHunt, RageRecoverTicks + RageHuntMaxTicks);
        }

        // 5. Захват: держит нарушителя в клешне и швыряет в сторону океана
        private void RageGrab(Player target)
        {
            ApplyGravity();
            Brake();

            // Контактный урон в ярости обнулён целиком (см. UpdateStats), отдельно снимать нечего

            Vector2 grip = FacingToWorld(new Vector2(RageGrabHoldX, RageGrabHoldY));
            HoldPlayer(target, grip);

            if (EveryTicks(RageParticleInterval))
                SpawnRageSparks(5, grip);
            if (EveryTicks(4))
                ScreenRumble(RageShake);

            if (Timer > 0f)
                return;

            // Бросок: по дуге в сторону воды. Кулдаун обязателен — без него охота
            // подхватывает ещё не улетевшего игрока и захват зацикливается
            int oceanDir = OceanDirection(target);
            _rageGrabCooldown = RageGrabCooldownTicks;
            ShovePlayer(target, new Vector2(oceanDir * RageThrowSpeed, -RageThrowLift));
            HurtPlayerFlat(target, RageThrowDamage, oceanDir); // единственный урон всей ярости

            TriggerImpactRing(grip, 260f, 22f, 1f);
            ScreenPunch(7f, 20, new Vector2(oceanDir, -0.4f));
            SpawnRageSparks(30, grip);
            SoundEngine.PlaySound(CrabSounds.KingClawSwing with { Pitch = -0.4f }, NPC.Center);
            if (!Main.dedServ)
            {
                PlayClip("rage_throw", once: true); // раньше игрок улетал, а краб стоял в позе захвата
                HitStop(8);                          // кульминация — она заслуживает паузы
            }
            EnterSubState(RageSubHunt, RageRecoverTicks + RageHuntMaxTicks);
        }

        // 6. Угасание: энергия сходит, король снова уязвим и дерётся как обычно
        private void RageCalm()
        {
            ApplyGravity();
            Brake();

            if (Timer <= 0f)
                ReturnToScuttle();
        }

        // Сближение в ярости: разгон плавный и тяжёлый — король наваливается, а не дёргается
        private void RageChase(float targetX)
        {
            float dx = targetX - NPC.Center.X;
            if (Math.Abs(dx) < RageChaseDeadzone)
            {
                Brake();
                return;
            }

            int dir = Math.Sign(dx);
            NPC.velocity.X = MathHelper.Clamp(NPC.velocity.X + dir * RageChaseAccel,
                -RageChaseSpeed, RageChaseSpeed);
        }

        // Фоновые эффекты ярости: гул камеры и красные искры с туши
        private void RageAmbience()
        {
            if (SubState == RageSubCalm)
                return;

            if (Main.GameUpdateCount % RageShakeInterval == 0)
                ScreenRumble(RageShake);
        }

        #endregion

        #region Работа с игроком

        // Физику игрока считает только его собственный клиент — на остальных машинах
        // менять его скорость бесполезно и вредно (рывки и рассинхрон)
        private static void ShovePlayer(Player player, Vector2 velocity)
        {
            if (player.whoAmI != Main.myPlayer)
                return;
            player.velocity = velocity;
        }

        private static void HoldPlayer(Player player, Vector2 worldPos)
        {
            if (player.whoAmI != Main.myPlayer)
                return;
            player.Center = worldPos;
            player.velocity = Vector2.Zero;
            player.fallStart = (int)(player.position.Y / 16f); // чтобы после броска не убиться об падение
        }

        // Отпускаем, если ярость кончилась прямо во время захвата
        private void ReleasePlayer(Player player)
        {
            if (SubState != RageSubGrab)
                return;
            _rageGrabCooldown = RageGrabCooldownTicks;
            ShoveReleased(player);
        }

        private void ShoveReleased(Player player)
            => ShovePlayer(player, new Vector2(OceanDirection(player) * RageThrowSpeed * 0.5f, -RageThrowLift));

        // Толчок при касании туши в ярости — всегда в сторону воды
        private void RageShoveOnContact(Player target)
        {
            int oceanDir = OceanDirection(target);
            float push = SubState == RageSubRam ? RageRamPush : RageContactPush;
            float lift = SubState == RageSubRam ? RageRamLift : RageRamLift * 0.6f;
            ShovePlayer(target, new Vector2(oceanDir * push, -lift));
        }

        // Столкновение считаем САМИ. В ярости NPC.damage == 0, а ваниль вообще не проверяет
        // касание таких NPC (Player.Update отбрасывает damage <= 0), поэтому ни OnHitPlayer,
        // ни толчок к воде без этой проверки не сработали бы — а толчок и есть смысл состояния.
        private void RageContactCheck(Player target)
        {
            if (_rageContactCooldown > 0)
            {
                _rageContactCooldown--;
                return;
            }
            // В захвате игрок и так притянут к клешне, толкать его оттуда нечем
            if (SubState is RageSubGrab or RageSubCalm || !NPC.Hitbox.Intersects(target.Hitbox))
                return;

            _rageContactCooldown = RageContactCooldownTicks;
            RageShoveOnContact(target);

            // Урона нет, поэтому у толчка обязана быть своя отдача — иначе он читается как баг
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Volume = 0.5f }, NPC.Center);
            SpawnRageSparks(12, target.Center);
            ScreenPunch(2.5f, 10, new Vector2(OceanDirection(target), -0.3f));
        }

        // Фиксированный урон игроку. Наносим только на его собственной машине — как и толчок:
        // на остальных клиентах чужое здоровье менять бесполезно и вредно.
        // Урон не масштабируется по режиму сложности: это одно конкретное число.
        private void HurtPlayerFlat(Player player, int damage, int hitDirection)
        {
            if (player.whoAmI != Main.myPlayer || player.dead)
                return;
            player.Hurt(PlayerDeathReason.ByNPC(NPC.whoAmI), damage, hitDirection);
        }

        #endregion

        #region Визуал

        // Красные искры с туши. worldPos не задан — сыплем по всему габариту босса
        private void SpawnRageSparks(int count, Vector2? worldPos = null)
        {
            if (Main.netMode == NetmodeID.Server)
                return;

            for (int i = 0; i < count; i++)
            {
                Dust d = worldPos.HasValue
                    ? Dust.NewDustPerfect(worldPos.Value + Main.rand.NextVector2Circular(30f, 30f),
                        Main.rand.NextBool(3) ? DustID.LifeDrain : DustID.RedTorch)
                    : Dust.NewDustDirect(NPC.position, NPC.width, NPC.height,
                        Main.rand.NextBool(3) ? DustID.LifeDrain : DustID.RedTorch);

                d.velocity = new Vector2(Main.rand.NextFloatDirection() * 2.5f, -Main.rand.NextFloat(1f, 5f));
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(1.1f, 2f);
            }
        }

        // Плавный разгон и спад ауры: цель диктует стадия, скорость — константы перехода.
        // Считается на каждом клиенте из синхронизированных State/SubState, по сети не шлём
        private void UpdateRageAura()
        {
            bool burning = InOceanRage && SubState != RageSubCalm;
            float step = burning ? 1f / RageIgniteTicks : -1f / RageCalmTicks;
            _rageAura = MathHelper.Clamp(_rageAura + step, 0f, 1f);
        }

        // Второй проход поверх уже нарисованного короля: сначала внешнее свечение вокруг
        // ключевых узлов, затем шейдер по силуэту всех частей разом
        private void DrawRageOverlay(SpriteBatch spriteBatch, Vector2 screenPos, Color drawColor)
        {
            float heat = Math.Max(_rageAura, _rageHeat);
            if (heat <= 0.01f || BurrowBuried)
                return;

            // Свечение бьётся в такт сердцу (UpdateRageBody), а не по постороннему синусу
            float intensity = heat * (0.72f + 0.28f * _heartPulse);

            // Внешняя аура: корпус, обе клешни и грунт под лапами
            SoAVfx.BeginAdditive(spriteBatch);
            Color glow = new Color(255, 45, 25) * (RageAuraGlowAlpha * intensity * MathHelper.Clamp(heat * 1.4f, 0f, 1f));
            glow.A = 0;
            float size = NPC.width * RageAuraGlowSize;

            SoAVfx.DrawTintedGlow(spriteBatch, AnimatedBodyCenter(), new Vector2(size), glow);
            SoAVfx.DrawTintedGlow(spriteBatch, FacingToWorld(new Vector2(ClawShoulderX, ClawShoulderY)),
                new Vector2(size * 0.5f), glow);
            SoAVfx.DrawTintedGlow(spriteBatch, FacingToWorld(new Vector2(-ClawShoulderX, ClawShoulderY)),
                new Vector2(size * 0.5f), glow);
            SoAVfx.DrawTintedGlow(spriteBatch, NPC.Bottom, new Vector2(size * 0.7f, size * 0.35f), glow);
            SoAVfx.EndAdditive(spriteBatch);

            // Энергия по силуэту: один Apply на батч — все части горят одинаково
            SoAVfx.BeginRageOverlay(spriteBatch, intensity, _heartPulse);
            _bodyOverlayPass = true;
            DrawLegs(spriteBatch, screenPos, Color.White);
            DrawBody(spriteBatch, screenPos, Color.White);
            DrawEyeStalks(screenPos, Color.White);
            DrawClawBack(spriteBatch, screenPos, Color.White);
            DrawClawFront(spriteBatch, screenPos, Color.White);
            DrawCrown(spriteBatch, screenPos, Color.White);
            _bodyOverlayPass = false;
            SoAVfx.EndAdditive(spriteBatch);
        }

        // ---------- ЯРОСТЬ КАК СОСТОЯНИЕ ТЕЛА ----------
        // Ярость — не красный фильтр: туша садится ниже и шире, дышит чаще, из пасти идёт жар,
        // сердце толкает всё тело, и в такт ему разгораются прожилки панциря.
        // В агонии (25%) то же самое слабее: король держится из последних сил.
        private const float RageHeatRate = 0.08f;
        private const float DesperateHeat = 0.28f;
        private const float HeartRateCalm = 0.075f;    // рад за тик при слабом жаре
        private const float HeartRateRage = 0.17f;     // и в полной ярости
        private const float HeartPulseDecay = 0.86f;

        private float _rageHeat;     // 0..1: насколько тело охвачено яростью
        private float _heartPhase;
        private float _heartPulse;   // 0..1: только что ударило сердце

        private void UpdateRageBody()
        {
            float goal = Math.Max(_rageAura, Desperate && State != CrabState.Dying ? DesperateHeat : 0f);
            _rageHeat = MathHelper.Lerp(_rageHeat, goal, RageHeatRate);
            _heartPulse *= HeartPulseDecay;

            if (_rageHeat < 0.05f || BurrowBuried)
                return;

            // Между ударами сердца с панциря тянется ровный поток углей — тем гуще, чем сильнее жар
            if (_rageHeat > 0.45f && EveryTicks(3))
                EmitEmbers(1, 2.1f);

            _heartPhase += MathHelper.Lerp(HeartRateCalm, HeartRateRage, _rageHeat);
            if (_heartPhase < MathHelper.TwoPi)
                return;
            _heartPhase -= MathHelper.TwoPi;
            HeartBeat(0.55f + 0.45f * _rageHeat);
        }

        // Удар сердца: толчок вниз, панцирь звенит, с туши срываются угольки, свет пульсирует
        private void HeartBeat(float strength)
        {
            if (Main.dedServ)
                return;
            _heartPulse = 1f;
            ShockBody(new Vector2(0f, 1.6f * strength), 1.7f * strength);
            EmitEmbers((int)(2f + 9f * _rageHeat * strength), 2.6f);
            SoAParticles.AddLight(AnimatedBodyCenter(), RageLightColor, 1.1f * strength, 10);
        }

        // Метка клипа rage_ignite: три удара сердца, каждый громче и ярче прошлого
        private int _igniteBeat;

        private void OnRageHeartBeat()
        {
            _igniteBeat = Math.Min(_igniteBeat + 1, 3);
            float strength = 0.4f + 0.3f * _igniteBeat;
            HeartBeat(strength);
            TriggerImpactRing(AnimatedBodyCenter(), 180f + 90f * _igniteBeat, 18f, 1f);
            ScreenPunch(1.5f + _igniteBeat, 8 + 2 * _igniteBeat, Vector2.UnitY);
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.9f + 0.1f * _igniteBeat, Volume = 0.35f + 0.1f * _igniteBeat }, NPC.Center);
        }

        // Метка клипа rage_ignite: рёв и выброс. Туша с этого момента другая
        private void OnRageFlare()
        {
            _igniteBeat = 0;
            Feel(Tier.Heavy, -Vector2.UnitY);
            Vector2 center = AnimatedBodyCenter();
            TriggerImpactRing(center, 460f, 30f, 1f);
            SpawnFlash(center, 520f, new Color(255, 90, 50), 5);
            SoAParticles.SpawnGlint(center, new Color(255, 170, 120), 260f, 16);
            EmitEmbers(40, 6f);
            SandImpact(NPC.Bottom, Tier.Medium);
            ImpactLight(center, RageLightColor, 2.6f, 26);
            ScreenWaveFollow(0.6f, 36f);
            SoundEngine.PlaySound(CrabSounds.KingRoar with { Pitch = -0.2f }, NPC.Center);
        }

        // Выдох на угасании: из пасти и с панциря сходит пар
        private void OnRageSteam()
        {
            if (Main.dedServ)
                return;
            Color steam = new(235, 225, 225);
            Vector2 mouth = AnimatedFacingToWorld(new Vector2(0f, 38f) * NPC.scale);
            for (int i = 0; i < 5; i++)
            {
                Vector2 velocity = new(Main.rand.NextFloatDirection() * 1.2f, -Main.rand.NextFloat(0.8f, 2.2f));
                SoAParticles.SpawnCloud(mouth + Main.rand.NextVector2Circular(30f, 10f), velocity, steam, 2, 0.55f, Main.rand.Next(34, 54), drag: 0.96f, gravity: -0.02f);
            }
            for (int i = 0; i < 6; i++)
            {
                Vector2 at = BodyLocalToWorld(new Vector2(Main.rand.NextFloat(-90f, 90f), -60f));
                SoAParticles.SpawnCloud(at, new Vector2(Main.rand.NextFloatDirection() * 0.6f, -1.1f), steam, 2, 0.4f, Main.rand.Next(30, 48), drag: 0.96f, gravity: -0.02f);
            }
            SoundEngine.PlaySound(SoundID.Item13 with { Pitch = -0.5f, Volume = 0.5f }, NPC.Center);
        }

        // ---------- ПРЕДУПРЕЖДЕНИЕ НА ЭКРАНЕ ----------
        // Отсчёт до ярости: у нарушителя над головой — стрелка к воде и тающая полоса-таймер,
        // и тикает нарастающий звон. Без затемнения экрана: бой идёт на светлом кадре
        private static readonly Color RageWarnColor = new(255, 90, 60);

        private bool LocalRageWarning => _territoryWarnTimer > 0 && !InOceanRage
                                         && NPC.target == Main.myPlayer && !Main.LocalPlayer.dead;

        // Из TickVisuals
        private void UpdateRageWarningFx()
        {
            if (!LocalRageWarning || _territoryWarnTimer % 30 != 1)
                return;
            float t = MathHelper.Clamp(_territoryWarnTimer / (float)RageWarnTicks, 0f, 1f);
            SoundEngine.PlaySound(SoundID.Tink with { Pitch = MathHelper.Lerp(-0.6f, 0.6f, t), Volume = 0.6f });
        }

        // Стрелка к воде и полоса-таймер. Раньше были мягким аддитивом в слое мира и терялись
        // на светлом песке и небе. Теперь — чёткие пиксели (клетка 2 px) с тёмной обводкой,
        // в слое интерфейса поверх мира (RageWarningLayer), видно на любом фоне
        private const int WarnCell = 2;
        private const int ArrowLength = 22;      // клеток: древко + наконечник
        private const int ArrowHead = 8;         // длина наконечника
        private const int ArrowHalfHeight = 7;   // полувысота наконечника
        private const int ArrowShaftHalf = 2;    // полутолщина древка
        private const int TimerCells = 30;
        private static readonly Color RageWarnHot = new(255, 236, 170);
        private static readonly Color RageWarnOutline = new(28, 6, 6);

        internal void DrawRageWarning(SpriteBatch sb)
        {
            if (!LocalRageWarning)
                return;
            Player me = Main.LocalPlayer;
            float t = MathHelper.Clamp(_territoryWarnTimer / (float)RageWarnTicks, 0f, 1f);
            // Фаза — от своего счётчика: общий, умноженный на растущее t, мигал бы как попало
            float pulse = 0.5f + 0.5f * (float)Math.Sin(_territoryWarnTimer * (0.15f + 0.175f * t));
            Color fill = Color.Lerp(RageWarnColor, RageWarnHot, pulse * (0.35f + 0.65f * t));
            float appear = MathHelper.Clamp(_territoryWarnTimer / 12f, 0f, 1f);

            // Стрелка сбоку от игрока, «толкается» в сторону воды
            int dir = OceanDirection(me);
            float nudge = MathF.Max(0f, (float)Math.Sin(Main.GameUpdateCount * 0.18f)) * 6f;
            Vector2 anchor = me.Center + new Vector2(dir * (40f + nudge), -44f) - Main.screenPosition;
            anchor = (anchor / WarnCell).Floor() * WarnCell;

            Texture2D px = TextureAssets.MagicPixel.Value;
            // Сначала обводка (каждая клетка, раздутая на клетку во все стороны), потом заливка
            for (int pass = 0; pass < 2; pass++)
            {
                Color c = (pass == 0 ? RageWarnOutline : fill) * appear;
                int grow = pass == 0 ? 1 : 0;
                for (int x = 0; x < ArrowLength; x++)
                {
                    int half = ArrowHalf(x);
                    if (half < 0)
                        continue;
                    // x считается от хвоста; для стрелки влево отражаем
                    int cx = dir > 0 ? x : -x;
                    var cell = new Rectangle((int)anchor.X + (cx - grow) * WarnCell, (int)anchor.Y + (-half - grow) * WarnCell,
                        (1 + 2 * grow) * WarnCell, (2 * half + 1 + 2 * grow) * WarnCell);
                    sb.Draw(px, cell, new Rectangle(0, 0, 1, 1), c);
                }
            }

            // Полоса-таймер над головой: тает к вспышке ярости
            int cells = (int)Math.Ceiling(TimerCells * (1f - t));
            Vector2 bar = ((me.Top - new Vector2(0f, 20f) - Main.screenPosition) / WarnCell).Floor() * WarnCell;
            int left = (int)bar.X - TimerCells * WarnCell / 2;
            sb.Draw(px, new Rectangle(left - WarnCell, (int)bar.Y - WarnCell, (TimerCells + 2) * WarnCell, 4 * WarnCell),
                new Rectangle(0, 0, 1, 1), RageWarnOutline * (0.85f * appear));
            if (cells > 0)
                sb.Draw(px, new Rectangle(left, (int)bar.Y, cells * WarnCell, 2 * WarnCell), new Rectangle(0, 0, 1, 1), fill * appear);
        }

        // Полувысота столбца стрелки в клетках (x от хвоста); -1 — пусто
        private static int ArrowHalf(int x)
        {
            int headStart = ArrowLength - ArrowHead;
            if (x < headStart)
                return ArrowShaftHalf;
            return Math.Max(0, ArrowHalfHeight * (ArrowLength - 1 - x) / (ArrowHead - 1));
        }

        #endregion
    }

    // Предупреждение о ярости — поверх мира, под интерфейсом
    public class RageWarningLayer : ModSystem
    {
        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            int at = layers.FindIndex(l => l.Name == "Vanilla: Entity Health Bars");
            if (at < 0)
                return;
            layers.Insert(at + 1, new LegacyGameInterfaceLayer("SoADev: King Crab Rage Warning", () =>
            {
                int type = ModContent.NPCType<King_crab>();
                foreach (NPC npc in Main.ActiveNPCs)
                {
                    if (npc.type == type && npc.ModNPC is King_crab king)
                        king.DrawRageWarning(Main.spriteBatch);
                }
                return true;
            }, InterfaceScaleType.Game));
        }
    }
}
