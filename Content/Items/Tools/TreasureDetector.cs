using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Weapons;
using SoA.Content.Projectiles;

namespace SoA.Content.Items.Tools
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
                .AddRecipeGroup(RecipeGroupID.IronBar, 8)
                .AddRecipeGroup(SoARecipeGroups.CopperBar, 6)
                .AddIngredient(ItemID.MeteoriteBar, 10) // метеорит падает только после разбитой сферы — раньше детектор не собрать
                .AddIngredient(ItemID.Glass, 2)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
