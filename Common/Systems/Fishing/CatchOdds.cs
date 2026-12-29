using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;
using SoADev.Common.Players;

namespace SoADev.Common.Systems.Fishing
{
    public enum CatchGroup : byte
    {
        Fish,
        Crate,
        Quest,
        SmallPond,
        BloodMoon,
    }

    // Шансы улова для журнала смотрительницы. Таблиц здесь нет: улов бросает сама игра —
    // ванильный FishingCheck_RollItemDrop, крючки CatchFish всех модов и ZoneCatch Ничьего берега —
    // над подставным рыбаком, поставленным в нужные воды.
    //
    // Сила рыбалки решает только, какие редкости выпали (common, uncommon… и ящик: 64 сочетания),
    // а предмет выбирается уже по ним. Поэтому бросаем отдельно для каждого сочетания, а силу
    // подставляем потом как вес сочетаний (Weigh): шанс при любой силе считается сразу, без новых
    // бросков, и базовый шанс с текущим сравниваются без случайного разброса.
    //
    // Шанс — доля среди вытащенного: пустые поклёвки не в счёт.
    // Квестовая рыба считается как в день её задания, хлам — для пруда меньше 300 клеток,
    // кровавая луна — только то, чего в обычную ночь не поймать (твари сюда не входят).
    //
    // Кроме мира, каков он сейчас, бросаем и за следующие ступени (WorldStage): что клюнет только
    // там, стоит в книге под замком. CanCatch — поймается ли прямо сейчас
    public sealed class CatchOdds
    {
        // Сила, для которой в книге стоят числа: деревянная удочка (5) и наживка ученика (15)
        public const int BasePole = 5;
        public const int BaseBait = 15;
        public const int BasePower = BasePole + BaseBait;

        private const int Mixes = 64;           // пять редкостей и ящик, по биту
        private const int CrateBit = 32;
        private const int CrateChance = 10;     // процентов; зелье ящиков добавляет ещё 15
        private const int CratePotionChance = 25;

        // Бросков на сочетание: поровну всем и сверху — частым, от них точность зависит сильнее
        private const int MainRollsEach = 256, MainRollsShared = 50000;
        private const int SideRollsEach = 128;
        private const int QuestProbeEach = 4, QuestRollsEach = 50;
        private const int BlockRolls = 256;
        private const double SliceMilliseconds = 3.0;

        private const int BigPondTiles = 1200, SmallPondTiles = 299, FullPondTiles = 300;
        private const int StandIn = 255;        // место подставного рыбака в Main.player
        private const int Seed = 20;

        // Подставной рыбак бросает прямо сейчас: свои крючки рыбалки пусть не вмешиваются
        public static bool Rolling { get; private set; }

        public readonly record struct Entry(int Item, CatchGroup Group, float BaseShare, WorldStage Stage);

        private delegate void RollItemDrop(Projectile bobber, ref FishingAttempt attempt);

        private static readonly RollItemDrop VanillaRoll = typeof(Projectile)
            .GetMethod("FishingCheck_RollItemDrop", BindingFlags.Instance | BindingFlags.NonPublic)
            .CreateDelegate<RollItemDrop>();

        // Крючки, не ждавшие подставного рыбака: улов этих модов в книгу не попадёт
        private static readonly HashSet<string> _failedHooks = new();

        // Что выпало при каждом сочетании редкостей
        private sealed class Tally
        {
            public readonly int[] Rolls = new int[Mixes];
            public readonly int[] Caught = new int[Mixes];
            public readonly Dictionary<int, int[]> Items = new();

            public void Add(int mix, int item)
            {
                Rolls[mix]++;
                if (item <= 0)
                    return;
                Caught[mix]++;
                if (!Items.TryGetValue(item, out int[] hits))
                    Items[item] = hits = new int[Mixes];
                hits[mix]++;
            }

            public double Any(double[] weights) => Sum(Caught, weights);

            public double Of(int item, double[] weights) => Items.TryGetValue(item, out int[] hits) ? Sum(hits, weights) : 0.0;

