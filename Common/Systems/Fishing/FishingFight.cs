using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoA.Common.Config;
using SoA.Common.Graphics.Particles;
using SoA.Common.Players;

namespace SoA.Common.Systems.Fishing
{
    // Что рыба делает прямо сейчас. Warn — предупреждает о следующем манёвре (PendingMove)
    public enum FishMove : byte
    {
        Calm,
        Warn,
        Turn,
        Dash,
        Slack,
        Thrash,
    }

    // Вываживание. В ванилле подсечка сразу отдаёт улов; здесь она только сажает рыбу
    // на крючок, и дальше её надо вытащить. Над поплавком по дуге ходит стрелка — куда
    // тянуть рыбу. Зажатая ЛКМ тянет в сторону курсора от поплавка; курсор на стрелке —
    // полная сила, ближе к поплавку — слабее. Тяга по стрелке выбирает леску, мимо — отдаёт её рыбе
    // и раскаляет леску. Отпущенная кнопка даёт леске остыть, но рыба в это время уходит.
    //
    // Рыба то спокойно держит курс (стрелка чуть гуляет), то манёврирует, каждый раз
    // предупреждая заранее:
    //  - поворот: стрелка плавно уплывает на новое направление — его показывает призрачная
    //    стрелка, курсор надо вести следом. Хитрая рыба сначала дёргается в ложную сторону;
    //  - рывок: стрелка стоит, но рыба тянет изо всех сил и греет леску — курсор надо
    //    подтянуть ближе или отпустить кнопку;
    //  - бросок к берегу: вместо стрелки «||» — леску надо отпустить, рыба сама идёт
    //    навстречу. Кто тянет в этот момент, вырывает крючок у неё из губы;
    //  - метания: стрелка часто и резко мечется вокруг курса, за ней надо успевать.
    // Ближе к концу рыба делает последний рывок — разворот на другую сторону в рывке.
    // Какие манёвры рыба знает и насколько она сильна, решает ступень мира (FishingStage,
    // FishProfile): в начале игры рыба смирная, к концу — злая.
    // Раскалилась леска докрасна — лопнула, отдал всю леску — рыба ушла, вырвал крючок —
    // сорвалась. Вытащенную рыбу оценивают: «чисто» — тянул точно, «мастерски» — точно,
    // без проскальзываний и ни разу не раскалив леску. Чистая схватка может принести больше
    // одной вещи: мелочь ходит косяками, а на крючок цепляется ещё что-нибудь из того же
    // водоёма; мастерская — обязательно приносит добавку и иногда ящик этого водоёма.
    // Чистые схватки подряд складываются в серию (FishingFightPlayer).
    //
    // Подсечку не перехватываем, а узнаём по состоянию поплавка: ванильный код ставит
    // ai[0] = 1 и переносит улов из localAI[1] в ai[1]. Схватку ведёт владелец поплавка,
    // остальным через ExtraAI уходят флаг схватки, жар лески и нагрузка на удочку —
    // их видно у всех. Исход пишется в ванильные поля: ai[1] — что выловлено,
    // ai[0] = 2 — поплавок возвращается, и дальше всё как обычно, включая
    // ModifyCaughtFish и выдачу улова. Добавочный улов выдаётся тем же ванильным
    // способом, когда поплавок долетает до игрока
    public class FishingFight : GlobalProjectile
    {
        // Ванильный код поплавка: ai[0] = 1 — подсекли и сматывают, 2 — сматывание с всплеском
        private const float PulledState = 1f;
        private const float ReelInState = 2f;

        private const float StartProgress = 0.25f;
        private const int FirstCalmTicks = 60;
        private const int SettleTicks = 45;

        // Стрелка ходит по верхней полуокружности: от «влево» через «вверх» до «вправо».
        // Вниз не тянут — удилищем рыбу поднимают
        public const float MinAngle = MathF.PI;
        public const float MaxAngle = MathF.PI * 2f;

        // Курсор ближе мёртвой зоны не тянет; на радиусе стрелки тяга уже полная
        private const float PullDeadZone = 20f;
        public const float PullFullRange = 76f;
        private const float MinPullStrength = 0.25f;

        // Тяга засчитывается полностью в MatchDegrees от стрелки и сходит на нет ещё
        // через MatchFadeDegrees
        private const float MatchFadeDegrees = 36f;
        public const float GoodMatch = 0.6f;

        // Спокойная рыба покачивает стрелку туда-сюда
        private const float DriftDegrees = 15f;
        private const float DriftSpeed = 20f;
        private const int DriftRetargetTicks = 40;

        // Поворот: соседний — на 30-60°, крутой — на другую сторону, не меньше чем на 90°.
        // Финт — сначала в обратную сторону на 40-70°, потом к настоящей цели
        private const float NearTurnMin = 30f;
        private const float NearTurnMax = 60f;
        private const float FarTurnMin = 90f;
        private const float FeintMin = 40f;
        private const float FeintMax = 70f;
        private const int FeintTicks = 20;

        // Бросок к берегу предупреждает короче остальных манёвров, второй поворот подряд — тоже
        private const float SlackWarnShare = 0.5f;
        private const float ChainWarnShare = 0.6f;

        // Метания: стрелка каждые ThrashRetargetTicks прыгает в новую точку не дальше
        // ThrashDegrees от курса; кто тянет в этот миг, получает толчок в леску
        private const float ThrashDegrees = 32f;
        private const float ThrashSpeed = 320f;
        private const int ThrashRetargetTicks = 9;
        private const float ThrashJerkShare = 0.3f;

        // Последний рывок: разворот в рывке, когда выбрано больше 85% лески. Второй — у самого берега
        private const float FinalRunProgress = 0.85f;
        private const float SecondFinalRunProgress = 0.94f;
        private const float FinalRunWarnStretch = 1.5f;
        private const float FinalRunTurnBoost = 1.3f;
        private const float FinalRunDashStretch = 1.5f;

        private const float ReelSpeedWeight = 0.3f;
        private const float IdleLossSeconds = 4f;     // за сколько рыба уводит всю стартовую леску
        private const float DashLossFactor = 1.5f;
        private const float SlackGainShare = 0.6f;    // идущая к берегу рыба сама отдаёт леску

