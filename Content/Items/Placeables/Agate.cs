using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Content.Items.Placeables
{
    public class Agate : ModItem
    {
        public override void SetStaticDefaults() => Item.ResearchUnlockCount = 100;

        public override void SetDefaults()
        {
            Item.DefaultToPlaceableTile(ModContent.TileType<Agate_tile>());
            Item.width = 16;
            Item.height = 16;
        }
    }
}
