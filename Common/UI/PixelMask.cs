using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace SoADev.Common.UI
{
    // Маленькие значки из клеток по 2 пикселя: заливка и обводка своими цветами
    public static class PixelMask
    {
        public const int ArtPixel = 2;

        public const byte Empty = 0;
        public const byte Outline = 1;
        public const byte Fill = 2;

        // Глиф из строк: '#' — заливка; вокруг добавляется клетка под обводку
        public static byte[,] From(params string[] rows)
        {
            var mask = new byte[rows[0].Length + 2, rows.Length + 2];
            for (int j = 0; j < rows.Length; j++)
            {
                for (int i = 0; i < rows[j].Length; i++)
                    mask[i + 1, j + 1] = rows[j][i] == '#' ? Fill : Empty;
            }
            return WithOutline(mask);
        }

        public static byte[,] WithOutline(byte[,] mask)
        {
            int width = mask.GetLength(0);
            int height = mask.GetLength(1);
            var result = (byte[,])mask.Clone();
            for (int i = 0; i < width; i++)
            {
                for (int j = 0; j < height; j++)
                {
                    if (mask[i, j] == Fill)
                        continue;
                    bool touches = (i > 0 && mask[i - 1, j] == Fill) || (i < width - 1 && mask[i + 1, j] == Fill)
                        || (j > 0 && mask[i, j - 1] == Fill) || (j < height - 1 && mask[i, j + 1] == Fill);
                    if (touches)
                        result[i, j] = Outline;
                }
            }
            return result;
        }

        public static void Draw(SpriteBatch sb, byte[,] mask, int x, int y, Color fill, Color outline,
            bool flip = false, bool upsideDown = false)
        {
            int width = mask.GetLength(0);
            int height = mask.GetLength(1);
            for (int i = 0; i < width; i++)
            {
                for (int j = 0; j < height; j++)
                {
                    if (mask[i, j] == Empty)
                        continue;
                    int column = flip ? width - 1 - i : i;
                    int row = upsideDown ? height - 1 - j : j;
                    var cell = new Rectangle(x + column * ArtPixel, y + row * ArtPixel, ArtPixel, ArtPixel);
                    SoAHudDraw.Fill(sb, cell, mask[i, j] == Fill ? fill : outline);
                }
            }
        }

        public static void DrawCentered(SpriteBatch sb, byte[,] mask, Vector2 center, Color fill, Color outline,
            bool flip = false, bool upsideDown = false)
            => Draw(sb, mask, Even(center.X - mask.GetLength(0)), Even(center.Y - mask.GetLength(1)), fill, outline, flip, upsideDown);

        public static int Even(float value) => (int)MathF.Round(value / 2f) * 2;
    }
}
