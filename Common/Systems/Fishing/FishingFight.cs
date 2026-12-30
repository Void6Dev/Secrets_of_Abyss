using System;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Common.Config;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;
using SoADev.Common.Systems.Tide;

namespace SoADev.Common.Systems.Fishing
{
    // Что происходит на леске прямо сейчас
    public enum FishMove : byte
    {
        Turn,
        Pull,
        Tired,
        Snag,
        Leap,
    }

    // Чем кончился рывок или ход. По этим событиям рисуют мир (FishingScene) и прибор
    // (FishingDevice); они уходят и другим клиентам
    public enum FightEvent : byte
    {
        None,
        Sharp,
        Late,
        Wrong,
        Missed,
        LeapCaught,
        LeapMissed,
        Saved,
        Swallowed,
        SnagHit,
        SnagLifted,
        SnagLost,
    }

    // Итог схватки: чем больше, тем больше звёзд
    public enum FightResult : byte
    {
        None,
        Escaped,
        Snapped,
        Landed,
        Clean,
        Master,
    }

    // Вываживание. В ванилле подсечка сразу отдаёт улов; здесь она только сажает рыбу
    // на крючок, и дальше её надо вытащить рывками удочки — резким движением мыши (RodJerk):
    //  - рыба рвётся вбок (Pull) — дёрнуть удочку в другую сторону, ныряет — дёрнуть вверх.
    //    Чем раньше ответ, тем больше сил он у неё отнимает. Обычно она рвётся по очереди то
    //    влево, то вправо, и рука сама качает удочку. Прозевал — рыба уходит с леской;
    //  - выдохлась (Tired) — всплывает брюхом вверх, и её подматывают, зажав ЛКМ. Мотать можно
    //    и пока она рвётся, но леска от этого быстро раскаляется;
    //  - у берега рыба выпрыгивает (Leap) — выдернуть её из воздуха рывком вверх. Прозевал —
    //    падает обратно и рвётся дальше.
    // Каждый следующий круг у рыбы меньше сил. Насколько она сильна и что умеет, решают
    // редкость и ступень мира (FishProfile, FishingStage).
    //
    // Иногда схватка идёт не по плану (FishingFight.Surprises.cs): за рыбой приходит хищник,
    // крючок цепляет на дне сундучок или в улов вцепляется враг.
    //
    // Раскалилась леска докрасна — лопнула, отдал всю леску — рыба ушла. Вытащенную рыбу
    // оценивают: «чисто» — большинство рывков встретил, «мастерски» — почти все точно и леска
    // ни разу не раскалилась. Чистая схватка может принести больше одной вещи, мастерская —
    // обязательно приносит добавку и иногда ящик этого водоёма. Чистые схватки подряд
    // складываются в серию (FishingFightPlayer).
    //
    // Подсечку не перехватываем, а узнаём по состоянию поплавка: ванильный код ставит
    // ai[0] = 1 и переносит улов из localAI[1] в ai[1]. Схватку ведёт владелец поплавка,
    // остальным через ExtraAI уходит всё, что видно в мире: ход рыбы, жар лески, нагрузка,
    // рывки удочки, хищник. Исход пишется в ванильные поля: ai[1] — что выловлено,
    // ai[0] = 2 — поплавок возвращается, и дальше всё как обычно, включая ModifyCaughtFish
    // и выдачу улова. Добавочный улов выдаётся тем же ванильным способом, когда поплавок
    // долетает до игрока
    public partial class FishingFight : GlobalProjectile
    {
        // Ванильный код поплавка: ai[0] = 1 — подсекли и сматывают, 2 — сматывание с всплеском
        private const float PulledState = 1f;
        private const float ReelInState = 2f;

        private const float StartProgress = 0.25f;
        private const float MaxBobberDistance = 900f;

        // Неразрывная леска на пределе проскальзывает: остывает, но отдаёт кусок.
        // Обычная держится ещё чуть-чуть — успеешь остудить, спасёшь
        private const float SlipHeat = 0.7f;
        private const float SlipLoss = 0.08f;
        private const int SnapGraceTicks = 14;

        // С какого жара леска светится, искрит, дымит и шипит
        public const float GlowHeat = 0.3f;
        public const float SparkHeat = 0.55f;
        private const float SmokeHeat = 0.85f;
        private const float SizzleHeat = 0.7f;
        private const int SizzleTicks = 24;

