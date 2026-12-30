using Terraria;
using Terraria.ID;

namespace SoADev.Common.Utils
{
    // Стена с узором крупнее одной клетки: полоса в 8 тайлов, каждый ряд сдвинут на 3, поэтому повтор
    // идёт по диагонали и решётка не видна. Поверх узора редкие вставки (ракушка, барельеф, пролом) в два тайла.
    // Лист 576×288 — 16×8 кадров, больше в тайле не хранится (4 бита на столбец и 3 на строку):
    // 0..7 середина, 8·маска+фаза для масок 1..14, 120..125 вставки, 126 одиночная стена.
    // Вызывать из ModWall.WallFrame и возвращать false: ванильный выбор кадра тут не нужен
    public static class PatternWall
    {
        private const int Phases = 8, RowShift = 3, Columns = 16, Cell = 36;
        private const int Up = 1, Left = 2, AllNeighbours = 15;
        private const int AccentStart = 120, AccentPhases = 6, AccentRarity = 13, Lone = 126;

        // blendWith — стена, на которую заходит рваная кромка этой: иначе стык двух пород идёт по сетке тайлов.
        // Только вверх и влево: остальные соседи рисуются позже и всё равно закроют кромку
        public static void PickFrame(int i, int j, int style, int blendWith = -1)
        {
            int mask = style > AllNeighbours ? AllNeighbours : style;
            if (blendWith >= 0)
            {
                if (Main.tile[i, j - 1].WallType == blendWith) mask &= ~Up;
                if (Main.tile[i - 1, j].WallType == blendWith) mask &= ~Left;
            }

            int phase = Phase(i, j);
            SetFrame(i, j, mask switch
            {
                0 => Lone,
                AllNeighbours => phase,
                _ => Phases * mask + phase
            });

            if (phase < AccentPhases)
                PickAccent(i - (phase & 1), j, i, mask == AllNeighbours, blendWith);
        }

        private static int Phase(int i, int j) => (i + RowShift * j) % Phases;

        // Номер вставки в клетке (их три, каждая в два тайла) или -1
        public static int AccentAt(Tile tile)
        {
            int index = tile.WallFrameY / Cell * Columns + tile.WallFrameX / Cell - AccentStart;
            return index >= 0 && index < AccentPhases ? index / 2 : -1;
        }

        // Вставка живёт только целиком: игра обновляет кадр соседа не всегда, поэтому меняем обе половины сразу
        private static void PickAccent(int x, int j, int self, bool selfInner, int blendWith)
        {
            int other = self == x ? x + 1 : x;
            if (Main.tile[other, j].WallType != Main.tile[self, j].WallType || !IsInner(other, j, blendWith))
                return;

            bool accent = selfInner && IsAccentSpot(x, j);
            if (selfInner)
                SetFrame(self, j, Phase(self, j) + (accent ? AccentStart : 0));
            SetFrame(other, j, Phase(other, j) + (accent ? AccentStart : 0));
        }

        private static bool IsAccentSpot(int i, int j)
        {
            uint hash = unchecked((uint)(i * 73856093) ^ (uint)(j * 19349663));
            hash = unchecked((hash ^ (hash >> 13)) * 1274126177u);
            return (hash ^ (hash >> 16)) % AccentRarity == 0;
        }

        private static bool IsInner(int i, int j, int blendWith)
            => WorldGen.InWorld(i, j, 1)
            && Joins(i, j - 1) && Joins(i - 1, j) && Joins(i + 1, j) && Joins(i, j + 1)
            && (blendWith < 0 || Main.tile[i, j - 1].WallType != blendWith && Main.tile[i - 1, j].WallType != blendWith);

        // То же условие соседства, что в Framing.WallFrame
        private static bool Joins(int i, int j)
        {
            Tile tile = Main.tile[i, j];
            return tile.WallType > WallID.None || tile.HasTile && TileID.Sets.WallsMergeWith[tile.TileType];
        }

        private static void SetFrame(int i, int j, int index)
        {
            Tile tile = Main.tile[i, j];
            tile.WallFrameX = index % Columns * Cell;
            tile.WallFrameY = index / Columns * Cell;
        }
    }
}
