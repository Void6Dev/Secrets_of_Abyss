using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Terraria;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;
using SoADev.Common.Players;
using SoADev.Content.Items.Consumables;

namespace SoADev.Common.Systems.Loot
{
    // Честные мешки: из наборов «одно из нескольких» выпадает только то, чего игроку из этого мешка ещё
    // не падало. Набор вышел весь — новый круг. Действует на все мешки боссов (ванильные, свои, других
    // модов) и на мешки мини-боссов; помнит персонаж (BagRoundsPlayer).
    //
    // В сетевой игре порядок у каждого свой: набор перемешан одинаково для всего мира, но начинают
    // игроки с разных мест (Order). Мешки одного босса дают команде разные предметы, пока их хватает на всех.
    //
    // Выбор делаем до броска: правилу отдаём копию, в которой остался один вариант. Шанс самого правила
    // и цепочки после него работают как раньше, а отметка ставится, только если правило сработало.
    // Предметы со своим отдельным шансом (маска, трофей, питомец) не трогаем: у них нет набора.
    public class BagRounds : ModSystem
    {
        // Правило, которым Ториум раздаёт оружие своих боссов; ссылки на сам мод у нас нет
        private static ConstructorInfo _thoriumRule;

        public override void Load() => On_ItemDropResolver.ResolveRule += ResolveRule;

        public override void PostSetupContent()
        {
            if (ModLoader.TryGetMod("ThoriumMod", out Mod thorium))
                _thoriumRule = thorium.Code.GetType("ThoriumMod.Core.ItemDropRules.MultipleFromRulesRule")
                    ?.GetConstructor([typeof(int), typeof(int), typeof(int), typeof(IItemDropRule[])]);
        }

        public override void Unload() => _thoriumRule = null;

        private static bool IsBag(int type)
            => type > 0 && (ItemID.Sets.BossBag[type] || ContentSamples.ItemsByType[type].ModItem is MiniBossBag);

        private static ItemDropAttemptResult ResolveRule(On_ItemDropResolver.orig_ResolveRule orig, ItemDropResolver self,
            IItemDropRule rule, DropAttemptInfo info)
        {
            if (info.npc != null || info.player == null || info.IsInSimulation || !IsBag(info.item))
                return orig(self, rule, info);

            var rounds = info.player.GetModPlayer<BagRoundsPlayer>();
            IItemDropRule narrowed = Narrow(rule, info, rounds.Got(info.item), out HashSet<string> after);
            if (narrowed == null)
                return orig(self, rule, info);

            ItemDropAttemptResult result = orig(self, narrowed, info);
            if (result.State == ItemDropAttemptResultState.Success)
                rounds.Set(info.item, after);
            return result;
        }

        // Только точные типы: наследник из чужого мода мог поменять смысл правила
        private static IItemDropRule Narrow(IItemDropRule rule, DropAttemptInfo info, HashSet<string> got, out HashSet<string> after)
        {
            after = null;
            IItemDropRule narrowed = null;
            Type type = rule.GetType();
            if (type == typeof(OneFromOptionsNotScaledWithLuckDropRule))
            {
                var r = (OneFromOptionsNotScaledWithLuckDropRule)rule;
                if (Pick(Keys(r.dropIds), 1, info, got, out after) is int[] p)
                    narrowed = new OneFromOptionsNotScaledWithLuckDropRule(r.chanceDenominator, r.chanceNumerator, Take(r.dropIds, p));
            }
            else if (type == typeof(OneFromOptionsDropRule))
            {
                var r = (OneFromOptionsDropRule)rule;
                if (Pick(Keys(r.dropIds), 1, info, got, out after) is int[] p)
                    narrowed = new OneFromOptionsDropRule(r.chanceDenominator, r.chanceNumerator, Take(r.dropIds, p));
            }
            else if (type == typeof(FewFromOptionsNotScaledWithLuckDropRule))
            {
                var r = (FewFromOptionsNotScaledWithLuckDropRule)rule;
                if (Pick(Keys(r.dropIds), r.amount, info, got, out after) is int[] p)
                    narrowed = new FewFromOptionsNotScaledWithLuckDropRule(p.Length, r.chanceDenominator, r.chanceNumerator, Take(r.dropIds, p));
            }
            else if (type == typeof(FewFromOptionsDropRule))
            {
                var r = (FewFromOptionsDropRule)rule;
                if (Pick(Keys(r.dropIds), r.amount, info, got, out after) is int[] p)
                    narrowed = new FewFromOptionsDropRule(p.Length, r.chanceDenominator, r.chanceNumerator, Take(r.dropIds, p));
            }
            else if (type == typeof(FromOptionsWithoutRepeatsDropRule))
            {
                var r = (FromOptionsWithoutRepeatsDropRule)rule;
                if (Pick(Keys(r.dropIds), r.dropCount, info, got, out after) is int[] p)
                    narrowed = new FromOptionsWithoutRepeatsDropRule(p.Length, Take(r.dropIds, p));
            }
            else if (type == typeof(OneFromRulesRule))
            {
                var r = (OneFromRulesRule)rule;
                if (Pick(Keys(r.options, info), 1, info, got, out after) is int[] p)
                    narrowed = new OneFromRulesRule(r.chanceDenominator, r.chanceNumerator, Take(r.options, p));
            }
            else if (type == typeof(FewFromRulesRule))
            {
                var r = (FewFromRulesRule)rule;
                if (Pick(Keys(r.options, info), r.amount, info, got, out after) is int[] p)
                    narrowed = new FewFromRulesRule(p.Length, r.chanceDenominator, Take(r.options, p));
            }
            else if (type == _thoriumRule?.DeclaringType)
            {
                T Field<T>(string name) => type.GetField(name)?.GetValue(rule) is T value ? value : default;
                IItemDropRule[] options = Field<IItemDropRule[]>("options");
                if (options != null && Pick(Keys(options, info), Field<int>("amount"), info, got, out after) is int[] p)
                    narrowed = (IItemDropRule)_thoriumRule.Invoke([p.Length, Field<int>("chanceDenominator"),
                        Field<int>("chanceNumerator"), Take(options, p)]);
            }
            narrowed?.ChainedRules.AddRange(rule.ChainedRules);
            return narrowed;
        }

