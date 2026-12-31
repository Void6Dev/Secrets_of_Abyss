using Terraria;
using Terraria.ModLoader;
using Terraria.ID;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Content.Items.Placeables
{
    public class SwollenStone : ModItem
    {
        public override void SetStaticDefaults() => Item.ResearchUnlockCount = 100;

        public override void SetDefaults()
        {
            Item.width = 16;
            Item.height = 16;
            Item.maxStack = 9999;
            Item.value = 0;
            Item.rare = ItemRarityID.White;

            Item.useStyle = ItemUseStyleID.Swing;
            Item.useTime = 10;
            Item.useAnimation = 15;
            Item.autoReuse = true;

            Item.consumable = true;
            Item.createTile = ModContent.TileType<SwollenStone_tile>();
        }
    }
}
