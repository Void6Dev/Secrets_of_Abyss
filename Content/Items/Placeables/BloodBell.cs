using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Tiles.Furniture;

namespace SoADev.Content.Items.Placeables
{
    // Кровавый колокол, добыча старосты (DrownedElder): висит под потолком, ПКМ ночью зовёт кровавую луну
    public class BloodBell : ModItem
    {
        public override void SetStaticDefaults() => Item.ResearchUnlockCount = 1;

        public override void SetDefaults()
        {
            Item.DefaultToPlaceableTile(ModContent.TileType<BloodBell_tile>());
            Item.width = 32;
            Item.height = 34;
            Item.maxStack = 9999;
            Item.value = Item.sellPrice(gold: 1);
            Item.rare = ItemRarityID.Blue;
        }
    }
}
