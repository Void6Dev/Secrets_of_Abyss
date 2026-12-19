using Terraria;

namespace SoA.Common.Utils
{
    // Тайл с узором крупнее одной клетки (4×2 тайла, от мировых координат) и своей кромкой на скосах
    // и вогнутых углах. Лист: сверху обычная раскладка 288×270, под ней 8 рядов фаз узора по 79 форм.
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

        // Скос соседа того же типа; -1 — соседа нет
        private static int SlopeAt(int i, int j, int type)
        {
            if (!WorldGen.InWorld(i, j)) return -1;
            Tile tile = Main.tile[i, j];
            return tile.HasTile && tile.TileType == type ? (int)tile.Slope : -1;
        }

        private static bool HalfAt(int i, int j) => WorldGen.InWorld(i, j) && Main.tile[i, j].HasTile && Main.tile[i, j].IsHalfBlock;

        public static void PickFrame(int type, int i, int j, ref int frameXOffset, ref int frameYOffset)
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

            int row = j % PatternY * PatternX + i % PatternX;
            frameXOffset = column * Cell - tile.TileFrameX;
            frameYOffset = SheetTop + row * Cell - tile.TileFrameY;
        }
    }
}
