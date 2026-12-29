using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Common.Systems.Fishing;

namespace SoADev.Content.Items.Accessories
{
    // Бирки рыбака: награда за серию чистых выловов подряд (FishingFightPlayer.BestStreak).
    // Выдаёт рыбак, когда к нему подходишь с рекордом (AnglerTagGifts). Медная — за 5,
    // железная — за 10, золотая — за 20. Носится одна: следующая заменяет прошлую.
    // Сила ловли и снасть в схватке: леска греется медленнее, манёвры видно раньше,
    // подмотка быстрее (FishingRodStats). На персонаже — три пикселя на груди (*_Neck.png)
    public abstract class AnglerTag : ModItem
    {
        public override string Texture => "SoADev/Content/Items/Accessories/AnglerTags/" + Name;

        public abstract int Streak { get; }
        protected abstract int FishingPower { get; }
        protected abstract FishingRodStats Bonus { get; }
        protected abstract int Rarity { get; }

        public override LocalizedText Tooltip => base.Tooltip.WithFormatArgs(
            FishingPower,
            FishingRodStats.Percent(Bonus.LineStrength),
            FishingRodStats.Percent(Bonus.Sensitivity),
            FishingRodStats.Percent(Bonus.ReelSpeed));

        public override void SetDefaults()
        {
            Item.width = 20;
            Item.height = 26;
            Item.accessory = true;
            Item.rare = Rarity;
            Item.value = Item.sellPrice(gold: Streak / 5);
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
        {
            player.fishingSkill += FishingPower;
            var fisher = player.GetModPlayer<FishingFightPlayer>();
            fisher.GearBonus *= Bonus;
        }

        public override bool CanAccessoryBeEquippedWith(Item equippedItem, Item incomingItem, Player player)
            => equippedItem.ModItem is not AnglerTag || incomingItem.ModItem is not AnglerTag;
    }

    [AutoloadEquip(EquipType.Neck)]
    public class CopperAnglerTag : AnglerTag
    {
        public override int Streak => 5;
        protected override int FishingPower => 5;
        protected override FishingRodStats Bonus => new(LineStrength: 1.1f, ReelSpeed: 1f, Sensitivity: 1f);
        protected override int Rarity => ItemRarityID.Blue;
    }

    [AutoloadEquip(EquipType.Neck)]
    public class IronAnglerTag : AnglerTag
    {
        public override int Streak => 10;
        protected override int FishingPower => 10;
        protected override FishingRodStats Bonus => new(LineStrength: 1.15f, ReelSpeed: 1f, Sensitivity: 1.1f);
        protected override int Rarity => ItemRarityID.Orange;
    }

    [AutoloadEquip(EquipType.Neck)]
    public class GoldAnglerTag : AnglerTag
    {
        public override int Streak => 20;
        protected override int FishingPower => 15;
        protected override FishingRodStats Bonus => new(LineStrength: 1.2f, ReelSpeed: 1.1f, Sensitivity: 1.15f);
        protected override int Rarity => ItemRarityID.LightRed;
    }
}
