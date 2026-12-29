using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ObjectData;
using SoADev.Content.Items.Materials.FishingDrops;

namespace SoADev.Content.Tiles.Nature
{
    // Выброшенное морем: находка на песке, подбирается правой кнопкой или киркой.
    // Лист 144x22, клетка 22x20: гребешок, звезда, витая раковина, бутылка, водоросли, поплавок.
    // Приносит их ночной прилив — Common/Systems/Tide/TideFlotsam
    public class Flotsam_tile : ModTile
    {
        public const int StyleCount = 6;
        private const int CellWidth = 22, CellHeight = 20, CellStep = CellWidth + 2;

        private static readonly int[] RareShells = [ItemID.JunoniaShell, ItemID.LightningWhelkShell, ItemID.TulipShell];

        public override void SetStaticDefaults()
        {
            Main.tileFrameImportant[Type] = true;
            Main.tileNoAttach[Type] = true;
            Main.tileNoFail[Type] = true;
            Main.tileLavaDeath[Type] = true;
            TileID.Sets.BreakableWhenPlacing[Type] = true;

            TileObjectData.newTile.CopyFrom(TileObjectData.Style1x1);
            TileObjectData.newTile.CoordinateWidth = CellWidth;
            TileObjectData.newTile.CoordinateHeights = [CellHeight];
            TileObjectData.newTile.DrawYOffset = -2;
            TileObjectData.newTile.AnchorValidTiles = [ModContent.TileType<Tidesand_tile>()];
            TileObjectData.newTile.WaterPlacement = Terraria.Enums.LiquidPlacement.Allowed;
            TileObjectData.newTile.LavaDeath = true;
            TileObjectData.newTile.StyleHorizontal = true;
            TileObjectData.addTile(Type);

            DustType = DustID.Pearlsand;
            HitSound = SoundID.Dig;
            AddMapEntry(new Color(238, 191, 166), CreateMapEntryName());
        }

        public override void NumDust(int i, int j, bool fail, ref int num) => num = 3;

        private static int StyleAt(int i, int j) => Main.tile[i, j].TileFrameX / CellStep;

        public override IEnumerable<Item> GetItemDrops(int i, int j)
        {
            switch (StyleAt(i, j))
            {
                case 0:
                    yield return new Item(ItemID.Seashell);
                    break;
                case 1:
                    yield return new Item(ItemID.Starfish);
                    break;
                case 2:
                    yield return new Item(Main.rand.Next(RareShells));
                    break;
                case 3:
                    yield return new Item(ItemID.Bottle);
                    if (Main.rand.NextBool(3))
                        yield return new Item(ModContent.ItemType<SunkenTackle>());
                    break;
                case 4:
                    yield return new Item(ItemID.Seashell);
                    if (Main.rand.NextBool(3))
                        yield return new Item(ItemID.LimeKelp);
                    break;
                default:
                    yield return new Item(ItemID.Rope, Main.rand.Next(8, 17));
                    if (Main.rand.NextBool(4))
                        yield return new Item(ModContent.ItemType<SunkenTackle>());
                    break;
            }
        }

        public override bool RightClick(int i, int j)
        {
            WorldGen.KillTile(i, j);
            if (Main.netMode == NetmodeID.MultiplayerClient)
                NetMessage.SendData(MessageID.TileManipulation, -1, -1, NetworkText.Empty, 0, i, j);
            return true;
        }

        public override void MouseOver(int i, int j)
        {
            Player player = Main.LocalPlayer;
            player.noThrow = 2;
            player.cursorItemIconEnabled = true;
            player.cursorItemIconID = StyleAt(i, j) switch
            {
                1 => ItemID.Starfish,
                2 => ItemID.JunoniaShell,
                3 => ItemID.Bottle,
                5 => ItemID.Rope,
                _ => ItemID.Seashell,
            };
        }
    }
}
