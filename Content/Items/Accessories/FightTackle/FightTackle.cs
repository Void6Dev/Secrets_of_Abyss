using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Common.Systems.Fishing;

namespace SoADev.Content.Items.Accessories
{
    // Снасть для схватки с рыбой: множители FishingRodStats поверх удочки.
    // Сторожок — из ящика прилива, рукавица — из ящика бездны, вместе у гоблина — Чуткая рукавица.
    // Сборную нельзя носить вместе с её частями, иначе множители легли бы дважды.
    // Спрайты — Docs/art_sources/QuiverTip, TarredMitt и DeftMitt.aseprite (экспорт --scale 2)
    public abstract class FightTackle : ModItem
    {
        public override string Texture => "SoADev/Content/Items/Accessories/FightTackle/" + Name;

        protected abstract FishingRodStats Bonus { get; }
        protected virtual int FishingPower => 0;
        protected abstract int Rarity { get; }
        protected abstract int SellGold { get; }

        // Части, с которыми эта вещь не носится
        protected virtual int[] ExcludedWith => [];

        public override LocalizedText Tooltip => base.Tooltip.WithFormatArgs(
            FishingRodStats.Percent(Bonus.LineStrength),
            FishingRodStats.Percent(Bonus.Sensitivity),
            FishingRodStats.Percent(Bonus.ReelSpeed),
            FishingPower);

        public override void SetDefaults()
        {
            Item.width = 24;
            Item.height = 24;
            Item.accessory = true;
            Item.rare = Rarity;
            Item.value = Item.sellPrice(gold: SellGold);
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
        {
            player.fishingSkill += FishingPower;
            player.GetModPlayer<FishingFightPlayer>().GearBonus *= Bonus;
        }

        public override bool CanAccessoryBeEquippedWith(Item equippedItem, Item incomingItem, Player player)
            => !Excludes(equippedItem, incomingItem) && !Excludes(incomingItem, equippedItem);

        private static bool Excludes(Item combo, Item part)
            => combo.ModItem is FightTackle tackle && System.Array.IndexOf(tackle.ExcludedWith, part.type) >= 0;
    }

    // Сторожок: пружинка на кончике, по которой видна поклёвка. На ответ рыбе
    // больше времени
    public class QuiverTip : FightTackle
    {
        protected override FishingRodStats Bonus => new(LineStrength: 1f, ReelSpeed: 1f, Sensitivity: 1.25f);
        protected override int Rarity => ItemRarityID.Green;
        protected override int SellGold => 1;
    }

    // Смоляная рукавица: в ней тянут горячую леску, не обжигая пальцы
    [AutoloadEquip(EquipType.HandsOn, EquipType.HandsOff)]
    public class TarredMitt : FightTackle
    {
        protected override FishingRodStats Bonus => new(LineStrength: 1.25f, ReelSpeed: 1.1f, Sensitivity: 1f);
        protected override int Rarity => ItemRarityID.LightRed;
        protected override int SellGold => 3;
    }

    [AutoloadEquip(EquipType.HandsOn, EquipType.HandsOff)]
    public class DeftMitt : FightTackle
    {
        protected override FishingRodStats Bonus => new(LineStrength: 1.25f, ReelSpeed: 1.1f, Sensitivity: 1.25f);
        protected override int FishingPower => 10;
        protected override int Rarity => ItemRarityID.Pink;
        protected override int SellGold => 5;
        protected override int[] ExcludedWith => [ModContent.ItemType<QuiverTip>(), ModContent.ItemType<TarredMitt>()];

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient<QuiverTip>()
                .AddIngredient<TarredMitt>()
                .AddTile(TileID.TinkerersWorkbench)
                .Register();
        }
    }
}
