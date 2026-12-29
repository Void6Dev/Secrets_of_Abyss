using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Drawing;
using Terraria.ID;

namespace SoADev.Common.Utils
{
    // Тайл с узором крупнее одной клетки (по умолчанию 4×2 тайла, от мировых координат) и своей кромкой на скосах
    // и вогнутых углах. Лист: сверху обычная раскладка 288×270, под ней по ряду из 79 форм на каждую фазу узора.
    // Вызывать из AnimateIndividualTile: сам кадр тайла (TileFrameX/Y) остаётся ванильным
    public static class PatternTile
    {
        private const int PatternX = 4, PatternY = 2, Cell = 18, SheetTop = 270;
        private const int SlopeColumn = 47, JointColumn = 63;
        private const int Up = 1, Right = 2, Down = 4, Left = 8, UpRight = 16, DownRight = 32, DownLeft = 64, UpLeft = 128;

        private static readonly int[] MaskColumn = BuildMaskColumns();

        // Бит — открытая сторона или угол. Угол важен, только если обе стороны рядом с ним закрыты
        private static int Normalize(int mask)
        {
            if ((mask & (Up | Right)) != 0) mask &= ~UpRight;
            if ((mask & (Down | Right)) != 0) mask &= ~DownRight;
            if ((mask & (Down | Left)) != 0) mask &= ~DownLeft;
            if ((mask & (Up | Left)) != 0) mask &= ~UpLeft;
            return mask;
        }

        private static int[] BuildMaskColumns()
        {
            var columns = new int[256];
            int next = 0;
            for (int mask = 0; mask < 256; mask++)
                if (Normalize(mask) == mask)
                    columns[mask] = next++;
            return columns;
        }

        // Номер куска узора в этой клетке, он же номер ряда листа
        public static int Phase(int i, int j, int patternX = PatternX, int patternY = PatternY)
            => j % patternY * patternX + i % patternX;

        // Скос соседа того же типа; -1 — соседа нет
        private static int SlopeAt(int i, int j, int type)
        {
            if (!WorldGen.InWorld(i, j)) return -1;
            Tile tile = Main.tile[i, j];
            return tile.HasTile && tile.TileType == type ? (int)tile.Slope : -1;
        }

        private static bool HalfAt(int i, int j) => WorldGen.InWorld(i, j) && Main.tile[i, j].HasTile && Main.tile[i, j].IsHalfBlock;

        public static void PickFrame(int type, int i, int j, ref int frameXOffset, ref int frameYOffset,
            int patternX = PatternX, int patternY = PatternY)
        {
            // Рядом с полублоками игра берёт куски из фиксированных мест обычной раскладки
            if (HalfAt(i, j) || HalfAt(i - 1, j) || HalfAt(i + 1, j)) return;

            int up = SlopeAt(i, j - 1, type), down = SlopeAt(i, j + 1, type);
            int left = SlopeAt(i - 1, j, type), right = SlopeAt(i + 1, j, type);
            bool upOpen = up is not (0 or 1 or 2), downOpen = down is not (0 or 3 or 4) || HalfAt(i, j + 1);
            bool leftOpen = left is not (0 or 2 or 4), rightOpen = right is not (0 or 1 or 3);

            Tile tile = Main.tile[i, j];
            int slope = (int)tile.Slope;
            int column;
            if (slope > 0)
            {
                bool flatOpen = slope <= 2 ? downOpen : upOpen;
                bool sideOpen = slope is 1 or 3 ? leftOpen : rightOpen;
                column = SlopeColumn + (slope - 1) * 4 + (flatOpen ? 1 : 0) + (sideOpen ? 2 : 0);
            }
            else
            {
                int mask = (upOpen ? Up : 0) | (rightOpen ? Right : 0) | (downOpen ? Down : 0) | (leftOpen ? Left : 0);
                if (SlopeAt(i - 1, j - 1, type) is -1 or 3) mask |= UpLeft;
                if (SlopeAt(i + 1, j - 1, type) is -1 or 4) mask |= UpRight;
                if (SlopeAt(i - 1, j + 1, type) is -1 or 1) mask |= DownLeft;
                if (SlopeAt(i + 1, j + 1, type) is -1 or 2) mask |= DownRight;
                mask = Normalize(mask);
                column = MaskColumn[mask];

                // Угол, к которому с обеих сторон подходят скосы: кромка идёт по диагонали не ломаясь
                int joint = (mask & ~(Up | Right | Down | Left)) switch
                {
                    UpRight when up == 1 && right == 1 => (downOpen ? 1 : 0) + (leftOpen ? 2 : 0),
                    DownRight when down == 3 && right == 3 => 4 + (upOpen ? 1 : 0) + (leftOpen ? 2 : 0),
                    DownLeft when down == 4 && left == 4 => 8 + (upOpen ? 1 : 0) + (rightOpen ? 2 : 0),
                    UpLeft when up == 2 && left == 2 => 12 + (downOpen ? 1 : 0) + (rightOpen ? 2 : 0),
                    _ => -1
                };
                if (joint >= 0) column = JointColumn + joint;
            }

            int row = Phase(i, j, patternX, patternY);
            frameXOffset = column * Cell - tile.TileFrameX;
            frameYOffset = SheetTop + row * Cell - tile.TileFrameY;
        }