        // Поплавок: на сколько подматывание подводит его к берегу и как он ныряет
        private const float ReelInShift = 0.6f;
        private const float SwimResponse = 0.12f;
        private const float AnchorResponse = 0.2f;
        private const float CalmWobble = 5f;
        private const float FeintRunShare = 0.45f;
        private const float LeapRise = 104f;
        private const int NetSyncTicks = 6;
        private const int LeapSyncTicks = 3;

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
        public int CatchType { get; private set; }
        public FishTier Tier => _tier;
        public int Stage { get; private set; }

        // Рыба рвётся: удочку клонит, хвост бьёт чаще
        public bool Dashing => Fighting && Move is FishMove.Pull or FishMove.Snag;
        public bool Airborne => Fighting && Move == FishMove.Leap && MoveTicks > LeapDipTicks;

        public float Progress { get; private set; }
        public float Heat { get; private set; }
        public float RodLoad { get; private set; }
        public float OverheatFraction { get; private set; }

        // Поклёвка до подсечки: над головой загорается «!»
        public bool Biting { get; private set; }
        public int BiteTicks { get; private set; }

        // Кончик удочки, откуда идёт леска; его считает отрисовка лески, искры летят от него
        public Vector2 LineTip { get; set; }

        // Точка на воде под удочкой: идёт за поплавком, но без его ныряний и прыжков, чтобы
        // значки над ним не прыгали
        public Vector2 PullAnchor { get; private set; }

        public FightEvent LastEvent { get; private set; }
        public byte EventCount { get; private set; }

        // Чем кончилась схватка; пишет владелец, прибор показывает только ему
        public FightResult Result { get; private set; }

        private FishTier _biteTier;
        private FishTier _tier;
        private FishProfile _fish;
        private FishingRodStats _rod;
        private bool _shownFighting;
        private byte _shownJerks;
        private Vector2 _anchor;
        private float _swimOffset;
        private float _reeled;
        private int _overheatTicks;
        private int _ticks;
        private int _strainTicks;
        private Vector2 _shownAt;
        private Vector2 _netAt;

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
            CatchType = catchType;
            _tier = _biteTier != FishTier.None ? _biteTier : TierByRarity(catchType);
            Stage = FishingStage.Current;
            _fish = FishProfile.For(_tier, Stage);
            _rod = FishingRodStats.For(player);

            Progress = StartProgress;
            Heat = 0f;
            OverheatFraction = 0f;
            _anchor = bobber.Center;
            PullAnchor = bobber.Center;
            _swimOffset = 0f;
            _reeled = 0f;
            _overheatTicks = 0;
            _ticks = 0;
            Result = FightResult.None;
            _extraCatches = null;
            StartMoves(bobber, player);
            PlanSurprise(bobber);

            // ai[0] = 1: по нему повторные клики больше не трогают этот поплавок
            bobber.ai[0] = PulledState;
            bobber.ai[1] = 0f;
            bobber.localAI[1] = 0f;
            bobber.velocity = Vector2.Zero;
            bobber.netUpdate = true;

            SoundEngine.PlaySound(SoundID.SplashWeak, bobber.Center);
            Mod.Logger.Debug($"Fishing fight started: item {catchType}, tier {_tier}, stage {Stage}, surprise {_surprise}, rod {_rod}");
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

            if (Fighting || Biting)
                FishingScenes.Keep(projectile, this);
            if (!Fighting)
                return true;

            projectile.timeLeft = 60;
            projectile.velocity = Vector2.Zero;
            Player player = Main.player[projectile.owner];

            // Удочка смотрит на рыбу, куда бы ни шёл персонаж
            player.ChangeDir(projectile.Center.X >= player.Center.X ? 1 : -1);

            if (projectile.owner == Main.myPlayer)
            {
                if (LostTheRod(projectile, player))
                {
                    Fighting = false;
                    projectile.Kill();
                    return false;
                }

                UpdateFight(projectile, player);
                if (Fighting)
                    MoveBobber(projectile, player);
            }
            else
            {
                AdvanceClocks();
                if (!Main.dedServ)
                    FollowNet(projectile);
            }

            if (Fighting)
                ShowStrain(projectile, player);
            return false;
        }

