using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Common.Utils;
using SoADev.Content.Items.Materials;

namespace SoADev.Content.Items.Armor
{
    // Комплект — см. DiverHelmet
    [AutoloadEquip(EquipType.Body)]
    public class DiverSuit : ModItem
    {
        public const int BreathPercent = 25;

        public override LocalizedText Tooltip => base.Tooltip.WithFormatArgs(BreathPercent);

        public override void SetDefaults()
        {
            Item.width = 30;
            Item.height = 20;
            Item.value = Item.sellPrice(silver: 80);
            Item.rare = ItemRarityID.Green;
            Item.defense = 5;
        }

        public override void UpdateEquip(Player player) => PlayerAir.AddCapacity(player, BreathPercent);

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddRecipeGroup(SoARecipeGroups.CopperBar, 15)
                .AddIngredient(ModContent.ItemType<SteelBar>(), 8)
                .AddIngredient(ItemID.Gel, 20)
                .AddIngredient(ModContent.ItemType<Rubber>(), 3)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
