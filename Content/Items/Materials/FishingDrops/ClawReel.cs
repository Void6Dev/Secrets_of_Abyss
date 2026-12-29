using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Materials.MonsterDrops;

namespace SoADev.Content.Items.Materials.FishingDrops
{
    // Клешневая катушка: шарнир клешни Короля-краба вместо барабана.
    // Компонент Удочки прилива, открывается только после босса.
    // Спрайт — сгенерированная заглушка (pixelgen) до собственного арта
    public class ClawReel : ModItem
    {
        public override void SetDefaults()
        {
            Item.width = 24;
            Item.height = 24;
            Item.maxStack = 9999;
            Item.value = Item.sellPrice(gold: 1);
            Item.rare = ItemRarityID.Blue;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ModContent.ItemType<RoyalChitin>(), 3)
                .AddIngredient(ModContent.ItemType<SunkenTackle>(), 5)
                .AddRecipeGroup(RecipeGroupID.IronBar, 10)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