        // У чужих поплавок стоит между пакетами: ведём его к присланной точке плавно
        private void FollowNet(Projectile bobber)
        {
            if (bobber.position != _shownAt)
                _netAt = bobber.position;
            bool far = _shownAt == Vector2.Zero || Vector2.Distance(_shownAt, _netAt) > 300f;
            _shownAt = far ? _netAt : Vector2.Lerp(_shownAt, _netAt, 0.3f);
            bobber.position = _shownAt;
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
            _ticks++;
            AdvanceClocks();
            AdvanceMoves(bobber, player);
            if (Fighting)
                CheckLine(bobber, player);
        }

        private void CheckLine(Projectile bobber, Player player)
        {
            Heat = MathF.Max(0f, Heat);
            int snapGrace = (int)(SnapGraceTicks * _rod.Sensitivity);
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

            if (_overheatTicks > snapGrace)
                End(bobber, player, landed: false, "LineSnapped");
            else if (Progress <= 0f || bobber.Distance(player.Center) > MaxBobberDistance)
                End(bobber, player, landed: false, "FishEscaped");
        }

        private void End(Projectile bobber, Player player, bool landed, string failKey)
        {
            Fighting = false;
            var fisher = player.GetModPlayer<FishingFightPlayer>();
            if (landed)
            {
                float grade = Grade();
                bool master = grade >= MasterGrade && !_redlined;
                bool clean = master || grade >= CleanGrade;
                Result = master ? FightResult.Master : clean ? FightResult.Clean : FightResult.Landed;
                fisher.CountFight(clean);
                RollExtraCatches(bobber, player, grade, master);
                AnnounceGrade(player, clean, master, fisher.Streak);
            }
            else
            {
                Result = failKey == "LineSnapped" ? FightResult.Snapped : FightResult.Escaped;
                fisher.CountFight(clean: false);
            }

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
                // Рыба ушла: всплеск у поплавка, без надписи
                SoundEngine.PlaySound(SoundID.Splash, bobber.Center);
                Splash(bobber, 8, 2.5f);
            }
        }

        // Рыба таскает поплавок в сторону рывка, ныряя, утягивает его вниз; с прогрессом он
        // подходит к берегу, а в прыжке взлетает вместе с ней. Двигаем только туда, где вода
        private void MoveBobber(Projectile bobber, Player player)
        {
            float target = Move switch
            {
                FishMove.Pull => PullSide * _fish.RunDistance,
                FishMove.Turn => FeintSide * _fish.RunDistance * FeintRunShare,
                _ => 0f,
            };
            target += CalmWobble * MathF.Sin(_ticks * 0.05f);
            _swimOffset += (target - _swimOffset) * SwimResponse;

            // Плавно, как и бег вбок: прозевал рывок — Progress падает разом, а поплавок не телепортируется
            float reeled = MathHelper.Clamp((Progress - StartProgress) / (1f - StartProgress), 0f, 1f);
            _reeled += (reeled - _reeled) * SwimResponse;
            float x = _anchor.X + (player.Center.X - _anchor.X) * _reeled * ReelInShift + _swimOffset;

            float centerX = HasWater(x, PullAnchor.Y) ? x : bobber.Center.X;
            float waterLine = WaterLineAt(new Vector2(centerX, PullAnchor.Y));
            PullAnchor = Vector2.Lerp(PullAnchor, new Vector2(centerX, waterLine), AnchorResponse);

            bool diving = Move == FishMove.Snag || (Move == FishMove.Pull && PullSide == 0);
            float dip = Move switch
            {
                FishMove.Leap => -LeapHeight(),
                FishMove.Tired => -1f,
                _ when diving => 10f + 2f * MathF.Sin(_ticks * 0.9f),
                FishMove.Pull => 5f + 2f * MathF.Sin(_ticks * 0.9f),
                _ => 1.5f * MathF.Sin(_ticks * 0.3f),
            };

            float lean = Move == FishMove.Pull ? 0.35f * PullSide : 0f;
            bobber.rotation += (lean - bobber.rotation) * 0.2f;
            bobber.Center = new Vector2(centerX, waterLine + dip);

            if (_ticks % (Move == FishMove.Leap ? LeapSyncTicks : NetSyncTicks) == 0)
                bobber.netUpdate = true;
        }

        // Перед прыжком рыба уводит поплавок вниз, потом взлетает по дуге
        private float LeapHeight()
        {
            if (MoveTicks <= LeapDipTicks)
                return -8f * MathF.Sin(MathF.PI * MoveTicks / LeapDipTicks);
            float t = MathHelper.Clamp((MoveTicks - LeapDipTicks) / (float)Math.Max(1, MoveLength - LeapDipTicks), 0f, 1f);
            return LeapRise * 4f * t * (1f - t);
        }

        // Нагрузку и жар забирает удочка в руках (изгиб, дрожь), рывок — взмах; раскалённая
        // леска искрит, дымит и шипит. Идёт у всех клиентов — по синхронизированным данным
        private void ShowStrain(Projectile bobber, Player player)
        {
            player.GetModPlayer<FishingFightPlayer>().StrainRod(RodLoad, Heat);

            var motion = player.GetModPlayer<FishingRodMotion>();
            Vector2 hand = HandPull;
            motion.Fight(RodLoad, Move == FishMove.Tired ? 1f : 0f, Dashing,
                MathHelper.Clamp(-hand.X * player.direction - hand.Y, -1f, 1f));
            if (_shownJerks != JerkCount)
            {
                _shownJerks = JerkCount;
                motion.Jerk();
                SoundEngine.PlaySound(SoundID.Item1 with { Volume = 0.6f, Pitch = 0.35f }, player.Center);
            }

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
            int y = (int)(TideSwell.Settle(worldX, worldY) / 16f);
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
            int y = (int)(TideSwell.Settle(center.X, center.Y) / 16f);
            for (int dy = -1; dy <= 1; dy++)
            {
                Tile tile = Framing.GetTileSafely(x, y + dy);
                if (tile.LiquidAmount > 0)
                    return TideSwell.Lift(center.X, (y + dy + 1) * 16f - tile.LiquidAmount / 16f);
            }
            return center.Y;
        }

        private void Raise(Projectile bobber, FightEvent what)
        {
            LastEvent = what;
            EventCount++;
            bobber.netUpdate = true;
        }

        public override void SendExtraAI(Projectile projectile, BitWriter bitWriter, BinaryWriter binaryWriter)
        {
            bitWriter.WriteBit(Fighting);
            if (!Fighting)
                return;

            binaryWriter.Write((byte)(MathHelper.Clamp(Heat, 0f, 1f) * byte.MaxValue));
            binaryWriter.Write((byte)(MathHelper.Clamp(RodLoad, 0f, 1f) * byte.MaxValue));
            binaryWriter.Write((byte)Move);
            binaryWriter.Write((sbyte)PullSide);
            binaryWriter.Write((sbyte)FeintSide);
            binaryWriter.Write((ushort)MoveTicks);
            binaryWriter.Write((ushort)MoveLength);
            binaryWriter.Write((ushort)PredatorTicks);
            binaryWriter.Write((byte)SnagJerks);
            binaryWriter.Write(JerkCount);
            binaryWriter.Write((byte)LastEvent);
            binaryWriter.Write(EventCount);
            binaryWriter.Write((byte)_tier);
            binaryWriter.Write(CatchType);
        }

        public override void ReceiveExtraAI(Projectile projectile, BitReader bitReader, BinaryReader binaryReader)
        {
            bool wasFighting = Fighting;
            Fighting = bitReader.ReadBit();
            if (!Fighting)
                return;

            Heat = binaryReader.ReadByte() / (float)byte.MaxValue;
            RodLoad = binaryReader.ReadByte() / (float)byte.MaxValue;
            Move = (FishMove)binaryReader.ReadByte();
            PullSide = binaryReader.ReadSByte();
            FeintSide = binaryReader.ReadSByte();
            MoveTicks = binaryReader.ReadUInt16();
            MoveLength = binaryReader.ReadUInt16();
            PredatorTicks = binaryReader.ReadUInt16();
            SnagJerks = binaryReader.ReadByte();
            JerkCount = binaryReader.ReadByte();
            LastEvent = (FightEvent)binaryReader.ReadByte();
            EventCount = binaryReader.ReadByte();
            _tier = (FishTier)binaryReader.ReadByte();
            CatchType = binaryReader.ReadInt32();
            if (!wasFighting)
                _shownJerks = JerkCount;
        }
    }
}