        // Свечение поверх блока, вызывать из PostDraw: он срабатывает и в полной темноте, где сам блок игра не рисует.
        // У листа свечения та же раскладка. Скосы и полублоки игра режет на столбцы, там свечения нет;
        // клетка рядом с полублоком (без сдвига кадра) тоже собрана из кусков
        public static void DrawGlow(SpriteBatch spriteBatch, int i, int j, Texture2D glow, Color color,
            int patternX = PatternX, int patternY = PatternY)
        {
            Tile tile = Main.tile[i, j];
            if (tile.Slope != SlopeType.Solid || tile.IsHalfBlock || !TileDrawing.IsVisible(tile))
                return;

            int frameX = 0, frameY = 0;
            PickFrame(tile.TileType, i, j, ref frameX, ref frameY, patternX, patternY);
            if (frameY == 0)
                return;

            int zero = Main.drawToScreen ? 0 : Main.offScreenRange;
            var position = new Vector2(i * 16 - (int)Main.screenPosition.X + zero, j * 16 - (int)Main.screenPosition.Y + zero);
            spriteBatch.Draw(glow, position, new Rectangle(tile.TileFrameX + frameX, tile.TileFrameY + frameY, 16, 16), color);
        }

        // Край листа с дикой породой выщерблен. Со стороны чужого блока выбоины закрываются тёмным,
        // иначе в стыке видны дырки. Вызывать из PreDraw
        public static void FillEdgeGaps(SpriteBatch spriteBatch, int i, int j, Color gapColor)
        {
            Tile tile = Main.tile[i, j];
            if (tile.Slope != SlopeType.Solid || tile.IsHalfBlock || !TileDrawing.IsVisible(tile))
                return;

            Color light = Lighting.GetColor(i, j, gapColor);
            if (light.R + light.G + light.B == 0)
                return;

            int type = tile.TileType;
            bool left = IsForeign(i - 1, j, type), right = IsForeign(i + 1, j, type);
            bool up = IsForeign(i, j - 1, type), down = IsForeign(i, j + 1, type);
            if (left) FillGap(spriteBatch, i, j, 0, 0, 2, 16, light);
            if (right) FillGap(spriteBatch, i, j, 14, 0, 2, 16, light);
            if (up) FillGap(spriteBatch, i, j, 0, 0, 16, 2, light);
            if (down) FillGap(spriteBatch, i, j, 0, 14, 16, 2, light);

            // На углах выбоина глубже на один арт-пиксель
            for (int dx = -1; dx <= 1; dx += 2)
                for (int dy = -1; dy <= 1; dy += 2)
                    if (IsSolid(i + dx, j) && IsSolid(i, j + dy)
                        && ((dx < 0 ? left : right) || (dy < 0 ? up : down) || IsForeign(i + dx, j + dy, type)))
                        FillGap(spriteBatch, i, j, dx < 0 ? 0 : 12, dy < 0 ? 0 : 12, 4, 4, light);
        }

        private static bool IsSolid(int i, int j) => WorldGen.InWorld(i, j) && WorldGen.SolidTile(i, j);

        private static bool IsForeign(int i, int j, int type) => IsSolid(i, j) && Main.tile[i, j].TileType != type;

        private static void FillGap(SpriteBatch spriteBatch, int i, int j, int x, int y, int width, int height, Color light)
        {
            int zero = Main.drawToScreen ? 0 : Main.offScreenRange;
            var area = new Rectangle(
                i * 16 - (int)Main.screenPosition.X + zero + x,
                j * 16 - (int)Main.screenPosition.Y + zero + y, width, height);
            spriteBatch.Draw(TextureAssets.MagicPixel.Value, area, new Rectangle(0, 0, 1, 1), light);
        }
    }
}