            private double Sum(int[] hits, double[] weights)
            {
                double sum = 0.0;
                for (int mix = 0; mix < Mixes; mix++)
                {
                    if (Rolls[mix] > 0)
                        sum += weights[mix] * hits[mix] / Rolls[mix];
                }
                return sum;
            }
        }

        // Всё, что наловлено на одной ступени мира
        private sealed class Pass(WorldStage stage)
        {
            public readonly WorldStage Stage = stage;
            public readonly Tally Main = new(), BloodMoon = new(), SmallPond = new();
            public readonly Dictionary<int, Tally> Quests = new();
        }

        private readonly FishingWater _water;
        private readonly WaterDepth _depth;
        private readonly List<Pass> _passes = new();
        private readonly UnifiedRandom _random = new(Seed);
        private readonly Player _angler;
        private readonly List<ModPlayer> _hooks = new();
        private readonly Projectile _bobber = new() { owner = StandIn };
        private readonly IEnumerator<bool> _work;

        // Готовая страница: по группам, внутри — от частого к редкому, будущее в конце. Пока считается — null
        public IReadOnlyList<Entry> Entries { get; private set; }

        public CatchOdds(FishingWater water, WaterDepth depth)
        {
            _water = water;
            _depth = depth;
            _angler = new Player { whoAmI = StandIn, active = true };
            foreach (ModPlayer hook in _angler.ModPlayers)
            {
                if (HasCatchHook(hook))
                    _hooks.Add(hook);
            }
            water.Place(_angler);
            if (depth == WaterDepth.Ice)
                _angler.ZoneSnow = true;
            _work = Work().GetEnumerator();
        }

        private static bool HasCatchHook(ModPlayer player)
            => player.GetType().GetMethod(nameof(ModPlayer.CatchFish)).DeclaringType != typeof(ModPlayer);

        // Считает понемногу, чтобы игра не дёрнулась
        public void Advance()
        {
            if (Entries != null)
                return;
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalMilliseconds < SliceMilliseconds)
            {
                if (!_work.MoveNext())
                {
                    Entries = Sort();
                    return;
                }
            }
        }

        // ---------- броски ----------

        private IEnumerable<bool> Work()
        {
            double[] weights = Weigh(BasePower, CrateChance);
            foreach (WorldStage stage in Stages())
            {
                var pass = new Pass(stage);
                for (int mix = 0; mix < Mixes; mix++)
                {
                    Roll(pass.Main, stage, mix, MainRollsEach);
                    yield return true;
                }

                // Ступень ничего нового не дала — точность ей ни к чему
                if (_passes.Count == 0 || pass.Main.Items.Keys.Any(item => !InMain(item)))
                {
                    for (int mix = 0; mix < Mixes; mix++)
                    {
                        for (int done = 0; done < (int)(MainRollsShared * weights[mix]); done += BlockRolls)
                        {
                            Roll(pass.Main, stage, mix, BlockRolls);
                            yield return true;
                        }
                    }
                }

                for (int mix = 0; mix < Mixes; mix++)
                {
                    Roll(pass.BloodMoon, stage, mix, SideRollsEach, bloodMoon: true);
                    if (HasSmallPonds)
                        Roll(pass.SmallPond, stage, mix, SideRollsEach, smallPond: true);
                    yield return true;
                }

                foreach (int fish in Main.anglerQuestItemNetIDs)
                {
                    if (_passes.Any(earlier => earlier.Quests.ContainsKey(fish)))
                        continue;
                    var probe = new Tally();
                    for (int mix = 0; mix < Mixes; mix++)
                        Roll(probe, stage, mix, QuestProbeEach, quest: fish);
                    yield return true;
                    if (!probe.Items.ContainsKey(fish))
                        continue;

                    for (int mix = 0; mix < Mixes; mix++)
                    {
                        Roll(probe, stage, mix, QuestRollsEach, quest: fish);
                        if (mix % 8 == 7)
                            yield return true;
                    }
                    pass.Quests[fish] = probe;
                }
                _passes.Add(pass);
            }
        }

