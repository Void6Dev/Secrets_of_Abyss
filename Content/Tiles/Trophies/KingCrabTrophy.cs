using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace SoADev.Content.Tiles.Trophies
{
    // Трофей Короля-краба: вешается на стену, 3x3 тайла, как ванильные трофеи.
    // Текстура — KingCrabTrophy.png рядом, цельная картинка 48x48 без зазоров между тайлами
    // (исходник Docs/art_sources/KingCrabTrophy.aseprite, экспорт x2).
    public class KingCrabTrophy : ModTile
    {
        public override void SetStaticDefaults()
        {
            Main.tileFrameImportant[Type] = true;
            Main.tileLavaDeath[Type] = true;
            TileID.Sets.FramesOnKillWall[Type] = true; // падает, если сломать стену за ним
            TileID.Sets.DisableSmartCursor[Type] = true;

            TileObjectData.newTile.CopyFrom(TileObjectData.Style3x3Wall);
            // Ванильные листы режут картинку на тайлы 16x16 с зазором 2px.
            // Наш PNG цельный, поэтому зазор 0. Картинка 48x48 — все ряды по 16
            // (если снова сделать её ниже, последнее число = высота - 32).
            TileObjectData.newTile.CoordinatePadding = 0;
            TileObjectData.newTile.CoordinateHeights = new[] { 16, 16, 16 };
            TileObjectData.newTile.StyleWrapLimit = 36;
            TileObjectData.addTile(Type);

            DustType = DustID.WoodFurniture;
            AddMapEntry(new Color(120, 85, 60), Language.GetText("MapObject.Trophy"));
        }
    }
}
