using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Content.Items.Placeables
{
    // Проклятый череп: один на мир, стоит в своей комнате в данже (SkullRoomPass).
    // Из тайла выпадает «Кость в горле», а не он сам, поэтому игроку его не достать: предмет есть только в dev-сборке
    public class CursedSkull : ModItem
    {
#if SOA_DEV
        public override bool IsLoadingEnabled(Mod mod) => true;
#else
        public override bool IsLoadingEnabled(Mod mod) => false;
#endif

        public override void SetDefaults()
        {
            Item.DefaultToPlaceableTile(ModContent.TileType<CursedSkull_tile>());
            Item.width = 32;
            Item.height = 32;
            Item.maxStack = 9999;
            Item.rare = ItemRarityID.Orange;
        }
    }
}