        // Ступени, на которых эти воды доступны: нынешняя, если до них уже можно дойти, и все впереди
        private IEnumerable<WorldStage> Stages()
        {
            if (_water.Open() || WorldStages.IsPast(_water.OpensAt))
                yield return WorldStage.Now;
            for (WorldStage stage = WorldStage.Skeletron; stage <= WorldStage.MoonLord; stage++)
            {
                if (stage >= _water.OpensAt && WorldStages.AddsAnything(stage))
                    yield return stage;
            }
        }

        private bool InMain(int item) => _passes.Any(pass => pass.Main.Items.ContainsKey(item));

        // Всё, что вообще клюёт в этих водах в пройденном мире, и сколько раз клюнуло.
        // Квестовые рыбы других модов — вперемешку с обычным уловом
        public static IEnumerable<bool> Probe(FishingWater water, WaterDepth depth, int rollsEach, Dictionary<int, int> caught)
        {
            var odds = new CatchOdds(water, depth);
            int[] quests = Main.anglerQuestItemNetIDs.Where(fish => fish >= ItemID.Count).Prepend(-1).ToArray();
            int rolls = (rollsEach + quests.Length - 1) / quests.Length;
            var tally = new Tally();
            for (int mix = 0; mix < Mixes; mix++)
            {
                foreach (int quest in quests)
                    odds.Roll(tally, WorldStage.MoonLord, mix, rolls, quest);
                yield return true;
            }
            foreach ((int item, int[] hits) in tally.Items)
                caught[item] = hits.Sum();
        }

        // В небе полным считается и самый маленький пруд, в мёде и лаве хлама нет, а море не пруд
        private bool HasSmallPonds => _water.HeightLevel(_depth) != 0 && !_water.HoneyAt(_depth) && !_water.LavaAt(_depth)
            && !_water.Ocean && _water.Zone == 0;

        private void Roll(Tally tally, WorldStage stage, int mix, int count, int quest = -1, bool bloodMoon = false, bool smallPond = false)
        {
            FishingAttempt attempt = Attempt(mix, quest, smallPond);

            UnifiedRandom random = Main.rand;
            Player seated = Main.player[StandIn];
            bool moon = Main.bloodMoon;
            Rolling = true;
            Main.rand = _random;
            Main.player[StandIn] = _angler;
            Main.bloodMoon = bloodMoon;
            using WorldStages.Pretence pretence = WorldStages.Pretend(stage);
            try
            {
                for (int i = 0; i < count; i++)
                    tally.Add(mix, RollOnce(attempt));
            }
            finally
            {
                Main.bloodMoon = moon;
                Main.player[StandIn] = seated;
                Main.rand = random;
                Rolling = false;
            }
        }

        private int RollOnce(FishingAttempt attempt)
        {
            VanillaRoll(_bobber, ref attempt);
            int drop = attempt.rolledItemDrop;

            int enemy = 0;
            AdvancedPopupRequest sonar = default;
            Vector2 sonarPosition = _angler.position;
            foreach (ModPlayer hook in _hooks)
            {
                if (_failedHooks.Contains(hook.FullName))
                    continue;
                int before = drop;
                try
                {
                    hook.CatchFish(attempt, ref drop, ref enemy, ref sonar, ref sonarPosition);
                }
                catch (Exception e)
                {
                    _failedHooks.Add(hook.FullName);
                    drop = before;
                    ModContent.GetInstance<SoADev>().Logger.Warn($"Keeper's Logbook: CatchFish of {hook.FullName} failed, its catches are left out", e);
                }
            }

            if (_water.VillageLake && TideFishingPlayer.VillageKeyBites(attempt))
                return ModContent.ItemType<Content.Items.Consumables.Keys.FishermanKey>();
            return _water.Zone > 0
                ? TideFishingPlayer.ZoneCatch(_water.Zone, attempt, drop)
                : TideFishingPlayer.OpenWaterCatch(_water, attempt, drop);
        }

