using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Materials.MonsterDrops;

namespace SoADev.Content.Items.Materials.FishingDrops
{
    // Клыковый крючок: ихтиоклык, насаженный на ржавые крючки из снастей деревни.
    // Компонент Удочки прилива.
    // Спрайт — Docs/art_sources/FangHook.aseprite (экспорт --scale 2)
    public class FangHook : ModItem
    {
        public override void SetDefaults()
        {
            Item.width = 32;
            Item.height = 32;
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
