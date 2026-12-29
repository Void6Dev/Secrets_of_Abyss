using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Placeables
{
    // Трофей Короля-краба: 1/10 — с босса в Classic, в Expert и Master — из мешка (KingCrabBag)
    public class KingCrabTrophy : ModItem
    {
        // Пока отдельной иконки нет — в инвентаре рисуется сам трофей (игра его уменьшит).
        // Нарисуешь KingCrabTrophy.png в этой папке (32x32, исходник KingCrabTrophyItem.aseprite) —
        // удали эту строку.
        public override string Texture => "SoADev/Content/Tiles/Trophies/KingCrabTrophy";

        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 1;
        }

        public override void SetDefaults()
        {
            Item.DefaultToPlaceableTile(ModContent.TileType<Tiles.Trophies.KingCrabTrophy>());
            Item.width = 32;
            Item.height = 32;
            Item.maxStack = 9999;
            Item.rare = ItemRarityID.Blue;
            Item.value = Item.buyPrice(gold: 1);
        }
    }
}
