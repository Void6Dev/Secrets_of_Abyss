using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Drawing;
using Terraria.GameContent.Liquid;
using Terraria.Graphics;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Water;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Вода у скоса и половинки блока. Своей воды в такой клетке нет (игра держит жидкость
    // только в пустых клетках), а игра всё равно рисует воду в её пустой части — по соседям.
    // Наш тёмный фон под водой (толща OceanBackdrop.DrawMurk, маска шейдера TideUnderwaterFx)
    // должен считать её так же, иначе за каждым скосом под водой светлый квадрат: сквозь
    // полупрозрачную воду виден светлый задник моря
    public class SlopeWater : ModSystem
    {
        // Сколько воды игра рисует в клетке скоса или половинки (0–255). Те же правила, что
        // у TileDrawing.DrawTile_LiquidBehindTile: соседа со стороны, закрытой скосом,
        // не берём; вода сверху заливает клетку целиком
        public static byte WaterBehind(Tile tile, int tileX, int tileY)
        {
            SlopeType slope = tile.Slope;
            byte water = WaterAmount(tile);
            if (slope != SlopeType.SlopeDownLeft && slope != SlopeType.SlopeUpLeft)
                water = Math.Max(water, WaterAmount(Framing.GetTileSafely(tileX - 1, tileY)));
            if (slope != SlopeType.SlopeDownRight && slope != SlopeType.SlopeUpRight)
                water = Math.Max(water, WaterAmount(Framing.GetTileSafely(tileX + 1, tileY)));
            if (slope != SlopeType.SlopeUpLeft && slope != SlopeType.SlopeUpRight
                && WaterAmount(Framing.GetTileSafely(tileX, tileY - 1)) > 0)
                water = byte.MaxValue;
            return water;
        }

        private static byte WaterAmount(Tile tile)
            => tile.LiquidType == LiquidID.Water ? tile.LiquidAmount : (byte)0;

        // Старый путь отрисовки (ретро-освещение, где новый LiquidEdgeRenderer tML выключен):
        // TileDrawing.DrawTile_LiquidBehindTile выше worldSurface рисует воду за скосом
        // непрозрачной, если за блоком нет стены, а остальную воду — с непрозрачностью
        // LiquidRenderer.DEFAULT_OPACITY (0.6). Для своих стилей воды выравниваем
        private static bool _inBehindTile;
        private static int _tileY;
        private static ushort _wall;

        public override void Load()
        {
            if (Main.dedServ)
                return;

            On_TileDrawing.DrawTile_LiquidBehindTile += TrackTile;
            On_TileDrawing.DrawPartialLiquid += MatchBulkOpacity;
        }

        // DrawPartialLiquid позиции тайла не получает — запоминаем её здесь.
        // Плитки рисуются в главном потоке, гонки нет
        private static void TrackTile(On_TileDrawing.orig_DrawTile_LiquidBehindTile orig, TileDrawing self,
            bool solidLayer, bool inFrontOfPlayers, int waterStyleOverride, Vector2 screenPosition, Vector2 screenOffset,
            int tileX, int tileY, Tile tileCache)
        {
            _inBehindTile = true;
            _tileY = tileY;
            _wall = tileCache.WallType;
            try
            {
                orig(self, solidLayer, inFrontOfPlayers, waterStyleOverride, screenPosition, screenOffset, tileX, tileY, tileCache);
            }
            finally
            {
                _inBehindTile = false;
            }
        }

        private static void MatchBulkOpacity(On_TileDrawing.orig_DrawPartialLiquid orig, TileDrawing self,
            bool behindBlocks, Tile tileCache, ref Vector2 position, ref Rectangle liquidSize, int liquidType, ref VertexColors colors)
        {
            if (_inBehindTile && _tileY <= Main.worldSurface && IsOwnWater(liquidType))
            {
                // Ваниль здесь берёт 1.0 без стены и 0.9 у стеклянной (21); у прочих стен уже 0.6
                float vanilla = _wall == 0 ? 1f : _wall == WallID.Glass ? 0.9f : 0f;
                if (vanilla > 0f)
                {
                    float scale = LiquidRenderer.DEFAULT_OPACITY[LiquidID.Water] / vanilla;
                    colors.TopLeftColor *= scale;
                    colors.TopRightColor *= scale;
                    colors.BottomLeftColor *= scale;
                    colors.BottomRightColor *= scale;
                }
            }

            orig(self, behindBlocks, tileCache, ref position, ref liquidSize, liquidType, ref colors);
        }

        private static bool IsOwnWater(int style)
            => style == ModContent.GetInstance<TideWaterStyle>().Slot
            || style == ModContent.GetInstance<SwampWaterStyle>().Slot;
    }
}
