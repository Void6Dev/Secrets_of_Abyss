using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Materials.MonsterDrops;
using SoADev.Content.Tiles.Furniture;
using SoADev.Content.Tiles.Lighthouse;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Content.Items.Placeables
{
    // Королевский приливный алтарь: генерируется в затонувшем галеоне,
    // можно выкопать и перенести или скрафтить заново
    public class CrabRoyalAltar : ModItem
    {
        public override void SetDefaults()
        {
            Item.width = 26;
            Item.height = 30;
            Item.maxStack = 9999;
            Item.value = Item.sellPrice(gold: 1);
            Item.rare = ItemRarityID.Blue;

            Item.useStyle = ItemUseStyleID.Swing;
            Item.useTime = 10;
            Item.useAnimation = 15;
            Item.autoReuse = true;
            Item.useTurn = true;

            Item.consumable = true;
            Item.createTile = ModContent.TileType<CrabRoyalAltar_tile>();
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddRecipeGroup(SoARecipeGroups.GoldBar, 10)
                .AddIngredient(ModContent.ItemType<Tidestone>(), 25)
                .AddIngredient(ModContent.ItemType<Ichthyofang>(), 5)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
