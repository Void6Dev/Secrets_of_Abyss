using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.Enums;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace SoADev.Content.Tiles.Nature
{
    // Росток просоленной пальмы: получается из жёлудя на Tidesand. Лист 108x36 — три варианта 1x2 обычной пальмы и три выгоревшей
    public class SaltPalmSapling_tile : ModTile
    {
        private const int StyleCount = 3;
        private const int GrowthChance = 20;   // раз в столько случайных обновлений, как у ванильных ростков

        public override void SetStaticDefaults()
        {
            Main.tileFrameImportant[Type] = true;
            Main.tileNoAttach[Type] = true;
            Main.tileLavaDeath[Type] = true;

            TileObjectData.newTile.Width = 1;
            TileObjectData.newTile.Height = 2;
            TileObjectData.newTile.Origin = new Point16(0, 1);
            TileObjectData.newTile.AnchorBottom = new AnchorData(AnchorType.SolidTile, 1, 0);
            TileObjectData.newTile.UsesCustomCanPlace = true;
            TileObjectData.newTile.CoordinateHeights = new[] { 16, 18 };
            TileObjectData.newTile.CoordinateWidth = 16;
            TileObjectData.newTile.CoordinatePadding = 2;
            TileObjectData.newTile.AnchorValidTiles = new[] { ModContent.TileType<Tidesand_tile>() };
            TileObjectData.newTile.StyleHorizontal = true;
            TileObjectData.newTile.DrawFlipHorizontal = true;
            TileObjectData.newTile.WaterPlacement = LiquidPlacement.NotAllowed;
            TileObjectData.newTile.LavaDeath = true;
            TileObjectData.newTile.RandomStyleRange = StyleCount;
            TileObjectData.newTile.StyleMultiplier = StyleCount;
            TileObjectData.addTile(Type);

            TileID.Sets.TreeSapling[Type] = true;
            TileID.Sets.CommonSapling[Type] = true;
            TileID.Sets.SwaysInWindBasic[Type] = true;

            AddMapEntry(new Color(65, 134, 116), Language.GetText("MapObject.Sapling"));
            DustType = DustID.t_BorealWood;
            AdjTiles = new int[] { TileID.Saplings };
        }

        // Росток того же цвета, что и пальма, которая из него вырастет
        public override void AnimateIndividualTile(int type, int i, int j, ref int frameXOffset, ref int frameYOffset)
        {
            if (BleachedSaltPalm.GrowsAt(i))
                frameXOffset = StyleCount * 18;
        }

        public override void NumDust(int i, int j, bool fail, ref int num) => num = fail ? 1 : 3;

        public override void RandomUpdate(int i, int j)
        {
            if (!WorldGen.genRand.NextBool(GrowthChance))
                return;
            if (WorldGen.GrowPalmTree(i, j) && WorldGen.PlayerLOS(i, j))
                WorldGen.TreeGrowFXCheck(i, j);
        }

        public override void SetSpriteEffects(int i, int j, ref Microsoft.Xna.Framework.Graphics.SpriteEffects effects)
        {
            if (i % 2 == 0)
                effects = Microsoft.Xna.Framework.Graphics.SpriteEffects.FlipHorizontally;
        }
    }
}
