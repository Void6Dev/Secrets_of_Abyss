using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Weapons;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Tools
{
    // Металлоискатель: ищет вещи, закопанные в песке пустынь, у оазисов и на пляжах (BuriedFindSystem).
    // Работает, пока он в руках; писк, поза и раскопки — TreasureDetectorHoldout.
    // Название в английском — Treasure Detector: Metal Detector уже есть в ванили, это деталь мобильника
    public class TreasureDetector : ModItem
    {
        public override void SetDefaults()
        {
            Item.width = 40;
            Item.height = 38;
            Item.noUseGraphic = true;
            Item.rare = ItemRarityID.Blue;
            Item.value = Item.sellPrice(silver: 40);
        }

        public override void HoldItem(Player player) => HeldProjectiles.EnsureHoldout<TreasureDetectorHoldout>(player);

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddRecipeGroup(SoARecipeGroups.CopperBar, 10)
                .AddIngredient(ItemID.Glass, 3)
                .AddRecipeGroup(RecipeGroupID.IronBar, 2)
                .AddRecipeGroup(RecipeGroupID.PressurePlate) // серая делается из камня — PressurePlateRecipe
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
