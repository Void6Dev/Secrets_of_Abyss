using Terraria.ModLoader;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Content.Items.Placeables
{
    public class Kelpwood : ModItem
    {
        public override void SetStaticDefaults() => Item.ResearchUnlockCount = 100;

        public override void SetDefaults()
        {
            Item.DefaultToPlaceableTile(ModContent.TileType<Kelpwood_tile>());
            Item.width = 16;
            Item.height = 16;
        }
    }
}