        private FishingAttempt Attempt(int mix, int quest, bool smallPond)
        {
            int height = _water.HeightLevel(_depth);
            int tileX = _water.Ocean ? 200 : Main.maxTilesX / 2;
            int tileY = height switch
            {
                0 => (int)(Main.worldSurface * 0.3),
                1 => (int)(Main.worldSurface * 0.9),
                2 => (int)(Main.worldSurface + Main.rockLayer) / 2,
                3 => (int)Main.rockLayer + 100,
                _ => Main.maxTilesY - 150,
            };
            _angler.position = new Vector2(tileX, tileY) * 16f;
            _angler.ZoneSkyHeight = height == 0;
            _angler.ZoneOverworldHeight = height == 1;
            _angler.ZoneDirtLayerHeight = height == 2;
            _angler.ZoneRockLayerHeight = height == 3;
            _angler.ZoneUnderworldHeight = height == 4;

            return new FishingAttempt
            {
                X = tileX,
                Y = tileY,
                bobberType = ProjectileID.BobberWooden,
                common = (mix & 1) != 0,
                uncommon = (mix & 2) != 0,
                rare = (mix & 4) != 0,
                veryrare = (mix & 8) != 0,
                legendary = (mix & 16) != 0,
                crate = (mix & CrateBit) != 0,
                inLava = _water.LavaAt(_depth),
                inHoney = _water.HoneyAt(_depth),
                CanFishInLava = _water.LavaAt(_depth),
                waterTilesCount = smallPond ? SmallPondTiles : BigPondTiles,
                waterNeededToFish = FullPondTiles,
                // Хлам ванилла бросает по силе; здесь нужен он сам, а его шанс — в JunkChance
                fishingLevel = smallPond ? -1 : BasePower,
                playerFishingConditions = new PlayerFishingConditions
                {
                    Pole = ContentSamples.ItemsByType[ItemID.WoodFishingPole],
                    Bait = ContentSamples.ItemsByType[ItemID.ApprenticeBait],
                    LevelMultipliers = 1f,
                    FinalFishingLevel = BasePower,
                },
                questFish = quest,
                heightLevel = height,
                atmo = 1f,
            };
        }

        // ---------- шансы ----------

        // Снасть, которой ловят: сила и шанс ящика. Удача двигает силу броска, поэтому
        // сил может быть несколько, каждая со своей долей
        public readonly record struct Tackle(int Power, int Crates, float Luck)
        {
            public static readonly Tackle Base = new(BasePower, CrateChance, 0f);

            // Снасть игрока сейчас. Нет удочки или наживки — на их месте базовые
            public static Tackle Of(Player player)
            {
                PlayerFishingConditions conditions = player.GetFishingConditions();
                int power = conditions.FinalFishingLevel;
                if (power <= 0)
                    power = Math.Max(conditions.PolePower, BasePole) + BaseBait + player.fishingSkill;
                return new Tackle(power, player.cratePotion ? CratePotionChance : CrateChance, Math.Clamp(player.luck, -1f, 1f));
            }

            public IEnumerable<(double Part, int Power)> Powers()
            {
                double lucky = Math.Abs(Luck);
                yield return (1.0 - lucky, Power);
                if (lucky <= 0.0)
                    yield break;
                const int steps = 4;
                for (int i = 0; i < steps; i++)
                {
                    double swing = 0.3 * (i + 0.5) / steps;
                    double scale = Luck > 0f ? 1.1 + swing : 0.9 - swing;
                    yield return (lucky / steps, (int)(Power * scale));
                }
            }
        }

        // Можно ли поймать это прямо сейчас. Мелкий пруд не время, а место: он не под замком
        public bool CanCatch(in Entry entry, Player player) => _water.Open() && entry.Stage == WorldStage.Now && entry.Group switch
        {
            CatchGroup.Quest => IsTodaysQuest(entry.Item, player),
            CatchGroup.BloodMoon => Main.bloodMoon,
            _ => true,
        };

