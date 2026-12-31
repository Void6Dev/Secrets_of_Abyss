using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Systems.BlackForest;
using SoADev.Common.Utils;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Systems.TideOcean
{
    // Логово змея (DeepBeast): низкая длинная пещера в тупике нижнего этажа, со стороны моря. От печати I
    // до печати II и ни к одной раковине мимо неё не плывут: сюда заходят, только если сами захотели.
    //
    //   торец | остов добычи | обломки с сундуком | зев, лоза у него придавлена  → разбитые лагеря, Большая вода
    //
    // Поперёк дна стоят каменные рёбра и свисают со свода: за ними не видит его глаз, от одного до другого —
    // бросок в пару секунд.
    //
    // Второй выход — лаз: от пола верхнего этажа, прямо под входом в лес, он петлёй уходит в толщу камня и открывается
    // сверху у самого зева. Устье завалено одеревеневшей ламинарией — её рубят, с любой стороны
    public partial class TideOceanPass
    {
        private const int LairWidth = 142;
        private const int LairEndRound = 26;                     // на столько столбцов торец сходится сводом
        private const float LairLow = 30f, LairHigh = 39f, LairMouthHeight = 27f;
        private const int LairFloorBlend = 90;                   // столбцов до зева, на которых дно выходит на уровень чащи
        private const int LairRockThickness = 9;
        private const int LairSandDepth = 3;
        private const float FurrowDepth = 1.5f, FurrowLength = 19f;    // борозды от тела

        private const int LairRibStep = 13;
        private const float LairRibHeight = 9f, LairRibLean = 7f;

        // Лаз. Проём в полу — столбцы от _passageGx, он под входом, но от зева не ближе и не дальше этого
        private const int PassageLeft = -15, PassageRight = 7, PassageClear = 8;
        private const int PassageNearest = 18, PassageFarthest = 34;
        private const float PassageEdge = 2f;                  // неровность стенок
        private const int ShelfRock = 6;                         // камня между лазом и сводом логова, не меньше
        private const float PlugRows = 155f, PlugHalfWidth = 13f, PlugHalfHeight = 6.5f;
        private const int PlugFromMouth = 14;

        // Контур лаза: левая стенка вниз и петлёй назад, потом правая обратно вверх
        private static readonly ShapeNode[] PassageShape =
        [
            new(From.Passage, -15f, 88f), new(From.Passage, -15f, 97f), new(From.Passage, -18f, 102f), new(From.Passage, -29f, 108f), new(From.SeaEnd, 62f, 113.5f),
            new(From.SeaEnd, 36f, 117f), new(From.SeaEnd, 25f, 122f), new(From.SeaEnd, 21f, 130f), new(From.SeaEnd, 25f, 138f), new(From.SeaEnd, 36f, 141.5f),
            new(From.SeaEnd, 55f, 143f), new(From.SeaEnd, 83f, 145f), new(From.Mouth, -38f, 149f), new(From.Mouth, -28f, 153f), new(From.Mouth, -21f, 156f), new(From.Mouth, -21f, 168f),
            new(From.Mouth, -7f, 168f), new(From.Mouth, -6f, 155f), new(From.Mouth, -11f, 149f), new(From.Mouth, -29f, 143f), new(From.SeaEnd, 83f, 136f),
            new(From.SeaEnd, 62f, 131.5f), new(From.SeaEnd, 48f, 129f), new(From.SeaEnd, 62f, 126f), new(From.Passage, -31f, 121f), new(From.Passage, -8f, 117f),
            new(From.Passage, 2f, 112f), new(From.Passage, 6f, 106f), new(From.Passage, 7f, 97f), new(From.Passage, 7f, 88f),
        ];

        // Низ лаза над логовом: свод логова держится под ним
        private static readonly ShapeNode[] ShelfShape =
        [
            new(From.SeaEnd, 0f, 130f), new(From.SeaEnd, 21f, 134f), new(From.SeaEnd, 36f, 141.5f), new(From.SeaEnd, 55f, 143f), new(From.SeaEnd, 83f, 145f),
            new(From.Mouth, -38f, 149f), new(From.Mouth, -28f, 152f), new(From.Mouth, 0f, 152f),
        ];

        private const float CarcassShare = 0.44f, WreckShare = 0.76f;    // остов добычи и обломки, от торца до зева

        private const int TrampledIn = 10, TrampledOut = 24;     // лоза по обе стороны зева

        private int _lairMouthGx, _passageGx;
        private float[] _shelfRows;
        private float _lairDepthGy;                              // дно в глубине логова

        private bool InLairColumns(int gx, int level) => level == BottomLevel && gx < _lairMouthGx;

        #region Разметка

        private void PlanLair()
        {
            _shelfRows = TraceShape(ShelfShape);

            float sum = 0f;
            int count = 0;
            for (int gx = ShellThickness + LairEndRound; gx < _lairMouthGx; gx++, count++)
                sum += DeepFloorGyAt(gx);
            _lairDepthGy = Math.Min(sum / Math.Max(1, count), _gForestBottom - ForestFloorMargin - 2);
        }

        private int LairFloorGyAt(int gx)
        {
            if (gx >= _lairMouthGx)
                return DeepFloorGyAt(gx);
            float toMouth = TideNoise.SmoothStep(_lairMouthGx - LairFloorBlend, _lairMouthGx, gx);
            float middle = TideNoise.SmoothStep(ShellThickness + LairEndRound, ShellThickness + LairEndRound + 12, gx) * (1f - TideNoise.SmoothStep(0.8f, 1f, toMouth));
            float furrow = MathF.Sin(gx * MathHelper.TwoPi / FurrowLength + TideNoise.Signed(gx * 0.05f, ChFloor + 61, 2) * 3f) * FurrowDepth;
            return (int)MathF.Round(TideNoise.Lerp(_lairDepthGy, DeepFloorGyAt(_lairMouthGx), toMouth) + furrow * middle);
        }

        private int LairRoofGyAt(int gx)
        {
            float t = TideNoise.Clamp01((gx - ShellThickness) / (float)LairEndRound);
            float height = TideNoise.Lerp(LairLow, LairHigh, TideNoise.Fbm(gx * 0.045f, ChRoof + 61, 3)) * MathF.Sqrt(t * (2f - t));
            height = TideNoise.Lerp(height, LairMouthHeight, TideNoise.SmoothStep(_lairMouthGx - 34, _lairMouthGx, gx));
            return Math.Min(LairFloorGyAt(gx), Math.Max(LairFloorGyAt(gx) - (int)height, (int)(_gPortBottom + RowsAt(_shelfRows, gx)) + ShelfRock));
        }

        #endregion

        #region Форма

        private void CarveLair()
        {
            for (int gx = ShellThickness; gx < _lairMouthGx; gx++)
            {
                int roofGy = LairRoofGyAt(gx), floorGy = LairFloorGyAt(gx);
                for (int gy = DeckTopGyAt(gx); gy < roofGy; gy++)
                    CarveIfAllowed(gx, gy, TideGrid.Stone);
                for (int gy = roofGy; gy < floorGy; gy++)
                    CarveIfAllowed(gx, gy, TideGrid.Water);
                for (int gy = floorGy; gy <= Math.Max(floorGy + LairSandDepth, DeepFloorGyAt(gx)); gy++)
                    CarveIfAllowed(gx, gy, gy < floorGy + LairSandDepth ? TideGrid.Sand : TideGrid.Stone);
            }

            RaiseLairRibs();
            CarvePassage();
        }

        private void CarvePassage()
        {
            var wall = new List<Vector2>();
            float left = float.MaxValue, right = 0f, top = float.MaxValue, bottom = 0f;
            foreach (ShapeNode node in PassageShape)
            {
                var at = new Vector2(NodeGx(node), _gPortBottom + node.Rows * _forestScale);
                wall.Add(at);
                (left, right) = (Math.Min(left, at.X), Math.Max(right, at.X));
                (top, bottom) = (Math.Min(top, at.Y), Math.Max(bottom, at.Y));
            }
            for (int gx = (int)left - 2; gx <= right + 2; gx++)
            {
                for (int gy = (int)top; gy <= bottom; gy++)
                {
                    float px = gx + (TideNoise.Fbm(gx * 0.13f, gy * 0.13f, ChCanyon + 211, 2) - 0.5f) * PassageEdge * 2f;
                    float py = gy + (TideNoise.Fbm(gx * 0.13f, gy * 0.13f, ChCanyon + 213, 2) - 0.5f) * PassageEdge * 2f;
                    if (Encloses(wall, px, py))
                        CarveIfAllowed(gx, gy, TideGrid.Water);
                }
            }
        }

        private static bool Encloses(List<Vector2> wall, float x, float y)
        {
            bool inside = false;
            for (int i = 0, j = wall.Count - 1; i < wall.Count; j = i++)
            {
                if (wall[i].Y > y != wall[j].Y > y && x < (wall[j].X - wall[i].X) * (y - wall[i].Y) / (wall[j].Y - wall[i].Y) + wall[i].X)
                    inside = !inside;
            }
            return inside;
        }

        // Завал в устье лаза: одеревеневшая ламинария, как у полых деревьев. Прямо в мир: сглаживание сетки его бы разжевало,
        // а поиск ходов счёл бы глухой стеной
        private void BlockPassage()
        {
            ushort wood = (ushort)ModContent.TileType<Kelpwood_tile>();
            float centerGx = _lairMouthGx - PlugFromMouth, centerGy = _gPortBottom + PlugRows * _forestScale;
            for (int gx = (int)(centerGx - PlugHalfWidth) - 1; gx <= centerGx + PlugHalfWidth + 1; gx++)
            {
                for (int gy = (int)(centerGy - PlugHalfHeight) - 2; gy <= centerGy + PlugHalfHeight + 2; gy++)
                {
                    float dx = (gx - centerGx) / PlugHalfWidth, dy = (gy - centerGy) / PlugHalfHeight;
                    if (dx * dx + dy * dy < 0.7f + TideNoise.Fbm(gx * 0.3f, gy * 0.3f, ChCanyon + 217, 2) * 0.6f)
                        GrowWood(gx, gy, wood);
                }
            }
        }

        // Ребро встаёт со дна и клонится: под ним прячутся и от света сбоку, и от света сверху.
        // Клонятся через одно в разные стороны, а со свода между ними свисают такие же
        // Обломки и остов — сами укрытия: ребро встаёт там, где до ближайшего уже далеко
        private void RaiseLairRibs()
        {
            int lean = 1, cover = ShellThickness + LairEndRound + LairRibStep / 2, gap = LairRibStep;
            for (int gx = cover; gx < _lairMouthGx - 2; gx++)
            {
                if (NearForestSite(gx, BottomLevel, 2))
                    cover = gx;
                if (gx - cover < gap)
                    continue;
                cover = gx;
                gap = LairRibStep + WorldGen.genRand.Next(-1, 3);
                LairRib(gx, LairFloorGyAt(gx) + 2, -1f, lean, WorldGen.genRand.NextFloat(0.9f, 1.2f));
                lean = -lean;
            }
            for (int gx = ShellThickness + LairEndRound + LairRibStep; gx < _lairMouthGx - 4; gx += LairRibStep + WorldGen.genRand.Next(-1, 4))
            {
                if (gx < _lairMouthGx - PlugFromMouth * 2)
                    LairRib(gx, LairRoofGyAt(gx) - 2, 1f, lean * 0.5f, WorldGen.genRand.NextFloat(0.6f, 1.1f));
                lean = -lean;
            }
        }

        private void LairRib(int footGx, int footGy, float up, float lean, float size)
        {
            float height = LairRibHeight * size, reach = LairRibLean * size * lean;
            float kneeGx = footGx + reach * 0.22f, kneeGy = footGy + up * height * 0.72f;
            _grid.Capsule(footGx, footGy, kneeGx, kneeGy, 2.4f, TideGrid.Stone, ChColumn + 173, 0.14f, footprintOnly: true);
            _grid.Capsule(kneeGx, kneeGy, footGx + reach, footGy + up * height * 1.12f, 2.1f, TideGrid.Stone, ChColumn + 179, 0.08f, footprintOnly: true);
        }

        #endregion

        // Срезы снимаются с готового мира: сглаживание и площадки двигали и свод, и дно
        private void PublishLair()
        {
            int columns = (_lairMouthGx - ShellThickness) / BlackForestSystem.ProfileStep;
            var profile = new List<Point>();
            for (int i = 0; i <= columns; i++)
            {
                // Слева направо по миру
                int gx = ShellThickness + (_dir > 0 ? i : columns - i) * BlackForestSystem.ProfileStep;
                int roofGy = LairRoofGyAt(gx), floorGy = Math.Max(GroundGyAt(gx, BottomLevel), roofGy);
                profile.Add(new Point(_grid.ToWorldY(roofGy), _grid.ToWorldY(floorGy)));
            }
            int leftGx = ShellThickness + (_dir > 0 ? 0 : columns * BlackForestSystem.ProfileStep);
            BlackForestSystem.RegisterLair(_grid.ToWorldX(leftGx), _dir, profile);
            Log($"логово: столбцы {_grid.ToWorldX(ShellThickness)}..{_grid.ToWorldX(_lairMouthGx)}, щель {_grid.ToWorldX(_passageGx)}, "
                + $"дно {_grid.ToWorldY(LairFloorGyAt(ShellThickness + LairEndRound))}..{_grid.ToWorldY(LairFloorGyAt(_lairMouthGx))}");
        }

        // Большая вода от клыка до самого низкого места под балконом: там её задник сменяется обычным лесом
        private const int GreatWestOut = 10, GreatEastOut = 34;

        private void PublishGreatWater()
        {
            int fromGx = _rimWestGx - GreatWestOut, columns = (_rimEastGx + GreatEastOut - fromGx) / BlackForestSystem.ProfileStep;
            var profile = new List<Point>();
            for (int i = 0; i <= columns; i++)
            {
                int gx = fromGx + (_dir > 0 ? i : columns - i) * BlackForestSystem.ProfileStep;
                int underGy = DeckUnderGyAt(gx);       // над спуском настила нет, но его низ продолжается и здесь
                profile.Add(new Point(_grid.ToWorldY(underGy), _grid.ToWorldY(Math.Max(GroundGyAt(gx, BottomLevel), underGy))));
            }
            int leftX = _grid.ToWorldX(fromGx + (_dir > 0 ? 0 : columns * BlackForestSystem.ProfileStep));
            int tongueX = _grid.ToWorldX(_tongueGx), rimX = _grid.ToWorldX(_rimEastGx);
            BlackForestSystem.RegisterGreatWater(leftX, new Point(Math.Min(tongueX, rimX), Math.Max(tongueX, rimX)), profile);
            Log($"большая вода: столбцы {leftX}..{leftX + columns * BlackForestSystem.ProfileStep}, спуск {tongueX}..{rimX}, дно {BlackForestSystem.GreatFloorY / 16f:F0}");
        }
    }
}
