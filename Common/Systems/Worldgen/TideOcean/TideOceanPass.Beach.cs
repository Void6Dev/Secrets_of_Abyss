using Terraria;
using Terraria.ModLoader;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Systems.TideOcean
{
    // Сухой пляж: рощицы просоленных пальм и коряги между ними
    public partial class TideOceanPass
    {
        private const int BeachPlantFromWater = 8;       // у самого уреза пусто: там ходят волны
        private const int PalmGapMin = 5, PalmGapMax = 10;        // внутри рощицы
        private const int GroveGapMin = 16, GroveGapMax = 29;     // прогалина между рощицами
        private const int DriftwoodGapMin = 13, DriftwoodGapMax = 34;
        private const int DriftwoodShift = 3;            // на столько столбцов ищем место рядом, если занято

        private void PlantBeach()
        {
            int shore = _shoreGx - BeachWidth;
            int palms = 0, left = WorldGen.genRand.Next(2, 5);
            for (int gx = shore + BeachPlantFromWater + WorldGen.genRand.Next(PalmGapMax); gx < _shoreGx - 2;)
            {
                int x = _grid.ToWorldX(gx);
                int y = BeachSurfaceY(x);
                if (y > 0 && WorldGen.GrowPalmTree(x, y))
                    palms++;

                if (--left > 0)
                {
                    gx += WorldGen.genRand.Next(PalmGapMin, PalmGapMax + 1);
                    continue;
                }
                left = WorldGen.genRand.Next(2, 5);
                gx += WorldGen.genRand.Next(GroveGapMin, GroveGapMax + 1);
            }

            int driftwood = 0, type = ModContent.TileType<Driftwood_tile>(), style = WorldGen.genRand.Next(Driftwood_tile.StyleCount);
            for (int gx = shore + WorldGen.genRand.Next(3, DriftwoodGapMin); gx < _shoreGx - 4;
                 gx += WorldGen.genRand.Next(DriftwoodGapMin, DriftwoodGapMax + 1))
            {
                for (int shift = 0; shift <= DriftwoodShift; shift++)
                {
                    int x = _grid.ToWorldX(gx + shift);
                    int y = BeachSurfaceY(x);
                    if (y < 0 || !WorldGen.PlaceObject(x, y - 1, type, true, style))
                        continue;

                    driftwood++;
                    style = (style + WorldGen.genRand.Next(1, Driftwood_tile.StyleCount)) % Driftwood_tile.StyleCount;   // подряд одинаковых нет
                    break;
                }
            }

            Log($"пляж: пальм {palms}, коряг {driftwood}");
        }

        // Верх песка в столбце; -1 — сверху не наш песок или клетка над ним занята
        private int BeachSurfaceY(int x)
        {
            int y = FindSurface(x, _topY);
            return y > 0 && Main.tile[x, y].TileType == ModContent.TileType<Tidesand_tile>() && !Main.tile[x, y - 1].HasTile ? y : -1;
        }
    }
}
