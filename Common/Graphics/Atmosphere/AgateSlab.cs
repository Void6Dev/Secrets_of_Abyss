using System;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Островок посреди озера мерцания — срез агата: кольца идут от его собственного края внутрь, в середине друза.
    // Считает AgatePainter, здесь форма до точки (со скосами блоков) и кромка: сверху светлая, снизу тёмная.
    // Как и стены, считается в фоновом потоке
    public sealed class AgateSlab
    {
        // Блок или скос: какие углы клетки есть. Bed — дно озера: срез уходит в него, но самого дна не рисует
        public enum Piece : byte { None, Bed, Full, NoTopRight, NoTopLeft, NoBottomRight, NoBottomLeft }

        private const int Cell = AgatePainter.Cell;
        private const int BedShade = 3;
        private const float LipGap = 0.45f;           // местами светлая кромка стёрта

        private static readonly byte[] Lip = [240, 214, 232], LipWorn = [168, 112, 176], LipShade = [122, 74, 140], Under = [13, 9, 28];

        private readonly Piece[] _pieces;
        private readonly int _tilesX, _tilesY;

        public int Width { get; }
        public int Height { get; }
        public byte[] Colors { get; }                 // RGBA, вне среза прозрачно

        public AgateSlab(Piece[] pieces, int tilesX, int tilesY, int seed)
        {
            _pieces = pieces;
            _tilesX = tilesX;
            _tilesY = tilesY;
            var solid = new bool[pieces.Length];
            for (int i = 0; i < solid.Length; i++)
                solid[i] = pieces[i] != Piece.None;
            // Озера внутри среза нет: свет падает сверху
            var painter = new AgatePainter(solid, tilesX, tilesY, 0, seed, (_, _) => true);
            painter.PaintSlab();
            Width = painter.Width;
            Height = painter.Height;
            Colors = painter.Colors;
            Trim(painter);
        }

        private bool IsBed(int x, int y)
            => x >= 0 && y >= 0 && x < Width && y < Height && _pieces[y / Cell * _tilesX + x / Cell] == Piece.Bed;

        // Сколько точек до дна, не дальше трёх: у него срез в тени
        private int ToBed(int x, int y)
        {
            for (int away = 1; away <= BedShade; away++)
            {
                if (IsBed(x, y + away) || IsBed(x - away, y) || IsBed(x + away, y))
                    return away;
            }
            return int.MaxValue;
        }

        private bool Has(int x, int y)
        {
            if (x < 0 || y < 0 || x >= _tilesX * Cell || y >= _tilesY * Cell)
                return true;
            int u = x % Cell, v = y % Cell;
            return _pieces[y / Cell * _tilesX + x / Cell] switch
            {
                Piece.None => false,
                Piece.NoTopRight => u <= v,
                Piece.NoTopLeft => Cell - 1 - u <= v,
                Piece.NoBottomRight => u <= Cell - 1 - v,
                Piece.NoBottomLeft => u >= v,
                _ => true,
            };
        }

        private void Trim(AgatePainter painter)
        {
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int i = (y * Width + x) * 4;
                    if (!Has(x, y) || IsBed(x, y))
                    {
                        Colors[i] = Colors[i + 1] = Colors[i + 2] = Colors[i + 3] = 0;
                        continue;
                    }
                    byte[] edge = null;
                    int bed = ToBed(x, y);
                    if (bed <= BedShade)
                    {
                        for (int c = 0; c < 3; c++)
                            Colors[i + c] = (byte)(bed == 1 ? Under[c] : Colors[i + c] * (bed + 1) / (BedShade + 2));
                    }
                    else if (!Has(x, y - 1))
                        edge = painter.Roughness(x) > LipGap ? LipWorn : Lip;
                    else if (!Has(x, y + 1))
                        edge = Under;
                    else if (!Has(x - 1, y) || !Has(x + 1, y))
                        edge = LipShade;
                    else if (!Has(x, y - 2))
                        edge = LipShade;
                    if (edge == null)
                        continue;
                    Colors[i] = edge[0];
                    Colors[i + 1] = edge[1];
                    Colors[i + 2] = edge[2];
                }
            }
        }
    }
}
