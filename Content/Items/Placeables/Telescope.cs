using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Tiles.Furniture;

namespace SoADev.Content.Items.Placeables
{
    // Телескоп: ставится на пол, ПКМ — посмотреть на небо (Common/Systems/Telescope)
    public class Telescope : ModItem
    {
        public override void SetDefaults()
        {
            Item.DefaultToPlaceableTile(ModContent.TileType<Telescope_tile>());
            Item.width = 34;
            Item.height = 32;
            Item.maxStack = 9999;
            Item.value = Item.sellPrice(gold: 1);
            Item.rare = ItemRarityID.Green;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.Lens, 2)
                .AddIngredient(ItemID.Glass, 6)
                .AddRecipeGroup("SoADev:GoldBar", 8)
                .AddRecipeGroup(RecipeGroupID.Wood, 10)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
