using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Materials
{
    // Резина: материал для ванильных аксессуаров (VanillaAccessoryRecipes), падает с гарпунщика — это его шланг.
    public class Rubber : ModItem
    {
        public override void SetDefaults()
        {
            Item.width = 36;
            Item.height = 30;
            Item.maxStack = 9999;
            Item.value = Item.sellPrice(silver: 1);
            Item.rare = ItemRarityID.White;
        }
    }
}
