using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Materials
{
    // Сталь: железо, закалённое углём из дерева. Идёт на костюм ныряльщика (DiverSuit)
    public class SteelBar : ModItem
    {
        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 25;
            ItemID.Sets.SortingPriorityMaterials[Type] = ItemID.Sets.SortingPriorityMaterials[ItemID.TungstenBar];
        }

        public override void SetDefaults()
        {
            Item.width = 32;
            Item.height = 24;
            Item.maxStack = Item.CommonMaxStack;
            Item.value = Item.sellPrice(silver: 6);
            Item.rare = ItemRarityID.Blue;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddRecipeGroup(RecipeGroupID.IronBar, 2)
                .AddRecipeGroup(RecipeGroupID.Wood, 5)
                .AddTile(TileID.Furnaces)
                .Register();
        }
    }
}
