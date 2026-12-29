using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Tiles.Furniture;

namespace SoADev.Content.Items.Placeables
{
    // Декоративные бочки без хранилища: ставятся друг на друга.
    public class OakCask : ModItem
    {
        public override void SetDefaults()
        {
            Item.DefaultToPlaceableTile(ModContent.TileType<OakCask_tile>());
            Item.width = 24;
            Item.height = 28;
            Item.maxStack = 9999;
            Item.value = Item.sellPrice(copper: 60);
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddRecipeGroup(RecipeGroupID.Wood, 8)
                .AddRecipeGroup(RecipeGroupID.IronBar)
                .AddTile(TileID.Sawmill)
                .Register();
        }
    }

    public class WineCask : ModItem
    {
        public override void SetDefaults()
        {
            Item.DefaultToPlaceableTile(ModContent.TileType<WineCask_tile>());
            Item.width = 24;
            Item.height = 28;
            Item.maxStack = 9999;
            Item.value = Item.sellPrice(silver: 1);
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient<OakCask>()
                .AddIngredient(ItemID.Ale)
                .AddTile(TileID.Kegs)
                .Register();
        }
    }
}
