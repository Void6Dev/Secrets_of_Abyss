using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Utils;

namespace SoADev.Common.Systems.TideOcean
{
    // Маяк на мысе у края мира: здесь живёт девочка (Docs/Story.md). Постройка ручная:
    // Assets/Structures/lighthouse.str (собирает Docs/tools/structures/lighthouse.py), либо папка
    // экспорта инструмента структур — оттуда её можно менять без пересборки мода. Построена для
    // океана слева: вход смотрит к краю мира, мостик с цепью — к берегу; для правого океана
    // отражается. Нет файла — остаётся голый риф.
    //
    // Постройка длинная (мост на арках с башней на дальнем конце), а риф под ней уходит вниз
    // к котловине — башня висела над водой. Поэтому под всю длину моста вырастает мыс:
    // ровный верх, на который встают ноги арок, и нижняя кромка нависом, косо уходящая
    // в стену рифа. Без мыса (постройка не влезла) фундамент ложится на гребень рифа.
    public partial class TideOceanPass
    {
        private const string LighthouseStructure = "lighthouse";
        private const int LighthouseEdgeGap = 4;        // столбцов от края сетки до постройки
        private const int LighthouseBaseWidth = 24;     // ширина фундамента от левого края постройки; справа мостик
        private const int LighthouseSurfaceScan = 60;   // выше зеркала воды поверхность рифа не ищем
        private const int LighthouseRockScan = 80;      // ниже зеркала воды породу под фундаментом не ищем

        // Мыс под маяком (RaiseLighthouseCape)
        private const int LighthouseCapeHeight = 12;        // верх мыса над зеркалом воды: на нём стоит низ постройки
        private const int LighthouseCapeFreeTail = 10;      // крайние столбцы постройки со стороны берега без камня: там висит якорь на цепи
        private const int LighthouseCapeRootInset = 14;     // от начала постройки: здесь нижняя кромка мыса уходит в риф
        private const int LighthouseCapeRootDepth = 46;     // толщина мыса у корня, от верха
        private const int LighthouseCapeTipThickness = 4;   // толщина острия
        private const int LighthouseCapeTipRounding = 3;    // столбцов у острия, где верх скругляется вниз
        private const float LighthouseCapeUndersideNoise = 3f;

        private int _lighthouseEndGx;
        private int _capeTopGy = -1;

        // Мыс ставится в сетку после сглаживания: Smooth превращает обрезанные углы в воду
        // даже над зеркалом, и острие осталось бы висящей каплей. Нижняя кромка вогнутая —
        // у острия падает круто, к стене рифа выполаживается, как в наброске
        private void RaiseLighthouseCape()
        {
            _capeTopGy = -1;
            if (!StructureIO.TryGetSize(ModContent.GetInstance<SoADev>(), LighthouseStructure, out int width, out _))
                return;

            int firstGx = LighthouseEdgeGap;
            if (firstGx + width - 1 >= _shoreGx - BeachWidth)
                return;   // PlaceLighthouse её тоже пропустит

            int tipGx = firstGx + width - 1 - LighthouseCapeFreeTail;
            int rootGx = firstGx + LighthouseCapeRootInset;
            int topGy = _gWater - LighthouseCapeHeight;
            if (topGy < 1 || tipGx <= rootGx)
                return;

            for (int gx = 0; gx <= tipGx && gx < _grid.Width; gx++)
            {
                int fromTip = tipGx - gx;
                int top = topGy + Math.Max(0, LighthouseCapeTipRounding - fromTip);

                float s = TideNoise.Clamp01((tipGx - gx) / (float)(tipGx - rootGx));
                float curve = 1f - (1f - s) * (1f - s);
                float depth = TideNoise.Lerp(LighthouseCapeTipThickness, LighthouseCapeRootDepth, curve)
                            + TideNoise.Signed(gx * 0.08f, ChCliff + 31, 3) * LighthouseCapeUndersideNoise * s;
                int bottom = Math.Max(top + 2, topGy + (int)depth);

                // Гребень рифа местами выше верха мыса — срезаем, чтобы ноги арок стояли ровно
                for (int gy = 0; gy < top; gy++)
                    _grid.Set(gx, gy, TideGrid.Air);
                for (int gy = top; gy <= bottom; gy++)
                    _grid.Set(gx, gy, TideGrid.Stone);
            }

            _capeTopGy = topGy;
            Log($"мыс под маяком: столбцы 0..{tipGx}, верх на y={_grid.ToWorldY(topGy)}, корень у {rootGx}");
        }