        private static T[] Take<T>(T[] from, int[] picked) => Array.ConvertAll(picked, i => from[i]);

        private static string[] Keys(int[] ids) => Array.ConvertAll(ids, ItemID.Search.GetName);

        // Вариант-правило называем по первому предмету, который оно даёт. Вариант с условием или своим
        // шансом мог бы «выпасть» пустым и сгореть в круге — такие наборы оставляем как были
        private static string[] Keys(IItemDropRule[] options, DropAttemptInfo info)
        {
            var keys = new string[options.Length];
            for (int i = 0; i < options.Length; i++)
            {
                var rates = new List<DropRateInfo>();
                options[i].ReportDroprates(rates, new DropRateInfoChainFeed(1f));
                if (rates.Count == 0 || rates[0].dropRate < 1f || !options[i].CanDrop(info))
                    return null;
                keys[i] = ItemID.Search.GetName(rates[0].itemId);
            }
            return keys;
        }

        // Номера вариантов на этот раз; null — набор не для кругов. after — что будет отмечено, если правило сработает
        private static int[] Pick(string[] keys, int count, DropAttemptInfo info, HashSet<string> got, out HashSet<string> after)
        {
            after = null;
            if (keys == null || keys.Length < 2 || keys.Distinct().Count() != keys.Length)
                return null;

            after = new HashSet<string>(got);
            int[] order = Order(keys, count, info);
            var picked = new List<int>();
            while (picked.Count < Math.Min(count, keys.Length))
            {
                HashSet<string> had = after;
                int next = Array.FindIndex(order, i => !had.Contains(keys[i]) && !picked.Contains(i));
                if (next < 0)
                {
                    after.ExceptWith(keys);   // круг закрыт посреди мешка: остаток берём уже из нового
                    continue;
                }
                int pick = order[next];
                picked.Add(pick);
                after.Add(keys[pick]);
            }
            if (keys.All(after.Contains))
                after.ExceptWith(keys);
            return picked.ToArray();
        }

        // В каком порядке игрок собирает набор. Мешок открывают у себя, чужого выбора не видно, поэтому
        // разводим игроков без сети: перемешивание у всех выходит одно и то же, а начало сдвинуто на место в команде
        private static int[] Order(string[] keys, int count, DropAttemptInfo info)
        {
            bool alone = Main.netMode == NetmodeID.SinglePlayer;
            UnifiedRandom rng = alone ? info.rng : new UnifiedRandom(WorldSeed(info.item, keys));
            int[] order = Enumerable.Range(0, keys.Length).OrderBy(_ => rng.Next()).ToArray();
            if (alone)
                return order;

            int seat = 0;
            for (int i = 0; i < info.player.whoAmI; i++)
            {
                if (Main.player[i].active)
                    seat++;
            }
            int start = seat * count % order.Length;
            return [.. order[start..], .. order[..start]];
        }

        // string.GetHashCode на каждой машине свой, поэтому считаем сами (FNV-1a)
        private static int WorldSeed(int bag, string[] keys)
        {
            uint hash = 2166136261;
            foreach (char c in $"{Main.worldID} {ItemID.Search.GetName(bag)} {string.Join(' ', keys)}")
                hash = unchecked((hash ^ c) * 16777619);
            return (int)(hash & int.MaxValue);
        }
    }
}
