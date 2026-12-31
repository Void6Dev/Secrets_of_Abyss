using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Чернота открытой воды Ничьего берега. Ваниль чернит воду без света в своём кэше (Main.blackTarget),
    // а обновляет его раз в несколько кадров: вспыхнул свет — и на миг на его месте висели старые чёрные
    // клетки, ступенчатым ромбом поверх толщи и порта. Поэтому клетки полной воды без стены
    // вырезаем из кэша, а чёрным закрываем их сами, каждый кадр по нынешнему свету.
    // Там, где в толще виден Затопленный порт, чернеть нечему: порт светит сам и без света мира.
    // Блоки не трогаем: их картинка лежит в том же кэше кадра, что и чернота. Стены — в другом,
    // за ними следит DarkWallBacking
    public sealed class OpenWaterBlack : ModSystem
    {
        // Ваниль чернит воду при свете, который в байте даёт ровно 0
        internal const float DarkLight = 1f / 255f;

        // Вырезан ли нынешний кэш: пока его не перерисовали, чернить клетки должны мы
        private static bool _carved;

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.DrawBlack += CarveBlack;
        }

        public override void OnWorldUnload() => _carved = false;

        private static void CarveBlack(On_Main.orig_DrawBlack orig, Main self, bool force)
        {
            orig(self, force);
            // Без кэша (drawToScreen) чернота и так рисуется каждый кадр
            if (Main.drawToScreen)
                return;
            _carved = !force && OceanBackdrop.Visible;
            if (!_carved)
                return;

            // Прозрачное поверх без смешивания стирает. Начало кэша — на offScreenRange левее и выше экрана
            SpriteBatch sb = Main.spriteBatch;
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque);
            DrawRuns(sb, Main.offScreenRange, Color.Transparent, false, Rectangle.Empty, true);
            sb.End();
            sb.Begin();
        }

        // Сразу после ванильного слоя стен и черноты, в том же батче
        // Порт гаснет (уходим вглубь, рядом чудовище) — чернота проступает поверх него, но в основном к концу:
        // раньше самого порта она обрисовала бы на светлой воде сетку тайлов
        internal static void Draw(SpriteBatch sb, float presence)
        {
            if (!Live)
                return;
            Rectangle port = SunkenPortBackdrop.DarkArea;
            DrawRuns(sb, 0, Color.Black, true, port, false);
            float black = 1f - SunkenPortBackdrop.Strength * presence;
            black *= black;
            if (!port.IsEmpty && black > 0.004f)
                DrawRuns(sb, 0, Color.Black * black, true, port, true);
        }

        // Чернотой воды в этом кадре распоряжаемся мы, а не ванильный кэш
        internal static bool Live => _carved && !Main.drawToScreen;

        internal static bool IsOpenWater(Tile tile)
            => tile.LiquidAmount == 255 && tile.LiquidType == LiquidID.Water && tile.WallType == WallID.None && !WorldGen.SolidTile(tile);

        private static bool[] _cells = System.Array.Empty<bool>();

        // Подряд идущие клетки строки — одним прямоугольником. Берём клетки внутри area (inside)
        // или вне её; пустая area с inside — все
        private static void DrawRuns(SpriteBatch sb, int range, Color color, bool darkOnly, Rectangle area, bool inside)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            var one = new Rectangle(0, 0, 1, 1);
            Vector2 corner = Main.screenPosition - new Vector2(range);
            int left = Math.Max((int)(corner.X / 16f) - 1, 0);
            int right = Math.Min((int)((Main.screenPosition.X + Main.screenWidth + range) / 16f) + 2, Main.maxTilesX);
            int top = Math.Max((int)(corner.Y / 16f) - 1, 0);
            // Ниже поверхности мира ваниль воду не чернит
            int bottom = Math.Min((int)((Main.screenPosition.Y + Main.screenHeight + range) / 16f) + 2, (int)Main.worldSurface + 1);

            if (right <= left || bottom <= top)
                return;
            // Сперва клетки колонками — так тайлы лежат в памяти, потом полосы по рядам
            int rows = bottom - top;
            if (_cells.Length < (right - left) * rows)
                _cells = new bool[(right - left) * rows];
            for (int x = left; x < right; x++)
            {
                int column = (x - left) * rows - top;
                for (int y = top; y < bottom; y++)
                    _cells[column + y] = (area.IsEmpty || area.Contains(x, y) == inside)
                        && IsOpenWater(Main.tile[x, y]) && (!darkOnly || Lighting.Brightness(x, y) < DarkLight);
            }

            for (int y = top; y < bottom; y++)
            {
                int start = -1;
                for (int x = left; x <= right; x++)
                {
                    if (x < right && _cells[(x - left) * rows + y - top])
                    {
                        if (start < 0)
                            start = x;
                    }
                    else if (start >= 0)
                    {
                        sb.Draw(pixel, new Vector2(start * 16f, y * 16f) - corner, one, color, 0f, Vector2.Zero,
                            new Vector2((x - start) * 16f, 16f), SpriteEffects.None, 0f);
                        start = -1;
                    }
                }
            }
        }
    }
}
