using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using Terraria.ObjectData;

namespace SoADev.Content.Tiles.Furniture.Sets
{
    // Свет набора: слева в листе горит, справа погашен. Переключается проводом, горит и под водой
    public class LightTile(FurnitureSet set, FurnitureKind kind) : FurnitureTile(set, kind)
    {
        public override void SetStaticDefaults()
        {
            base.SetStaticDefaults();
            TileID.Sets.CanDropFromRightClick[Type] = Kind == FurnitureKind.Candle;
        }

        private static bool IsLit(int i, int j, TileObjectData data) => Main.tile[i, j].TileFrameX < data.CoordinateFullWidth;

        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            bool atFlame = Kind != FurnitureKind.Lamp || Main.tile[i, j].TileFrameY == 0;
            if (atFlame && IsLit(i, j, TileObjectData.GetTileData(Type, 0)))
                (r, g, b) = (Set.Light.X, Set.Light.Y, Set.Light.Z);
        }

        public override void HitWire(int i, int j)
        {
            TileObjectData data = TileObjectData.GetTileData(Type, 0);
            Point16 corner = TopLeft(i, j);
            int shift = IsLit(i, j, data) ? data.CoordinateFullWidth : -data.CoordinateFullWidth;
            for (int x = corner.X; x < corner.X + data.Width; x++)
            {
                for (int y = corner.Y; y < corner.Y + data.Height; y++)
                {
                    Main.tile[x, y].TileFrameX += (short)shift;
                    Wiring.SkipWire(x, y);   // один сигнал — одно переключение
                }
            }
            if (Main.netMode != NetmodeID.SinglePlayer)
                NetMessage.SendTileSquare(-1, corner.X, corner.Y, data.Width, data.Height);
        }

        public override void MouseOver(int i, int j)
        {
            if (Kind == FurnitureKind.Candle)
                ShowCursorIcon(Drop);
        }
    }

    // Люстра и подвесной фонарь: качаются на ветру и от игрока, поэтому рисует их не обычный проход тайлов
    public class HangingLightTile(FurnitureSet set, FurnitureKind kind) : LightTile(set, kind)
    {
        public override void SetStaticDefaults()
        {
            base.SetStaticDefaults();
            TileID.Sets.MultiTileSway[Type] = true;
        }

        // Проход качающихся тайлов сам поднимает их на 2 px, сдвиг из TileObjectData нужен только призраку при установке
        public override void SetDrawPositions(int i, int j, ref int width, ref int offsetY, ref int height, ref short tileFrameX, ref short tileFrameY)
            => offsetY = 0;

        public override bool PreDraw(int i, int j, SpriteBatch spriteBatch)
        {
            if (TopLeft(i, j) == new Point16(i, j))
                Main.instance.TilesRenderer.AddSpecialPoint(i, j, TileDrawing.TileCounterType.MultiTileVine);
            return false;
        }
    }
}
