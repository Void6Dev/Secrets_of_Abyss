using Terraria;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Accessories;
using SoADev.Content.Items.Materials.Fishes;
using SoADev.Content.Items.Materials.FishingDrops;
using SoADev.Content.Items.Materials.MonsterDrops;
using SoADev.Content.Items.Tools;
using SoADev.Content.Items.Weapons;
using SoADev.Content.NPCs.Critters;
using SoADev.Content.Tiles.Furniture;
using SoADev.Content.Tiles.Lighthouse;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Content.Items.Placeables
{
    // Ящик прилива: ловится в зонах 1-2 Ничьего берега.
    public class TideCrate : ModItem
    {
        private const int QuiverTipChanceDenominator = 8;
        private const int WeaponChanceDenominator = 8;   // один из двух, то есть каждый — 1 к 16
        private const int KunkasBootsChanceDenominator = 20;
        private const int SecretFluteChanceDenominator = 50;
        private const int DiverPartChanceDenominator = 6; // один из двух, то есть каждый — 1 к 12

        public override void SetStaticDefaults()
        {
            // Наборы проверяются только для ванильных id, но нужны для кроссмодной совместимости
            ItemID.Sets.IsFishingCrate[Type] = true;
            Item.ResearchUnlockCount = 10;
        }

        public override void SetDefaults()
        {
            Item.DefaultToPlaceableTile(ModContent.TileType<TideCrate_tile>(), TideCrate_tile.TidePlaceStyle);
            // Хитбокс меньше спрайта: так ящик аккуратнее выглядит на поплавке
            Item.width = 12;
            Item.height = 12;
            Item.rare = ItemRarityID.Green;
            Item.value = Item.sellPrice(silver: 60);
        }

        public override void ModifyResearchSorting(ref ContentSamples.CreativeHelper.ItemGroup itemGroup)
        {
            itemGroup = ContentSamples.CreativeHelper.ItemGroup.Crates;
        }

        public override bool CanRightClick() => true;

        public override void ModifyItemLoot(ItemLoot itemLoot)
        {
            // Снасти — главная причина ловить ящики: из них собирается удочка прилива
            itemLoot.Add(ItemDropRule.Common(ModContent.ItemType<SunkenTackle>(), 1, 2, 6));

            // Морская утварь рыбацкой деревни
            IItemDropRule[] seafarerTools = [
                ItemDropRule.Common(ItemID.Sextant),
                ItemDropRule.Common(ItemID.FishermansGuide),
                ItemDropRule.Common(ItemID.WeatherRadio),
            ];
            itemLoot.Add(new OneFromRulesRule(6, seafarerTools));
            // Сторожок для схватки с рыбой — главная находка ящика после снастей
            itemLoot.Add(ItemDropRule.Common(ModContent.ItemType<QuiverTip>(), QuiverTipChanceDenominator));

            // Рыбацкое оружие начала игры: угорь и удочка на живца
            IItemDropRule[] weapons = [
                ItemDropRule.Common(ModContent.ItemType<LiveWire>()),
                ItemDropRule.Common(ModContent.ItemType<LiveBait>()),
            ];
            itemLoot.Add(new OneFromRulesRule(WeaponChanceDenominator, weapons));

            // Сапоги Кунки — награда за сундук капитана на затонувшем корабле, поэтому здесь они редкость
            itemLoot.Add(ItemDropRule.Common(ModContent.ItemType<KunkasBoots>(), KunkasBootsChanceDenominator));
            itemLoot.Add(ItemDropRule.Common(ModContent.ItemType<SuspiciousLookingFlute>(), SecretFluteChanceDenominator));

            // Части шлема ныряльщика (DiverHelmet)
            IItemDropRule[] diverParts = [
                ItemDropRule.Common(ItemID.DivingHelmet),
                ItemDropRule.Common(ItemID.DepthMeter),
            ];
            itemLoot.Add(new OneFromRulesRule(DiverPartChanceDenominator, diverParts));

            // Деньги, руда и слитки растут вместе с миром, как в ванильных ящиках
            itemLoot.Add(ItemDropRule.ByCondition(new Conditions.IsPreHardmode(), ItemID.GoldCoin, 1, 1, 4));
            itemLoot.Add(ItemDropRule.ByCondition(new Conditions.IsHardmode(), ItemID.GoldCoin, 1, 3, 8));
            CrateMetals.AddOresAndBars(itemLoot, oreChance: 5, barChance: 4);

            IItemDropRule[] blocks = [
                ItemDropRule.Common(ModContent.ItemType<Tidesand>(), 1, 25, 60),
                ItemDropRule.Common(ModContent.ItemType<Tidestone>(), 1, 25, 60),
            ];
            itemLoot.Add(new OneFromRulesRule(1, blocks));

            itemLoot.Add(ItemDropRule.Common(ModContent.ItemType<DarkLumen>(), 3, 2, 6));

            IItemDropRule[] bait = [
                ItemDropRule.Common(ModContent.ItemType<PlanktonWispItem>(), 1, 2, 5),
                ItemDropRule.Common(ItemID.ApprenticeBait, 1, 3, 6),
                ItemDropRule.Common(ItemID.JourneymanBait, 1, 2, 4),
            ];
            itemLoot.Add(new OneFromRulesRule(2, bait));

            IItemDropRule[] potions = [
                ItemDropRule.Common(ItemID.GillsPotion, 1, 2, 5),
                ItemDropRule.Common(ItemID.FishingPotion, 1, 2, 5),
                ItemDropRule.Common(ItemID.SonarPotion, 1, 2, 5),
                ItemDropRule.Common(ItemID.CratePotion, 1, 2, 5),
                ItemDropRule.Common(ItemID.ShinePotion, 1, 2, 5),
            ];
            itemLoot.Add(new OneFromRulesRule(2, potions));

            IItemDropRule[] food = [
                ItemDropRule.Common(ModContent.ItemType<BlubFish>(), 1, 1, 3),
                ItemDropRule.Common(ModContent.ItemType<GlowGuppy>(), 1, 1, 3),
            ];
            itemLoot.Add(new OneFromRulesRule(3, food));
        }
    }
}
