using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Common.Systems.Fishing
{
    // Биомы других модов для журнала смотрительницы. Списка нет: каждый ModBiome включается
    // подставному рыбаку, и если там клюёт то, чего в таком же месте без биома не поймать,
    // у биома своя страница. Биомы без своего улова в книгу не попадают.
    // Ищем один раз на мир, понемногу, пока книга открыта
    public sealed class ModdedWaters : ModSystem
    {
        private const int BiomeRollsEach = 24, PlainRollsEach = 256;
        private const int SureHits = 2;     // один раз могла попасться и редкость, не выпавшая без биома
        private const double SliceMilliseconds = 3.0;

        private static readonly WaterDepth[] Places =
            [WaterDepth.Surface, WaterDepth.Cavern, WaterDepth.Sky, WaterDepth.Lava, WaterDepth.Honey];

        private static readonly FieldInfo BiomeFlags = typeof(Player)
            .GetField("modBiomeFlags", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly List<FishingWater> _found = new();
        private static IEnumerator<bool> _search;

        public static IReadOnlyList<FishingWater> Found => _found;
        public static bool Done { get; private set; }

        public override void ClearWorld() => Reset();
        public override void Unload() => Reset();

        private static void Reset()
        {
            _found.Clear();
            _search = null;
            Done = false;
        }

        public static void Advance()
        {
            if (Done)
                return;
            _search ??= Search().GetEnumerator();
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalMilliseconds < SliceMilliseconds)
            {
                if (!_search.MoveNext())
                {
                    Done = true;
                    return;
                }
            }
        }

        // В каком из найденных биомов стоит игрок
        public static FishingWater At(Player player) => _found
            .Where(water => player.InModBiome(water.Biome))
            .MaxBy(water => water.Biome.Priority);

        private static IEnumerable<bool> Search()
        {
            ModBiome[] biomes = ModContent.GetContent<ModBiome>()
                .Where(biome => biome.Mod is not SoADev)
                .OrderBy(biome => biome.Mod.DisplayNameClean).ThenBy(biome => biome.DisplayName.Value)
                .ToArray();
            if (biomes.Length == 0)
                yield break;

            var nowhere = new FishingWater("Nowhere", FishingWater.NoIcon);
            var plain = new Dictionary<WaterDepth, HashSet<int>>();
            foreach (WaterDepth place in Places)
            {
                var caught = new Dictionary<int, int>();
                foreach (bool step in CatchOdds.Probe(nowhere, place, PlainRollsEach, caught))
                    yield return step;
                plain[place] = caught.Keys.ToHashSet();
            }

            var ready = new List<FishingWater>();
            foreach (ModBiome biome in biomes)
            {
                var water = new FishingWater(biome.FullName, FishingWater.NoIcon)
                {
                    Biome = biome,
                    Place = player => ((BitArray)BiomeFlags.GetValue(player))[biome.Type] = true,
                };
                var depths = new List<WaterDepth>();
                var known = new HashSet<int>();
                foreach (WaterDepth place in Places)
                {
                    var caught = new Dictionary<int, int>();
                    foreach (bool step in CatchOdds.Probe(water, place, BiomeRollsEach, caught))
                        yield return step;
                    int[] own = caught.Where(hit => hit.Value >= SureHits && !plain[place].Contains(hit.Key))
                        .Select(hit => hit.Key).ToArray();

                    // Мод, которому всё равно, где поплавок, отдаёт своё и в небе, и в лаве:
                    // такие страницы нужны, только если там есть что-то новое
                    bool usual = place is WaterDepth.Surface or WaterDepth.Cavern;
                    if (usual ? own.Length > 0 : own.Any(item => !known.Contains(item)))
                        depths.Add(place);
                    known.UnionWith(own);
                }
                if (depths.Count > 0)
                    ready.Add(water with { Depths = depths.ToArray() });
            }
            _found.AddRange(ready);
        }
    }
}