        // Нагрев лески за тик. Точная тяга в спокойной фазе греет меньше, чем леска успевает
        // остыть; греют рывки рыбы (FishProfile.DashHeat) и тяга мимо стрелки — поперёк
        // она раскаляет леску примерно за секунду
        private const float HeatBase = 0.002f;
        private const float HeatMiss = 0.012f;
        private const float CoolWhilePulling = 0.0025f;
        private const float CoolIdle = 0.008f;
        private const int SnapGraceTicks = 10;

        // Крючок: полная тяга во время броска к берегу вырывает его за 0.4 с, потом он
        // держится всё крепче, по полсилы в секунду
        private const float HookTearRate = 1f / 24f;
        private const float HookRegenRate = 0.5f / 60f;

        // Неразрывная леска на пределе проскальзывает: остывает, но отдаёт кусок
        private const float SlipHeat = 0.75f;
        private const float SlipLoss = 0.06f;

        // С какого жара леска светится, искрит, дымит и шипит
        public const float GlowHeat = 0.3f;
        private const float SparkHeat = 0.55f;
        private const float SmokeHeat = 0.85f;
        private const float SizzleHeat = 0.7f;
        private const int SizzleTicks = 24;

        // Нагрузка на удочку: без тяги она чуть согнута, на полной — до предела
        private const float SlackLoad = 0.15f;
        private const float PullLoadBase = 0.35f;
        private const float DashLoad = 0.2f;

        // Толчки в спокойной фазе: в среднем раз в две секунды
        private const int JerkChanceDenominator = 120;
        private const int JerkVisualTicks = 8;

        private const float FatigueRate = 0.001f;     // рыба устаёт, пока её тянут по стрелке
        private const float FatigueDashEase = 0.5f;
        private const float FatigueCalmStretch = 0.8f;

        // Оценка схватки для добавочного улова: 80% времени тянуть точно — уже отлично.
        // Чисто — от CleanGrade, мастерски — от MasterGrade, если леска ни разу не раскалилась
        private const float GradeStretch = 1.25f;
        private const float SlipGradePenalty = 0.75f;
        private const float CleanGrade = 0.55f;
        private const float MasterGrade = 0.85f;

        // Мастерский вылов: ящик этого водоёма с шансом от редкости рыбы. Бросков
        // FishingCheck несколько — ванильный клёв может и не случиться с первого раза
        private const float MasterCrateBase = 0.15f;
        private const float MasterCratePerTier = 0.05f;
        private const int ExtraRollAttempts = 8;

        private static readonly Color CleanColor = new(130, 235, 150);
        private static readonly Color MasterColor = new(255, 220, 90);

        private const float MaxBobberDistance = 900f;

        // Поплавок: на сколько подматывание подводит его к берегу и как он ныряет
        private const float ReelInShift = 0.5f;
        private const float SwimResponse = 0.06f;
        private const float AnchorResponse = 0.2f;
        private const float CalmWobble = 6f;
        private const float CalmRunShare = 0.35f;
        private const float SlackRunShare = 0.6f;
        private const float DashDip = 6f;
        private const float DiveDip = 4f;
        private const int NetSyncTicks = 6;
        private const int ReelClickTicks = 8;

