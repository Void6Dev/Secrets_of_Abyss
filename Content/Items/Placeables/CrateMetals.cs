using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Placeables
{
    // Руда и слитки ящиков прилива: до хардмода — серебро, вольфрам, золото, платина,
    // в хардмоде — его руды. Шансы — как «1 из N» у ванильных биомных ящиков
    public static class CrateMetals
    {
        public static void AddOresAndBars(ItemLoot itemLoot, int oreChance, int barChance)
        {
            IItemDropRule[] ores = [
                ItemDropRule.NotScalingWithLuck(ItemID.SilverOre, 1, 12, 30),
                ItemDropRule.NotScalingWithLuck(ItemID.TungstenOre, 1, 12, 30),
                ItemDropRule.NotScalingWithLuck(ItemID.GoldOre, 1, 12, 30),
                ItemDropRule.NotScalingWithLuck(ItemID.PlatinumOre, 1, 12, 30),
            ];
            IItemDropRule[] hardmodeOres = [
                ItemDropRule.NotScalingWithLuck(ItemID.CobaltOre, 1, 12, 25),
                ItemDropRule.NotScalingWithLuck(ItemID.PalladiumOre, 1, 12, 25),
                ItemDropRule.NotScalingWithLuck(ItemID.MythrilOre, 1, 12, 25),
                ItemDropRule.NotScalingWithLuck(ItemID.OrichalcumOre, 1, 12, 25),
                ItemDropRule.NotScalingWithLuck(ItemID.AdamantiteOre, 1, 12, 25),
                ItemDropRule.NotScalingWithLuck(ItemID.TitaniumOre, 1, 12, 25),
            ];
            IItemDropRule[] bars = [
                ItemDropRule.NotScalingWithLuck(ItemID.SilverBar, 1, 4, 10),
                ItemDropRule.NotScalingWithLuck(ItemID.TungstenBar, 1, 4, 10),
                ItemDropRule.NotScalingWithLuck(ItemID.GoldBar, 1, 4, 10),
                ItemDropRule.NotScalingWithLuck(ItemID.PlatinumBar, 1, 4, 10),
            ];
            IItemDropRule[] hardmodeBars = [
                ItemDropRule.NotScalingWithLuck(ItemID.CobaltBar, 1, 3, 8),
                ItemDropRule.NotScalingWithLuck(ItemID.PalladiumBar, 1, 3, 8),
                ItemDropRule.NotScalingWithLuck(ItemID.MythrilBar, 1, 3, 8),
                ItemDropRule.NotScalingWithLuck(ItemID.OrichalcumBar, 1, 3, 8),
                ItemDropRule.NotScalingWithLuck(ItemID.AdamantiteBar, 1, 3, 8),
                ItemDropRule.NotScalingWithLuck(ItemID.TitaniumBar, 1, 3, 8),
            ];

            var preHardmode = new LeadingConditionRule(new Conditions.IsPreHardmode());
            preHardmode.OnSuccess(new OneFromRulesRule(oreChance, ores));
            preHardmode.OnSuccess(new OneFromRulesRule(barChance, bars));
            itemLoot.Add(preHardmode);

            var hardmode = new LeadingConditionRule(new Conditions.IsHardmode());
            hardmode.OnSuccess(new OneFromRulesRule(oreChance, hardmodeOres));
            hardmode.OnSuccess(new OneFromRulesRule(barChance, hardmodeBars));
            itemLoot.Add(hardmode);
        }
    }
}
