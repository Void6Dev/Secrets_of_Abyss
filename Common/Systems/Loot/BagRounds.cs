using System;
using System.Collections.Generic;
using System.Linq;
using Terraria;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Players;
using SoA.Content.Items.Consumables;

namespace SoA.Common.Systems.Loot
{
    // Честные мешки: из наборов «одно из нескольких» выпадает только то, чего игроку из этого мешка ещё
    // не падало. Набор вышел весь — новый круг. Действует на все мешки боссов (ванильные, свои, других
    // модов) и на мешки мини-боссов; помнит персонаж (BagRoundsPlayer).
    //
    // Выбор делаем до броска: правилу отдаём копию, в которой остался один вариант. Шанс самого правила
    // и цепочки после него работают как раньше, а отметка ставится, только если правило сработало.
    // Предметы со своим отдельным шансом (маска, трофей, питомец) не трогаем: у них нет набора.
    public class BagRounds : ModSystem
    {
        public override void Load() => On_ItemDropResolver.ResolveRule += ResolveRule;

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
            var picked = new List<int>();
            while (picked.Count < Math.Min(count, keys.Length))
            {
                var left = new List<int>();
                for (int i = 0; i < keys.Length; i++)
                {
                    if (!after.Contains(keys[i]) && !picked.Contains(i))
                        left.Add(i);
                }
                if (left.Count == 0)
                {
                    after.ExceptWith(keys);   // круг закрыт посреди мешка: остаток берём уже из нового
                    continue;
                }
                int pick = left[info.rng.Next(left.Count)];
                picked.Add(pick);
                after.Add(keys[pick]);
            }
            if (keys.All(after.Contains))
                after.ExceptWith(keys);
            return picked.ToArray();
        }
    }
}
