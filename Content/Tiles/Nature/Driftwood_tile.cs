using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.Enums;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace SoA.Content.Tiles.Nature
{
    // Коряга, выброшенная морем. Лист 216x36: четыре варианта 3x2 (ствол, рогатина, дуга, корень)
    public class Driftwood_tile : ModTile
    {
        public const int StyleCount = 4;
        private const int MinWood = 3, MaxWood = 6;

        public override void SetStaticDefaults()
        {
            Main.tileFrameImportant[Type] = true;
            Main.tileNoAttach[Type] = true;
            Main.tileLavaDeath[Type] = true;
            TileID.Sets.BreakableWhenPlacing[Type] = true;

            TileObjectData.newTile.CopyFrom(TileObjectData.Style3x2);
            TileObjectData.newTile.Origin = new Point16(1, 1);
            TileObjectData.newTile.CoordinateHeights = new[] { 16, 18 };
            TileObjectData.newTile.AnchorBottom = new AnchorData(AnchorType.SolidTile, 3, 0);
            TileObjectData.newTile.AnchorValidTiles = new[]
            {
                ModContent.TileType<Tidesand_tile>(),
                ModContent.TileType<Tidestone_tile>()
            };
            TileObjectData.newTile.WaterPlacement = LiquidPlacement.Allowed;
            TileObjectData.newTile.LavaDeath = true;
            TileObjectData.newTile.RandomStyleRange = StyleCount;
            TileObjectData.newTile.StyleHorizontal = true;
            TileObjectData.addTile(Type);

            DustType = DustID.t_BorealWood;
            HitSound = SoundID.Dig;
            AddMapEntry(new Color(144, 138, 133), CreateMapEntryName());
        }

        public override void NumDust(int i, int j, bool fail, ref int num) => num = fail ? 1 : 3;

        public override IEnumerable<Item> GetItemDrops(int i, int j)
        {
            yield return new Item(ItemID.PalmWood, Main.rand.Next(MinWood, MaxWood + 1));
        }
    }
}
