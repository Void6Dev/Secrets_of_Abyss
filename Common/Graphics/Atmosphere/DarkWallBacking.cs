using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Drawing;
using Terraria.Graphics;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Чернота под стенами без света. Ваниль решает дважды: в кэше стен клетку без света пропускает,
    // а в кэше черноты её закрашивает. Кэши обновляются в разных кадрах, и если между ними мигнул
    // слабый свет (планктон, искра следа), клетки нет ни там, ни там — сквозь стену на несколько
    // кадров светит задник, окном в одну-две клетки. В пещере за ней чёрный фон и дыры не видно,
    // в море за ней порт. Поэтому пропущенные клетки чернятся прямо в кэше стен, тем же светом
    public sealed class DarkWallBacking : ModSystem
    {
        public override void Load()
        {
            if (!Main.dedServ)
                On_WallDrawing.DrawWalls += BackDarkWalls;
        }

        private static void BackDarkWalls(On_WallDrawing.orig_DrawWalls orig, WallDrawing self)
        {
            // Без кэшей (drawToScreen) стены и чернота рисуются в одном кадре и не расходятся
            if (!Main.drawToScreen && OceanBackdrop.Visible)
                DrawBacking();
            orig(self);
        }

        // До стен, в их же цель: кромка освещённого соседа ляжет поверх, как поверх ванильной черноты
        // Через tileBatch, как сами стены: spriteBatch при открытом tileBatch здесь ничего не рисует
        private static void DrawBacking()
        {
            int range = Main.offScreenRange;
            Vector2 corner = Main.screenPosition - new Vector2(range);
            int left = Math.Max((int)(corner.X / 16f) - 1, 0);
            int right = Math.Min((int)((Main.screenPosition.X + Main.screenWidth + range) / 16f) + 2, Main.maxTilesX);
            int top = Math.Max((int)(corner.Y / 16f) - 1, 0);
            // Ниже поверхности мира ваниль стены не чернит
            int bottom = Math.Min((int)((Main.screenPosition.Y + Main.screenHeight + range) / 16f) + 2, (int)Main.worldSurface + 1);
            bool showInvisible = Main.ShouldShowInvisibleWalls();
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            var one = new Rectangle(0, 0, 1, 1);
            var black = new VertexColors(Color.Black);

            // Колонками: так тайлы лежат в памяти
            for (int x = left; x < right; x++)
            {
                int start = -1;
                for (int y = top; y <= bottom; y++)
                {
                    if (y < bottom && IsSkippedWall(x, y, showInvisible))
                    {
                        if (start < 0)
                            start = y;
                    }
                    else if (start >= 0)
                    {
                        Main.tileBatch.Draw(pixel, new Vector4(x * 16 - (int)Main.screenPosition.X + range,
                            start * 16 - (int)Main.screenPosition.Y + range, 16f, (y - start) * 16f), one, black);
                        start = -1;
                    }
                }
            }
        }

        // Условие пропуска — как в WallDrawing.DrawWalls: цвет клетки ровно чёрный
        private static bool IsSkippedWall(int x, int y, bool showInvisible)
        {
            Tile tile = Main.tile[x, y];
            if (tile.WallType == WallID.None || WallID.Sets.Transparent[tile.WallType] || tile.IsWallFullbright
                || tile.IsWallInvisible && !showInvisible)
                return false;
            Color light = Lighting.GetColor(x, y);
            return light.R == 0 && light.G == 0 && light.B == 0;
        }
    }
}
