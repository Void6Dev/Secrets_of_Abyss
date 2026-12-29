using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.Enums;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.Telescope;
using SoADev.Content.Items.Placeables;

namespace SoADev.Content.Tiles.Furniture
{
    // Телескоп 3x3 на треноге, смотрит в ту же сторону, что и поставивший. ПКМ — прильнуть к окуляру
    // (TelescopeView). Под землёй неба нет: труба только дрожит. Лист: слева — влево, справа — вправо
    public class Telescope_tile : ModTile
    {
        private const int Cell = 18, Size = 3;

        public override void SetStaticDefaults()
        {
            Main.tileFrameImportant[Type] = true;
            Main.tileNoAttach[Type] = true;
            Main.tileLavaDeath[Type] = true;
            TileID.Sets.DisableSmartCursor[Type] = true;

            TileObjectData.newTile.CopyFrom(TileObjectData.Style3x3);
            TileObjectData.newTile.CoordinateHeights = [16, 16, 16];
            TileObjectData.newTile.DrawYOffset = 2;
            TileObjectData.newTile.StyleHorizontal = true;
            TileObjectData.newTile.Direction = TileObjectDirection.PlaceLeft;
            TileObjectData.newTile.StyleMultiplier = 2;
            TileObjectData.newTile.StyleWrapLimit = 2;
            TileObjectData.newAlternate.CopyFrom(TileObjectData.newTile);
            TileObjectData.newAlternate.Direction = TileObjectDirection.PlaceRight;
            TileObjectData.addAlternate(1);
            TileObjectData.addTile(Type);

            DustType = DustID.Gold;
            AddMapEntry(new Color(214, 158, 62), CreateMapEntryName());
        }

        public override void NumDust(int i, int j, bool fail, ref int num) => num = fail ? 1 : 3;

        public override void MouseOver(int i, int j)
        {
            Player player = Main.LocalPlayer;
            player.noThrow = 2;
            player.cursorItemIconEnabled = true;
            player.cursorItemIconID = ModContent.ItemType<Telescope>();
        }

        public override bool RightClick(int i, int j)
        {
            Tile tile = Main.tile[i, j];
            Vector2 eye = new Vector2(i - tile.TileFrameX / Cell % Size + 1.5f, j - tile.TileFrameY / Cell + 0.5f) * 16f;
            if (j > Main.worldSurface)
            {
                SoundEngine.PlaySound(SoundID.MenuTick with { Pitch = -0.5f }, eye);
                WorldIconPing.ShowItem(eye - new Vector2(0f, 20f), ModContent.ItemType<Telescope>());
                return true;
            }
            TelescopeView.Look();
            return true;
        }
    }
}