        // Ванильная выдача улова: попап, переполненный инвентарь, ModifyCaughtFish —
        // всё как у основной рыбы. Если метод когда-нибудь переименуют, просто бросаем
        // предмет под ноги
        private static readonly Action<Projectile, Player, int> GiveCaughtItem = typeof(Projectile)
            .GetMethod("AI_061_FishingBobber_GiveItemToPlayer", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.CreateDelegate<Action<Projectile, Player, int>>();

        public override bool InstancePerEntity => true;

        public override bool AppliesToEntity(Projectile entity, bool lateInstantiation)
            => lateInstantiation && entity.bobber;

        public bool Fighting { get; private set; }
        public bool Dashing { get; private set; }
        public bool Pulling { get; private set; }
        public int CatchType { get; private set; }
        public FishTier Tier => _tier;
        public int Stage { get; private set; }
        public FishMove Move { get; private set; }
        public FishMove PendingMove { get; private set; }
        public bool FinalRun { get; private set; }
        public float Angle { get; private set; }
        public float TargetAngle { get; private set; }
        public float Progress { get; private set; }
        public float Heat { get; private set; }
        public float HookHold { get; private set; }
        public float Match { get; private set; }
        public float RodLoad { get; private set; }
        public float Fatigue { get; private set; }
        public float OverheatFraction { get; private set; }
        public bool Warning => Move == FishMove.Warn;
        public bool Slack => Move == FishMove.Slack;
        public bool Thrashing => Move == FishMove.Thrash;

        // Поклёвка до подсечки: над головой загорается «!»
        public bool Biting { get; private set; }
        public int BiteTicks { get; private set; }

        // Кончик удочки, откуда идёт леска; его считает отрисовка лески, искры летят от него
        public Vector2 LineTip { get; set; }

        // Точка на воде, от которой считается тяга и вокруг которой ходит стрелка: идёт за
        // поплавком, но без его ныряний и подёргиваний, чтобы стрелка не прыгала
        public Vector2 PullAnchor { get; private set; }

        private FishTier _biteTier;
        private FishTier _tier;
        private FishProfile _fish;
        private FishingRodStats _rod;
        private bool _shownFighting;
        private Vector2 _anchor;
        private float _awayDirection;
        private float _swimOffset;
        private float _realTarget;
        private bool _feinting;
        private bool _chained;
        private bool _redlined;
        private int _finalRuns;
        private float _thrashCenter;
        private int _moveTicks;
        private int _driftTicks;
        private int _jerkTicks;
        private int _overheatTicks;
        private int _goodTicks;
        private int _slips;
        private int _ticks;
        private int _strainTicks;
        private List<int> _extraCatches;

        // Единичный вектор тяги на экране: π — влево, 1.5π — вверх, 2π — вправо
        public static Vector2 ArrowVector(float angle) => new(MathF.Cos(angle), MathF.Sin(angle));

        public override void Load()
        {
            On_Projectile.FishingCheck += RememberBiteTier;
        }

        // Редкость броска живёт только внутри FishingCheck, а подсечка будет позже
        private static void RememberBiteTier(On_Projectile.orig_FishingCheck orig, Projectile self)
        {
            var fisher = Main.player[self.owner].GetModPlayer<FishingFightPlayer>();
            fisher.RolledTier = FishTier.None;
            orig(self);

            if (self.TryGetGlobalProjectile(out FishingFight fight))
                fight._biteTier = self.localAI[1] > 0f ? fisher.RolledTier : FishTier.None;
        }

        // Подсечка удалась, улов уже в ai[1], а всплеск ванильный ИИ ещё не сыграл.
        // Сорванную ванильным броском (1 из 7 без прочной лески) тоже превращаем в схватку:
        // рвать леску теперь решает игрок, а не кубик. Враги и Трюфельный червь сюда
        // не попадают — у них нет улова-предмета и броска редкости
        private int HookedCatch(Projectile bobber)
        {
            if (bobber.localAI[1] <= 0f)
                return 0;
            if (bobber.ai[0] == PulledState && bobber.ai[1] > 0f)
                return (int)bobber.ai[1];
            if (bobber.ai[0] == ReelInState && bobber.ai[1] < 0f && _biteTier != FishTier.None)
                return (int)bobber.localAI[1];
            return 0;
        }

        // Ящики и мусор вытаскиваются без схватки
        private static bool IsFightingCatch(int catchType)
        {
            if (!SoAClientConfig.Instance.FishingFights || catchType <= 0 || catchType >= ItemLoader.ItemCount)
                return false;
            if (ItemID.Sets.IsFishingCrate[catchType])
                return false;
            return ContentSamples.ItemsByType[catchType].rare != ItemRarityID.Gray;
        }

        // Если бросок редкости почему-то не записан, оцениваем рыбу по редкости предмета
        private static FishTier TierByRarity(int catchType) => ContentSamples.ItemsByType[catchType].rare switch
        {
            >= ItemRarityID.Pink => FishTier.Legendary,
            >= ItemRarityID.LightRed => FishTier.VeryRare,
            >= ItemRarityID.Orange => FishTier.Rare,
            >= ItemRarityID.Blue => FishTier.Uncommon,
            _ => FishTier.Common,
        };

        private void Begin(Projectile bobber, Player player, int catchType)
        {
            Fighting = true;
            Dashing = false;
            Pulling = false;
            CatchType = catchType;
            _tier = _biteTier != FishTier.None ? _biteTier : TierByRarity(catchType);
            Stage = FishingStage.Current;
            _fish = FishProfile.For(_tier, Stage);
            _rod = FishingRodStats.For(player);
            _awayDirection = bobber.Center.X >= player.Center.X ? 1f : -1f;

            // Сначала рыбу тянут вверх и прочь от воды
            Angle = _awayDirection > 0f ? MathF.PI * 1.25f : MathF.PI * 1.75f;
            TargetAngle = Angle;
            Move = FishMove.Calm;
            PendingMove = FishMove.Calm;
            FinalRun = false;
            Progress = StartProgress;
            Heat = 0f;
            HookHold = 1f;
            Match = 0f;
            RodLoad = SlackLoad;
            Fatigue = 0f;
            OverheatFraction = 0f;
            _anchor = bobber.Center;
            PullAnchor = bobber.Center;
            _swimOffset = 0f;
            _feinting = false;
            _chained = false;
            _redlined = false;
            _finalRuns = 0;
            _moveTicks = FirstCalmTicks;
            _driftTicks = 0;
            _jerkTicks = 0;
            _overheatTicks = 0;
            _goodTicks = 0;
            _slips = 0;
            _ticks = 0;
            _extraCatches = null;

            // ai[0] = 1: по нему повторные клики больше не трогают этот поплавок
            bobber.ai[0] = PulledState;
            bobber.ai[1] = 0f;
            bobber.localAI[1] = 0f;
            bobber.velocity = Vector2.Zero;
            bobber.netUpdate = true;

            SoundEngine.PlaySound(SoundID.SplashWeak, bobber.Center);
            Mod.Logger.Debug($"Fishing fight started: item {catchType}, tier {_tier}, stage {Stage}, rod {_rod}");
        }

        public override bool PreAI(Projectile projectile)
        {
            ShowOutcome(projectile);
            TrackBite(projectile);

            if (!Fighting && projectile.owner == Main.myPlayer)
            {
                int hooked = HookedCatch(projectile);
                if (hooked > 0 && IsFightingCatch(hooked))
                    Begin(projectile, Main.player[projectile.owner], hooked);
                else if (hooked > 0)
                    Mod.Logger.Debug($"Fishing fight skipped: item {hooked}, fights {SoAClientConfig.Instance.FishingFights}");
            }

            if (!Fighting)
                return true;

            projectile.timeLeft = 60;
            projectile.velocity = Vector2.Zero;
            Player player = Main.player[projectile.owner];

            if (projectile.owner == Main.myPlayer)
            {
                if (LostTheRod(projectile, player))
                {
                    Fighting = false;
                    projectile.Kill();
                    return false;
                }

                // Удочка смотрит на рыбу, куда бы ни шёл персонаж
                player.ChangeDir(projectile.Center.X >= player.Center.X ? 1 : -1);
                UpdateFight(projectile, player);
                if (Fighting)
                    MoveBobber(projectile, player);
            }

            if (Fighting)
                ShowStrain(projectile, player);
            return false;
        }

        // Поклёвка в ванилле: поплавок свободен (ai[0] = 0), а ai[1] отсчитывает окно
        // подсечки из минуса к нулю. ai[1] синхронизируется, так что видно всем
        private void TrackBite(Projectile bobber)
        {
            bool biting = !Fighting && bobber.ai[0] == 0f && bobber.ai[1] < 0f;
            if (biting && !Biting && bobber.owner == Main.myPlayer)
                SoundEngine.PlaySound(SoundID.MenuTick with { Pitch = 0.6f, Volume = 0.9f }, bobber.Center);

            BiteTicks = biting ? BiteTicks + 1 : 0;
            Biting = biting;
            if (biting)
                Main.player[bobber.owner].GetModPlayer<FishingRodMotion>().Nibble(BiteTicks);
        }

        // Начало и исход схватки видны у всех по флагу Fighting и улову в ai[1]: удочка
        // отвечает подсечкой, подъёмом вытащенной рыбы или хлёстом сорвавшейся лески
        private void ShowOutcome(Projectile bobber)
        {
            if (Fighting == _shownFighting)
                return;

            _shownFighting = Fighting;
            var motion = Main.player[bobber.owner].GetModPlayer<FishingRodMotion>();
            if (Fighting)
                motion.HookSet();
            else if (bobber.ai[1] > 0f)
                motion.Landed();
            else
                motion.Lost();
        }

        // Те же условия, при которых ванильный поплавок исчезает
        private static bool LostTheRod(Projectile bobber, Player player)
        {
            Item rod = player.HeldItem;
            bool anyColorBobber = bobber.type >= ProjectileID.FishingBobber && bobber.type <= ProjectileID.FishingBobberGlowingRainbow;
            return !FishingRodStats.IsRod(rod) || player.CCed || player.noItems || player.pulley || player.dead
                || (rod.shoot != bobber.type && !anyColorBobber);
        }

        private void UpdateFight(Projectile bobber, Player player)
        {
            FishProfile fish = _fish;
            FishingRodStats rod = _rod;
            _ticks++;

            AdvanceFish(bobber, fish, rod);
            float strength = ReadPull(player, fish, rod);

            // Подсекают кликом в сторону воды, а стрелка смотрит прочь от неё: пока курсор
            // переезжает, тяга мимо стрелки ещё не наказывается в полную силу
            float settle = MathF.Min(1f, _ticks / (float)SettleTicks);
            float loss = StartProgress / (IdleLossSeconds * 60f) * (Dashing ? DashLossFactor : 1f) * settle;
            float gain = (1f - StartProgress) / (fish.ReelSeconds * 60f) * (1f + (rod.ReelSpeed - 1f) * ReelSpeedWeight);

            if (Slack)
            {
                // Рыба идёт к берегу: отпустил — она сама отдаёт леску, тянешь — рвёшь ей губу
                if (Pulling)
                {
                    HookHold -= HookTearRate * strength;
                    Heat += strength * HeatBase / rod.LineStrength - CoolWhilePulling;
                }
                else
                {
                    Progress += gain * SlackGainShare;
                    Heat -= CoolIdle;
                }
            }
            else if (Pulling)
            {
                Progress += gain * strength * Match - loss * (1f - Match);

                // Рывок греет леску даже при точной тяге; уставшая рыба рвётся слабее
                float dashHeat = Dashing ? fish.DashHeat * (1f - FatigueDashEase * Fatigue) : 0f;
                float missHeat = HeatMiss * (1f - Match) * settle;
                Heat += strength * (HeatBase + missHeat + dashHeat) / rod.LineStrength - CoolWhilePulling;

                if (Match >= GoodMatch)
                {
                    _goodTicks++;
                    Fatigue = MathF.Min(1f, Fatigue + FatigueRate);
                }
            }
            else
            {
                Progress -= loss;
                Heat -= CoolIdle;
            }
            Heat = MathF.Max(0f, Heat);
            if (!Slack)
                HookHold = MathF.Min(1f, HookHold + HookRegenRate);

            RodLoad = Pulling ? PullLoadBase + (1f - PullLoadBase) * strength : SlackLoad;
            if (Dashing)
                RodLoad = MathF.Min(1f, RodLoad + DashLoad);

            // Прочная леска не рвётся: на пределе проскальзывает, остывая, но отдавая леску.
            // Обычная держится ещё чуть-чуть — успеешь отпустить, спасёшь
            int snapGrace = (int)(SnapGraceTicks * rod.Sensitivity);
            if (Heat >= 1f && player.accFishingLine)
            {
                Heat = SlipHeat;
                Progress -= SlipLoss;
                _slips++;
                _overheatTicks = 0;
                SoundEngine.PlaySound(SoundID.Item7 with { Pitch = -0.4f }, player.Center);
            }
            else if (Heat >= 1f)
            {
                Heat = 1f;
                _overheatTicks++;
                _redlined = true;
            }
            else
                _overheatTicks = 0;

            OverheatFraction = MathF.Min(1f, _overheatTicks / (float)snapGrace);

            if (Pulling && _ticks % ReelClickTicks == 0)
                SoundEngine.PlaySound(SoundID.MenuTick with { Volume = Match >= GoodMatch ? 0.4f : 0.2f, Pitch = Match - 0.5f }, player.Center);

            if (_overheatTicks > snapGrace)
                End(bobber, player, landed: false, "LineSnapped");
            else if (HookHold <= 0f)
                End(bobber, player, landed: false, "FishUnhooked");
            else if (Progress <= 0f || bobber.Distance(player.Center) > MaxBobberDistance)
                End(bobber, player, landed: false, "FishEscaped");
            else if (Progress >= 1f)
                End(bobber, player, landed: true, null);
        }

        // Тяга — это ЛКМ и курсор: направление от поплавка к курсору, сила — расстояние
        // от поплавка, полная на радиусе стрелки. Возвращает силу тяги и заодно решает,
        // насколько она попала в стрелку
        private float ReadPull(Player player, FishProfile fish, FishingRodStats rod)
        {
            Vector2 toCursor = Main.MouseWorld - PullAnchor;
            float reach = toCursor.Length();
            Pulling = player.controlUseItem && reach > PullDeadZone;
            if (!Pulling)
            {
                Match = 0f;
                return 0f;
            }

            float cos = Vector2.Dot(toCursor / reach, ArrowVector(Angle));
            float angle = MathF.Acos(MathHelper.Clamp(cos, -1f, 1f));
            float full = MathHelper.ToRadians(fish.MatchDegrees * rod.Sensitivity);
            float zero = full + MathHelper.ToRadians(MatchFadeDegrees * rod.Sensitivity);
            Match = 1f - Terraria.Utils.GetLerpValue(full, zero, angle, clamped: true);

            return MathHelper.Clamp((reach - PullDeadZone) / (PullFullRange - PullDeadZone), MinPullStrength, 1f);
        }

        // Спокойствие (стрелка покачивается, толчки) → предупреждение → манёвр → спокойствие.
        // Уставшая рыба отдыхает дольше
        private void AdvanceFish(Projectile bobber, FishProfile fish, FishingRodStats rod)
        {
            if (_jerkTicks > 0)
                _jerkTicks--;

            switch (Move)
            {
                case FishMove.Calm:
                    Drift();
                    if (Main.rand.NextBool(JerkChanceDenominator))
                    {
                        _jerkTicks = JerkVisualTicks;
                        if (Pulling)
                            Heat += fish.JerkHeat / rod.LineStrength;
                        Splash(bobber, 2, 1.5f);
                    }

                    float finalRunAt = _finalRuns == 0 ? FinalRunProgress : SecondFinalRunProgress;
                    if (_finalRuns < fish.FinalRuns && Progress >= finalRunAt)
                        Announce(bobber, fish, rod, FishMove.Turn, finalRun: true);
                    else if (--_moveTicks <= 0)
                        Announce(bobber, fish, rod, PickMove(fish), finalRun: false);
                    break;

                case FishMove.Warn:
                    if (--_moveTicks <= 0)
                        StartMove(bobber, fish);
                    break;

                case FishMove.Turn:
                    float speed = MathHelper.ToRadians(fish.TurnSpeed) * (FinalRun ? FinalRunTurnBoost : 1f) / 60f;
                    Angle = Approach(Angle, TargetAngle, speed);
                    if (_feinting && --_moveTicks <= 0)
                    {
                        _feinting = false;
                        TargetAngle = _realTarget;
                    }
                    else if (!_feinting && Angle == TargetAngle)
                    {
                        if (FinalRun)
                            StartDash(bobber, fish.DashSeconds * FinalRunDashStretch);
                        else if (!_chained && Main.rand.NextFloat() < fish.ChainTurnChance)
                        {
                            _chained = true;
                            Announce(bobber, fish, rod, FishMove.Turn, finalRun: false);
                        }
                        else
                            Calm(fish);
                    }
                    break;

                case FishMove.Thrash:
                    Thrash(bobber, fish, rod);
                    if (--_moveTicks <= 0)
                        Calm(fish);
                    break;

                case FishMove.Dash:
                case FishMove.Slack:
                    if (--_moveTicks <= 0)
                        Calm(fish);
                    break;
            }
        }

        private static FishMove PickMove(FishProfile fish)
        {
            float roll = Main.rand.NextFloat();
            if (roll < fish.DashWeight)
                return FishMove.Dash;
            roll -= fish.DashWeight;
            if (roll < fish.SlackWeight)
                return FishMove.Slack;
            roll -= fish.SlackWeight;
            if (roll < fish.ThrashWeight)
                return FishMove.Thrash;
            return FishMove.Turn;
        }

        // Стрелка мечется вокруг курса; кто в момент броска тянет, получает толчок в леску
        private void Thrash(Projectile bobber, FishProfile fish, FishingRodStats rod)
        {
            if (--_driftTicks <= 0)
            {
                _driftTicks = ThrashRetargetTicks;
                float swing = MathHelper.ToRadians(Main.rand.NextFloat(ThrashDegrees * 0.4f, ThrashDegrees));
                float side = TargetAngle >= _thrashCenter ? -1f : 1f;
                TargetAngle = MathHelper.Clamp(_thrashCenter + side * swing, MinAngle, MaxAngle);
                _jerkTicks = JerkVisualTicks / 2;
                if (Pulling)
                    Heat += fish.JerkHeat * ThrashJerkShare / rod.LineStrength;
                Splash(bobber, 2, 2f);
            }
            Angle = Approach(Angle, TargetAngle, MathHelper.ToRadians(ThrashSpeed) / 60f);
        }

        // Предупреждение: у поворота сразу видна цель (призрачная стрелка), у броска к берегу
        // оно короче. Последний рывок предупреждает дольше, зато всегда крутой
        private void Announce(Projectile bobber, FishProfile fish, FishingRodStats rod, FishMove move, bool finalRun)
        {
            PendingMove = move;
            FinalRun = finalRun;
            if (finalRun)
                _finalRuns++;

            float warn = fish.WarnTicks * rod.Sensitivity;
            if (move == FishMove.Slack)
                warn *= SlackWarnShare;
            if (_chained && !finalRun)
                warn *= ChainWarnShare;
            if (finalRun)
                warn *= FinalRunWarnStretch;

            if (move == FishMove.Turn)
            {
                bool feint = !finalRun && !_chained && Main.rand.NextFloat() < fish.FeintChance;
                PlanTurn(fish, sharp: finalRun || Main.rand.NextFloat() < fish.FarTurnChance, feint);
            }

            Move = FishMove.Warn;
            _moveTicks = (int)warn;
            SoundEngine.PlaySound(SoundID.SplashWeak with { Volume = finalRun ? 0.9f : 0.5f, Pitch = move == FishMove.Slack ? -0.3f : 0.3f }, bobber.Center);
        }

        // Цель поворота. При финте призрачная стрелка показывает ложную цель в обратной
        // стороне: рыба сначала идёт туда, а потом разворачивается к настоящей
        private void PlanTurn(FishProfile fish, bool sharp, bool feint)
        {
            _realTarget = sharp ? FarTarget() : NearTarget();
            _feinting = feint;
            if (!feint)
            {
                TargetAngle = _realTarget;
                return;
            }

            float away = -MathF.Sign(_realTarget - Angle);
            float fake = Angle + away * MathHelper.ToRadians(Main.rand.NextFloat(FeintMin, FeintMax));
            TargetAngle = MathHelper.Clamp(fake, MinAngle, MaxAngle);
            if (MathF.Abs(TargetAngle - Angle) < MathHelper.ToRadians(FeintMin / 2f))
            {
                _feinting = false;
                TargetAngle = _realTarget;
            }
        }

        private float NearTarget()
        {
            float step = MathHelper.ToRadians(Main.rand.NextFloat(NearTurnMin, NearTurnMax));
            float sign = Main.rand.NextBool() ? 1f : -1f;
            float target = Angle + sign * step;
            if (target < MinAngle || target > MaxAngle)
                target = Angle - sign * step;
            return MathHelper.Clamp(target, MinAngle, MaxAngle);
        }

        // На другую сторону: не ближе 90° от текущего направления; из середины дуги — в край
        private float FarTarget()
        {
            float min = MathHelper.ToRadians(FarTurnMin);
            float lowSpan = MathF.Max(0f, Angle - min - MinAngle);
            float highSpan = MathF.Max(0f, MaxAngle - (Angle + min));
            if (lowSpan + highSpan <= 0f)
                return Main.rand.NextBool() ? MinAngle : MaxAngle;

            float pick = Main.rand.NextFloat(lowSpan + highSpan);
            return pick < lowSpan ? MinAngle + pick : Angle + min + (pick - lowSpan);
        }

        private void StartMove(Projectile bobber, FishProfile fish)
        {
            switch (PendingMove)
            {
                case FishMove.Turn:
                    Move = FishMove.Turn;
                    Dashing = FinalRun;
                    _moveTicks = FeintTicks;
                    if (FinalRun)
                        SoundEngine.PlaySound(SoundID.Splash, bobber.Center);
                    break;

                case FishMove.Dash:
                    StartDash(bobber, fish.DashSeconds);
                    break;

                case FishMove.Slack:
                    Move = FishMove.Slack;
                    _moveTicks = (int)(fish.SlackSeconds * Main.rand.NextFloat(0.85f, 1.15f) * 60f);
                    break;

                case FishMove.Thrash:
                    Move = FishMove.Thrash;
                    _thrashCenter = Angle;
                    _driftTicks = 0;
                    _moveTicks = (int)(fish.ThrashSeconds * Main.rand.NextFloat(0.85f, 1.15f) * 60f);
                    SoundEngine.PlaySound(SoundID.Splash with { Volume = 0.5f, Pitch = 0.4f }, bobber.Center);
                    break;
            }
            bobber.netUpdate = true;
        }

        private void StartDash(Projectile bobber, float seconds)
        {
            Move = FishMove.Dash;
            Dashing = true;
            _moveTicks = (int)(seconds * Main.rand.NextFloat(0.8f, 1.2f) * 60f);
            SoundEngine.PlaySound(SoundID.Splash with { Volume = 0.6f }, bobber.Center);
        }

        private void Calm(FishProfile fish)
        {
            Move = FishMove.Calm;
            Dashing = false;
            FinalRun = false;
            _chained = false;
            float calm = fish.CalmSeconds * Main.rand.NextFloat(0.7f, 1.3f) * (1f + Fatigue * FatigueCalmStretch);
            _moveTicks = (int)(calm * 60f);
            _driftTicks = 0;
            TargetAngle = Angle;
        }

        // Спокойная рыба водит стрелку на несколько градусов туда-сюда
        private void Drift()
        {
            if (--_driftTicks <= 0)
            {
                _driftTicks = DriftRetargetTicks;
                float wander = MathHelper.ToRadians(Main.rand.NextFloat(-DriftDegrees, DriftDegrees));
                TargetAngle = MathHelper.Clamp(Angle + wander, MinAngle, MaxAngle);
            }
            Angle = Approach(Angle, TargetAngle, MathHelper.ToRadians(DriftSpeed) / 60f);
        }

        private static float Approach(float from, float to, float step)
            => from < to ? MathF.Min(to, from + step) : MathF.Max(to, from - step);

        private void End(Projectile bobber, Player player, bool landed, string failKey)
        {
            Fighting = false;
            Dashing = false;
            Pulling = false;
            var fisher = player.GetModPlayer<FishingFightPlayer>();
            if (landed)
            {
                float grade = Grade();
                bool master = grade >= MasterGrade && !_redlined;
                bool clean = master || grade >= CleanGrade;
                fisher.CountFight(clean);
                RollExtraCatches(bobber, player, grade, master);
                AnnounceGrade(player, clean, master, fisher.Streak);
            }
            else
                fisher.CountFight(clean: false);

            bobber.ai[1] = landed ? CatchType : 0f;
            bobber.ai[0] = ReelInState;
            bobber.netUpdate = true;
            Mod.Logger.Debug($"Fishing fight ended: {failKey ?? "landed"}, {_ticks / 60f:0.0}s, streak {fisher.Streak}");

            if (failKey == null)
                return;

            // Лопнувшая леска не тянет поплавок обратно: он остаётся в воде и пропадает
            if (failKey == "LineSnapped")
            {
                SoundEngine.PlaySound(SoundID.Tink with { Pitch = 0.4f }, bobber.Center);
                SoundEngine.PlaySound(SoundID.LiquidsWaterLava with { Volume = 0.8f }, bobber.Center);
                BurstLine(bobber, player);
                player.GetModPlayer<FishingRodMotion>().Lost();
                Splash(bobber, 6, 2f);
                bobber.Kill();
            }
            else
            {
                // Рыба сорвалась или ушла: всплеск у поплавка, без надписи
                SoundEngine.PlaySound(SoundID.Splash, bobber.Center);
                Splash(bobber, 8, 2.5f);
            }
        }

        // Доля тиков точной тяги; каждое проскальзывание прочной лески снижает оценку
        private float Grade()
            => MathHelper.Clamp(_goodTicks / (float)Math.Max(1, _ticks) * GradeStretch, 0f, 1f) * MathF.Pow(SlipGradePenalty, _slips);

        // Над головой — оценка и длина серии без слов: чистая схватка — зелёные искры,
        // мастерская — золотой всплеск со звоном, а дугой над головой горит по звёздочке
        // на каждую чистую рыбу серии подряд (до десяти)
        private static void AnnounceGrade(Player player, bool clean, bool master, int streak)
        {
            if (!clean || Main.dedServ)
                return;

            Color color = master ? MasterColor : CleanColor;
            Vector2 head = player.Top - new Vector2(0f, 14f);
            int burst = master ? 14 : 7;
            for (int k = 0; k < burst; k++)
                SoAParticles.SpawnGlint(head + Main.rand.NextVector2Circular(18f, 10f), color,
                    Main.rand.NextFloat(master ? 4f : 3f, master ? 8f : 5f), Main.rand.Next(14, 26));

            int stars = Math.Min(streak, 10);
            for (int k = 0; k < stars && streak > 1; k++)
            {
                float a = MathHelper.Pi + MathHelper.Pi * (k + 1f) / (stars + 1f);   // дуга над головой
                Vector2 at = head - new Vector2(0f, 6f) + a.ToRotationVector2() * new Vector2(34f, 22f);
                SoAParticles.SpawnGlint(at, color, 5f, 40 + k * 3);
            }

            if (master)
                SoundEngine.PlaySound(SoundID.Item4 with { Volume = 0.5f, Pitch = 0.3f }, player.Center);
            else
                SoundEngine.PlaySound(SoundID.Item35 with { Volume = 0.4f, Pitch = 0.4f }, player.Center);
        }

        // Чем чище шла схватка, тем больше шансов на добавку: ещё одна такая же рыба
        // из косяка (только если она складывается в стопку) и попутный улов — честный
        // ванильный бросок FishingCheck из того же водоёма. Мастерская схватка добавку
        // приносит всегда, а иногда и ящик этого водоёма
        private void RollExtraCatches(Projectile bobber, Player player, float grade, bool master)
        {
            FishProfile fish = _fish;
            _extraCatches = new List<int>();
            bool schools = ContentSamples.ItemsByType[CatchType].maxStack > 1;

            if (schools)
            {
                for (int i = 0; i < fish.SchoolRolls; i++)
                {
                    if (Main.rand.NextFloat() < grade * fish.SchoolChance)
                        _extraCatches.Add(CatchType);
                }
            }

            if (Main.rand.NextFloat() < grade * fish.ByCatchChance)
            {
                int byCatch = RollFromSameWater(bobber, player, crate: false);
                if (byCatch > 0)
                    _extraCatches.Add(byCatch);
            }

            if (master)
            {
                int bonus = schools ? CatchType : RollFromSameWater(bobber, player, crate: false);
                if (bonus > 0)
                    _extraCatches.Add(bonus);

                float crateChance = MasterCrateBase + MasterCratePerTier * ((int)_tier - (int)FishTier.Common);
                if (Main.rand.NextFloat() < crateChance)
                {
                    int crate = RollFromSameWater(bobber, player, crate: true);
                    if (crate > 0)
                        _extraCatches.Add(crate);
                }
            }

            Mod.Logger.Debug($"Fishing fight grade {grade:0.00}, master {master}, extra catches: {string.Join(", ", _extraCatches)}");
        }

        // FishingCheck пишет поклёвку в ai[1] и улов в localAI[1]; сохраняем и возвращаем
        // поля поплавка как были. Пустой бросок, враги, квестовая рыба и лавовая
        // «прибавка» к таймеру (тоже в localAI[1]) добавкой не считаются. Ванильный клёв
        // случается не каждый раз, поэтому бросаем несколько раз. Сонар на время бросков
        // гасим, иначе над водой всплыла бы подсказка о добавке.
        // crate — бросок обязан дать ящик (FishingFightPlayer.ForceCrate): ванилла сама
        // выберет ящик по биому и редкости, а прилив — свой
        private static int RollFromSameWater(Projectile bobber, Player player, bool crate)
        {
            if (player.GetFishingConditions().BaitItemType == ItemID.TruffleWorm)
                return 0;

            var fisher = player.GetModPlayer<FishingFightPlayer>();
            float ai1 = bobber.ai[1];
            float local1 = bobber.localAI[1];
            float local2 = bobber.localAI[2];
            bool sonar = player.sonarPotion;
            player.sonarPotion = false;
            fisher.ForceCrate = crate;

            int result = 0;
            for (int attempt = 0; attempt < ExtraRollAttempts && result == 0; attempt++)
            {
                bobber.ai[1] = 0f;
                bobber.localAI[1] = 0f;
                bobber.FishingCheck();
                int rolled = (int)bobber.localAI[1];
                bool bit = bobber.ai[1] < 0f && rolled > 0;
                if (!bit || Array.IndexOf(Main.anglerQuestItemNetIDs, rolled) >= 0)
                    continue;
                if (!crate || ItemID.Sets.IsFishingCrate[rolled])
                    result = rolled;
            }

            fisher.ForceCrate = false;
            player.sonarPotion = sonar;
            bobber.ai[1] = ai1;
            bobber.localAI[1] = local1;
            bobber.localAI[2] = local2;
            return result;
        }

        // Ванилла выдаёт основной улов в Kill поплавка, добавку — следом
        public override void OnKill(Projectile projectile, int timeLeft)
        {
            if (projectile.owner != Main.myPlayer || _extraCatches == null)
                return;

            Player player = Main.player[projectile.owner];
            foreach (int type in _extraCatches)
            {
                if (GiveCaughtItem != null)
                    GiveCaughtItem(projectile, player, type);
                else
                    player.QuickSpawnItem(projectile.GetSource_FromThis(), type);
            }
            _extraCatches = null;
        }

        // Поплавок мечется по поверхности: рыба уходит в сторону, обратную стрелке, когда
        // тянуть надо вверх — ныряет, в броске к берегу — плывёт к игроку и всплывает.
        // С прогрессом поплавок подтягивается к игроку. Двигаем только туда, где есть вода
        private void MoveBobber(Projectile bobber, Player player)
        {
            FishProfile fish = _fish;
            Vector2 pull = ArrowVector(Angle);
            float target = Slack
                ? MathF.Sign(player.Center.X - _anchor.X) * fish.RunDistance * SlackRunShare
                : -pull.X * fish.RunDistance * (Dashing ? 1f : CalmRunShare) + CalmWobble * MathF.Sin(_ticks * 0.05f);
            _swimOffset += (target - _swimOffset) * SwimResponse;

            float reeled = MathHelper.Clamp((Progress - StartProgress) / (1f - StartProgress), 0f, 1f);
            float x = _anchor.X + (player.Center.X - _anchor.X) * reeled * ReelInShift + _swimOffset;

            Vector2 center = bobber.Center;
            if (HasWater(x, center.Y))
                center.X = x;

            float dip = Dashing ? DashDip + 2f * MathF.Sin(_ticks * 0.9f)
                : Thrashing ? 3f * MathF.Sin(_ticks * 1.6f)
                : Slack ? -1f
                : Warning ? 2f * MathF.Sin(_ticks * 1.3f)
                : _jerkTicks > 0 ? 3f
                : MathF.Sin(_ticks * 0.08f);
            if (!Slack)
                dip += DiveDip * MathF.Max(0f, -pull.Y) * (1f - MathF.Abs(pull.X));
            float waterLine = WaterLineAt(center);
            center.Y = waterLine + dip;
            PullAnchor = Vector2.Lerp(PullAnchor, new Vector2(center.X, waterLine), AnchorResponse);

            float lean = Dashing ? 0.25f * MathF.Sign(-pull.X) : 0f;
            bobber.rotation += (lean - bobber.rotation) * 0.2f;
            bobber.Center = center;

            if ((Dashing || Thrashing) && _ticks % 3 == 0)
                Splash(bobber, 3, 2.5f);
            else if (Warning && _ticks % 6 == 0)
                Splash(bobber, 1, 1f);

            if (_ticks % NetSyncTicks == 0)
                bobber.netUpdate = true;
        }

        // Нагрузку и жар забирает удочка в руках (изгиб, дрожь); раскалённая леска искрит,
        // дымит и шипит. Идёт у всех клиентов — по синхронизированным RodLoad и Heat
        private void ShowStrain(Projectile bobber, Player player)
        {
            player.GetModPlayer<FishingFightPlayer>().StrainRod(RodLoad, Heat);

            // Тянут к себе — удочку поднимают выше; угол стрелки знает только владелец
            float toward = bobber.owner == Main.myPlayer && Pulling ? -ArrowVector(Angle).X * player.direction : 0f;
            player.GetModPlayer<FishingRodMotion>().Fight(RodLoad, toward, Dashing);
            _strainTicks++;
            if (Main.dedServ || Heat < SparkHeat)
                return;

            Vector2 tip = LineTip == Vector2.Zero ? player.MountedCenter : LineTip;
            float glow = (Heat - SparkHeat) / (1f - SparkHeat);
            if (Main.rand.NextFloat() < glow * 0.8f)
            {
                Vector2 at = Vector2.Lerp(tip, bobber.Center, Main.rand.NextFloat());
                var velocity = new Vector2(Main.rand.NextFloat(-0.6f, 0.6f), Main.rand.NextFloat(-1.6f, -0.4f));
                Dust spark = Dust.NewDustPerfect(at, DustID.Torch, velocity, 0, default, Main.rand.NextFloat(0.7f, 1.1f));
                spark.noGravity = !Main.rand.NextBool(3);
            }

            if (Heat > SmokeHeat && Main.rand.NextBool(6))
            {
                Vector2 at = Vector2.Lerp(tip, bobber.Center, Main.rand.NextFloat());
                Dust smoke = Dust.NewDustPerfect(at, DustID.Smoke, new Vector2(0f, -0.8f), 150, default, 0.8f);
                smoke.noGravity = true;
            }

            if (Heat > SizzleHeat && _strainTicks % SizzleTicks == 0)
            {
                float volume = 0.25f + 0.5f * (Heat - SizzleHeat) / (1f - SizzleHeat);
                SoundEngine.PlaySound(SoundID.LiquidsWaterLava with { Volume = volume, Pitch = 0.3f }, tip);
            }
        }

        // Лопнувшая леска рассыпается искрами по всей длине
        private void BurstLine(Projectile bobber, Player player)
        {
            if (Main.dedServ)
                return;

            Vector2 tip = LineTip == Vector2.Zero ? player.MountedCenter : LineTip;
            for (int i = 0; i < 24; i++)
            {
                Vector2 at = Vector2.Lerp(tip, bobber.Center, Main.rand.NextFloat());
                Dust spark = Dust.NewDustPerfect(at, DustID.Torch, Main.rand.NextVector2Circular(2.5f, 2.5f), 0, default, 1.2f);
                spark.noGravity = Main.rand.NextBool();
            }
        }

        private static void Splash(Projectile bobber, int count, float speed)
        {
            for (int i = 0; i < count; i++)
            {
                Dust dust = Dust.NewDustDirect(bobber.position - new Vector2(4f, 4f), bobber.width + 8, 8, Dust.dustWater());
                dust.velocity.Y -= speed;
                dust.velocity.X *= 1.5f;
                dust.scale = 0.8f;
                dust.alpha = 100;
                dust.noGravity = true;
            }
        }

        private static bool HasWater(float worldX, float worldY)
        {
            int x = (int)(worldX / 16f);
            int y = (int)(worldY / 16f);
            for (int dy = 0; dy <= 1; dy++)
            {
                Tile tile = Framing.GetTileSafely(x, y + dy);
                if (tile.LiquidAmount > 0 && !WorldGen.SolidTile(tile))
                    return true;
            }
            return false;
        }

        // Как AI_061_FishingBobber_GetWaterLine: ищем ближайшую клетку с водой вокруг поплавка
        private static float WaterLineAt(Vector2 center)
        {
            int x = (int)(center.X / 16f);
            int y = (int)(center.Y / 16f);
            for (int dy = -1; dy <= 1; dy++)
            {
                Tile tile = Framing.GetTileSafely(x, y + dy);
                if (tile.LiquidAmount > 0)
                    return (y + dy + 1) * 16f - tile.LiquidAmount / 16f;
            }
            return center.Y;
        }

        public override void SendExtraAI(Projectile projectile, BitWriter bitWriter, BinaryWriter binaryWriter)
        {
            bitWriter.WriteBit(Fighting);
            bitWriter.WriteBit(Dashing);
            binaryWriter.Write((byte)(Heat * byte.MaxValue));
            binaryWriter.Write((byte)(RodLoad * byte.MaxValue));
        }

        public override void ReceiveExtraAI(Projectile projectile, BitReader bitReader, BinaryReader binaryReader)
        {
            Fighting = bitReader.ReadBit();
            Dashing = bitReader.ReadBit();
            Heat = binaryReader.ReadByte() / (float)byte.MaxValue;
            RodLoad = binaryReader.ReadByte() / (float)byte.MaxValue;
        }
    }
}
