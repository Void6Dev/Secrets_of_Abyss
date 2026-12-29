using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.Enums;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace SoADev.Content.Tiles.Furniture
{
    // Дубовая бочка: декор без хранилища. Верх — стол и твёрдая крышка,
    // поэтому бочки ставятся друг на друга (и на стык двух — пирамидой), а сверху можно
    // поставить бутылки и свечи. На бочку, стоящую на стыке двух, — только бочки и свинью-копилку
    // (CaskPlacementRules).
    // Арт — иконка предмета (рисует пользователь), лист тайлов из неё собирает Docs/tools/cask_tiles.py
    public class OakCask_tile : ModTile
    {
        public override void SetStaticDefaults()
        {
            Main.tileFrameImportant[Type] = true;
            Main.tileNoAttach[Type] = true;
            Main.tileTable[Type] = true;
            Main.tileSolidTop[Type] = true;
            Main.tileLavaDeath[Type] = true;

            TileID.Sets.DisableSmartCursor[Type] = true;

            DustType = DustID.WoodFurniture;
            AddMapEntry(new Color(152, 110, 70), CreateMapEntryName());

            CaskTiles.SetupObjectData();
            TileObjectData.addTile(Type);
        }

        public override void NumDust(int i, int j, bool fail, ref int num) => num = fail ? 1 : 3;
    }

    internal static class CaskTiles
    {
        public const int StyleWidth = 36;

        // Бочка на стыке двух нижних: под её левой половиной — правая половина одной бочки,
        // под правой — левая половина другой. Рисуется по сетке, без опускания в ложбинку:
        // твёрдый верх тайла сдвинуть нельзя, и опущенная крышка расходилась бы с опорой
        public static bool IsBetween(int i, int j)
        {
            Tile tile = Main.tile[i, j];
            if (!IsCask(tile))
                return false;
            int left = i - tile.TileFrameX % StyleWidth / 18;
            int below = j - tile.TileFrameY / 18 + 2;
            Tile underLeft = Main.tile[left, below], underRight = Main.tile[left + 1, below];
            return IsCask(underLeft) && IsCask(underRight) && underLeft.TileFrameY == 0 && underRight.TileFrameY == 0
                && underLeft.TileFrameX % StyleWidth != 0;
        }

        public static bool IsCask(Tile tile) => tile.HasTile
            && (tile.TileType == ModContent.TileType<OakCask_tile>() || tile.TileType == ModContent.TileType<WineCask_tile>());

        public static void SetupObjectData()
        {
            TileObjectData.newTile.CopyFrom(TileObjectData.Style2x2);
            // Нижний ряд спрайта уходит на 2 px в пол, как у ванильных бочек и сундуков.
            // На другой бочке он прячется под её верхним краем: нижние тайлы рисуются позже
            TileObjectData.newTile.CoordinateHeights = new[] { 16, 18 };
            // Table: дубовая бочка (и любые столы) держит бочку над собой
            TileObjectData.newTile.AnchorBottom = new AnchorData(
                AnchorType.SolidTile | AnchorType.SolidWithTop | AnchorType.Table, 2, 0);
            TileObjectData.newTile.LavaDeath = true;
        }
    }
}
