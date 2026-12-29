using Terraria;
using Terraria.Enums;
using Terraria.ModLoader;
using SoADev.Content.Tiles.Lighthouse;

namespace SoADev.Content.Items.Placeables
{
    // Пилон Ничьего берега: продаёт смотрительница маяка, цена как у ванильных пилонов
    public class NobodysShorePylon : ModItem
    {
        public override void SetDefaults()
        {
            Item.DefaultToPlaceableTile(ModContent.TileType<NobodysShorePylon_tile>());
            Item.SetShopValues(ItemRarityColor.Blue1, Item.buyPrice(gold: 10));
        }
    }
}