        // Те же условия, что в FishingCheck_ProbeForQuestFish
        private static bool IsTodaysQuest(int fish, Player player) => Main.anglerQuestItemNetIDs[Main.anglerQuest] == fish
            && !Main.anglerQuestFinished && NPC.AnyNPCs(NPCID.Angler) && !player.HasItem(fish);

        public float Share(in Entry entry, in Tackle tackle)
        {
            WorldStage stage = entry.Stage;
            Pass pass = _passes.Find(p => p.Stage == stage);
            double share = 0.0;
            foreach ((double part, int power) in tackle.Powers())
                share += part * Share(pass, entry.Item, entry.Group, Weigh(power, tackle.Crates), power);
            return (float)share;
        }

        private static double Share(Pass pass, int item, CatchGroup group, double[] weights, int power)
        {
            if (group == CatchGroup.SmallPond)
            {
                double junk = JunkChance(power);
                double junkCaught = junk * pass.SmallPond.Any(weights);
                double all = junkCaught + (1.0 - junk) * pass.Main.Any(weights);
                return all > 0.0 ? junk * pass.SmallPond.Of(item, weights) / all : 0.0;
            }

            Tally tally = group switch
            {
                CatchGroup.Quest => pass.Quests[item],
                CatchGroup.BloodMoon => pass.BloodMoon,
                _ => pass.Main,
            };
            double any = tally.Any(weights);
            return any > 0.0 ? tally.Of(item, weights) / any : 0.0;
        }

        // В пруду меньше 300 клеток ванилла дважды бросает 0..49 против силы: оба выше — хлам
        private static double JunkChance(int power)
        {
            double one = Math.Clamp(49 - power, 0, 49) / 50.0;
            return one * one;
        }

        // Доля каждого сочетания редкостей при такой силе — делители из FishingCheck_RollDropLevels
        private static double[] Weigh(int power, int cratePercent)
        {
            power = Math.Max(power, 1);
            double[] chances =
            [
                1.0 / Math.Max(150 / power, 2),
                1.0 / Math.Max(300 / power, 3),
                1.0 / Math.Max(1050 / power, 4),
                1.0 / Math.Max(2250 / power, 5),
                1.0 / Math.Max(4500 / power, 6),
                cratePercent / 100.0,
            ];

            var weights = new double[Mixes];
            for (int mix = 0; mix < Mixes; mix++)
            {
                double weight = 1.0;
                for (int bit = 0; bit < chances.Length; bit++)
                    weight *= (mix & 1 << bit) != 0 ? chances[bit] : 1.0 - chances[bit];
                weights[mix] = weight;
            }
            return weights;
        }

        private List<Entry> Sort()
        {
            double[] weights = Weigh(BasePower, CrateChance);
            var entries = new List<Entry>();

            var added = new HashSet<(int, CatchGroup)>();

            // Ступени идут по порядку: улов достаётся самой ранней
            void Add(Pass pass, int item, CatchGroup group)
            {
                if (added.Add((item, group)))
                    entries.Add(new Entry(item, group, (float)Share(pass, item, group, weights, BasePower), pass.Stage));
            }

            foreach (Pass pass in _passes)
            {
                foreach (int item in pass.Main.Items.Keys)
                    Add(pass, item, ItemID.Sets.IsFishingCrate[item] ? CatchGroup.Crate : CatchGroup.Fish);
                foreach (int fish in pass.Quests.Keys)
                    Add(pass, fish, CatchGroup.Quest);
                foreach (int item in pass.SmallPond.Items.Keys.Where(item => !InMain(item)))
                    Add(pass, item, CatchGroup.SmallPond);
                foreach (int item in pass.BloodMoon.Items.Keys.Where(item => !InMain(item)))
                    Add(pass, item, CatchGroup.BloodMoon);
            }

            return entries.OrderBy(entry => entry.Group).ThenBy(entry => entry.Stage != WorldStage.Now).ThenByDescending(entry => entry.BaseShare).ToList();
        }
    }
}
