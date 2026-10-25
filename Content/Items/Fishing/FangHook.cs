using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Content.Items.Materials;

namespace SoA.Content.Items.Fishing
{
    // Клыковый крючок: ихтиоклык, насаженный на ржавые крючки из снастей деревни.
    // Компонент Удочки прилива.
    // Спрайт — сгенерированная заглушка (pixelgen) до собственного арта
    public class FangHook : ModItem
    {
        public override void SetDefaults()
        {
            Item.width = 20;
            Item.height = 20;
            Item.maxStack = 9999;
            Item.value = Item.sellPrice(silver: 80);
            Item.rare = ItemRarityID.Orange;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ModContent.ItemType<Ichthyofang>(), 4)
                .AddIngredient(ModContent.ItemType<SunkenTackle>(), 6)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