        private void PlaceLighthouse()
        {
            _lighthouseEndGx = 0;
            Mod mod = ModContent.GetInstance<SoADev>();
            if (!StructureIO.TryGetSize(mod, LighthouseStructure, out int width, out int height))
            {
                Log($"маяка нет ({LighthouseStructure}.str) — у края мира голый риф");
                return;
            }

            int firstGx = LighthouseEdgeGap;
            int lastGx = firstGx + width - 1;
            if (lastGx >= _shoreGx - BeachWidth)
            {
                Log($"маяк шириной {width} не влезает в море до уреза воды — пропущен");
                return;
            }

            bool mirror = _dir == -1;
            int leftX = Math.Min(_grid.ToWorldX(firstGx), _grid.ToWorldX(lastGx));
            int baseLeft = mirror ? leftX + width - LighthouseBaseWidth : leftX;
            int baseRight = baseLeft + LighthouseBaseWidth - 1;

            // Нижний ряд постройки (ноги арок, кладка фундамента) заменяет верхний ряд мыса
            int bottomY = _capeTopGy >= 0
                ? _grid.ToWorldY(_capeTopGy)
                : Math.Min(RiseUnder(baseLeft, baseRight), _waterTopY);
            int topY = bottomY - height + 1;
            if (!StructureIO.Place(mod, LighthouseStructure, leftX, topY, mirror))
                return;

            // Постройка хранит только тайлы: без записи в Main.chest бочки не открываются
            for (int x = leftX; x < leftX + width; x++)
            {
                for (int y = topY; y < topY + height; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.HasTile && TileID.Sets.BasicChest[tile.TileType] && tile.TileFrameX % 36 == 0 && tile.TileFrameY % 36 == 0)
                        Chest.CreateChest(x, y);
                }
            }

            for (int x = baseLeft; x <= baseRight; x++)
                RaiseFoundation(x, bottomY);

            _lighthouseEndGx = lastGx;
            LighthouseKeeperSystem.SetHomeFromLighthouse(new Microsoft.Xna.Framework.Rectangle(leftX, topY, width, height));
            Log($"дом смотрительницы: {LighthouseKeeperSystem.Home}");
            Log($"маяк {width}x{height} поставлен на {leftX},{topY} (фундамент на y={bottomY}, вода с y={_waterTopY})");
        }

        // Самый высокий сплошной блок рифа над отрезком [left, right]
        private int RiseUnder(int left, int right)
        {
            int best = int.MaxValue;
            for (int x = left; x <= right; x++)
            {
                for (int y = _waterTopY - LighthouseSurfaceScan; y < _waterTopY + LighthouseRockScan; y++)
                {
                    if (WorldGen.SolidTile(x, y))
                    {
                        best = Math.Min(best, y);
                        break;
                    }
                }
            }
            return best;
        }

        // Опора под сплошным низом постройки доводится до породы той же кладкой, что и низ
        private void RaiseFoundation(int x, int bottomY)
        {
            if (!WorldGen.SolidTile(x, bottomY))
                return;

            ushort pillarType = Main.tile[x, bottomY].TileType;
            for (int y = bottomY + 1; y < _waterTopY + LighthouseRockScan && !WorldGen.SolidTile(x, y); y++)
            {
                Tile tile = Main.tile[x, y];
                tile.ResetToType(pillarType);
                tile.LiquidAmount = 0;
            }
        }
    }
}
