using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Tiles.Furniture;
using SoADev.Content.Tiles.Lighthouse;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Content.Items.Placeables
{
    // Маячная цепь: вешается под лампой маяка, зажатой ПКМ поворачивает луч за мышью.
    public class LighthouseChain : ModItem
    {
        public override void SetDefaults()
        {
            Item.DefaultToPlaceableTile(ModContent.TileType<LighthouseChain_tile>());
            Item.width = 12;
            Item.height = 28;
            Item.maxStack = 9999;
            Item.value = Item.sellPrice(copper: 40);
        }

        public override void AddRecipes()
        {
            CreateRecipe(5)
                .AddIngredient(ItemID.Chain, 5)
                .AddIngredient(ItemID.Wire, 5)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
