using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using SoADev.Common.Systems.BlackForest;
using SoADev.Common.Systems.Verses;
using SoADev.Common.Utils;

namespace SoADev.Common.Systems.TideOcean
{
    // Логово змея (DeepBeast): низкая длинная пещера под дном зала, со стороны моря. Тупик: от печати I до
    // печати II мимо неё идти не надо, но раковина тишины лежит в дальнем её конце, за спящим змеем.
    //
    //   торец  раковина тишины | остов добычи | обломки | зев, лоза у него придавлена  → чаща
    //
    // Поперёк дна стоят каменные рёбра и свисают со свода: за ними не видит его глаз, от одного до другого —
    // бросок в пару секунд. В своде узкая щель: через неё змея видно сверху, и ею же можно уйти.
    // Над логовом порода, на ней верхний ярус; где ярус один, остаток зала над породой — балкон (Loft)
    public partial class TideOceanPass
    {
        private const int LairWidth = 142;
        private const int LairMouthFromEntry = EntryClear + 8;   // ярус один: зев не подходит под шахту входа ближе
        private const int LairEndRound = 26;                     // на столько столбцов торец сходится сводом
        private const float LairLow = 30f, LairHigh = 39f, LairMouthHeight = 27f;
        private const int LairFloorBlend = 90;                   // столбцов до зева, на которых дно выходит на уровень чащи
        private const int LairRockThickness = 9;
        private const int LairSandDepth = 3;
        private const float FurrowDepth = 1.5f, FurrowLength = 19f;    // борозды от тела

        private const int Loft = -1;                             // номер балкона среди ярусов
        private const int MinLoftHeight = 16, MinLoftWidth = 50;

        private const int LairRibStep = 13;
        private const int LairBubbleStep = 16;                   // мимо спящего плывут медленно: воздух нужен чаще
        private const float LairRibHeight = 9f, LairRibLean = 7f;
        private const int CrackHalf = 4, CrackClear = 14;        // полуширина; столько от неё до поваленного ствола
        private const float CrackWallShare = 0.6f;               // где над логовом глухо: доля высоты стены от зева до свода зала
        private const int CrackMinRise = 28;                     // ниже ход слился бы с зевом и оставил в воде обломки свода
        private const float CrackShare = 0.56f;                  // от торца до зева
        private const int DropFromMouth = 32;                    // проём с яруса выше выводит перед зевом, а не в логово

        private const int TrampledIn = 10, TrampledOut = 24;     // лоза по обе стороны зева

        private int _lairMouthGx, _lairCrackGx;
        private float _lairDepthGy;                              // дно в глубине логова
        private bool _hasLoft, _hasCrack;

        private int FirstLevel => _hasLoft ? Loft : 0;

        private bool InLairColumns(int gx, int level) => level == BottomLevel && gx < _lairMouthGx;

        // Ярус над логовом
        private int LevelOverLair => _levels > 1 ? BottomLevel - 1 : Loft;

        #region Разметка

        private void PlanLair()
        {
            _lairMouthGx = ShellThickness + LairWidth;
            if (_levels == 1)
                _lairMouthGx = Math.Min(_lairMouthGx, _forestEntryGx - LairMouthFromEntry);

            float sum = 0f;
            int count = 0;
            for (int gx = ShellThickness + LairEndRound; gx < _lairMouthGx; gx++, count++)
                sum += DeepFloorGyAt(gx);
            _lairDepthGy = Math.Min(sum / Math.Max(1, count), _gForestBottom - ForestFloorMargin - 2);

            _lairCrackGx = (int)TideNoise.Lerp(ShellThickness, _lairMouthGx, CrackShare);
            _hasLoft = false;
            if (_levels > 1)
                return;
            int open = 0;
            for (int gx = ShellThickness; gx < _lairMouthGx; gx++)
                open += LoftOpenAt(gx) ? 1 : 0;
            _hasLoft = open >= MinLoftWidth && LoftOpenAt(_lairCrackGx - CrackHalf);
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
            int roofGy = LairFloorGyAt(gx) - (int)height;
            return _levels > 1 ? Math.Max(roofGy, DeckTopGyAt(gx, BottomLevel - 1) + DeckMinThickness + 2) : roofGy;
        }

        private int LoftFloorGyAt(int gx)
            => LairRoofGyAt(gx) - LairRockThickness - (int)(TideNoise.Fbm(gx * 0.07f, ChRoof + 67, 3) * 6f);

        private bool LoftOpenAt(int gx) => LoftFloorGyAt(gx) - DeepRoofGyAt(gx) >= MinLoftHeight;

        #endregion

        #region Форма

        private void CarveLair()
        {
            const int MouthWobble = 5;
            for (int gx = ShellThickness; gx < _lairMouthGx + MouthWobble; gx++)
            {
                int roofGy = LairRoofGyAt(gx), floorGy = LairFloorGyAt(gx);
                int rockFromGy = _levels > 1 ? DeckTopGyAt(gx, BottomLevel - 1)
                    : _hasLoft && LoftOpenAt(gx) ? LoftFloorGyAt(gx) : DeepRoofGyAt(gx);
                for (int gy = rockFromGy; gy < roofGy; gy++)
                {
                    if (gx <= _lairMouthGx + TideNoise.Signed(gy * 0.14f, ChRoof + 71, 2) * MouthWobble)
                        CarveIfAllowed(gx, gy, TideGrid.Stone);
                }
                if (gx >= _lairMouthGx)
                    continue;

                for (int gy = roofGy; gy < floorGy; gy++)
                    CarveIfAllowed(gx, gy, TideGrid.Water);
                for (int gy = floorGy; gy <= Math.Max(floorGy + LairSandDepth, DeepFloorGyAt(gx)); gy++)
                    CarveIfAllowed(gx, gy, gy < floorGy + LairSandDepth ? TideGrid.Sand : TideGrid.Stone);
            }

            RaiseLairRibs();
            CarveLairCrack();
        }

        // Второй выход: на ярус или балкон над логовом, а где над ним сплошной камень — наискось, в стену зала над зевом
        private void CarveLairCrack()
        {
            int topGx = _lairCrackGx, topGy;
            float narrow = 1.9f, wide = 2.7f;
            _hasCrack = false;
            if (_hasLoft || _levels > 1)
                topGy = LevelFloorGyAt(_lairCrackGx, LevelOverLair) - 3;
            else
            {
                topGx = _lairMouthGx + CrackHalf;
                topGy = (int)TideNoise.Lerp(LairRoofGyAt(_lairMouthGx), DeepRoofGyAt(topGx), CrackWallShare);
                (narrow, wide) = (2.8f, 3.5f);      // ход пологий: в узком пловец застрянет
                if (LairRoofGyAt(_lairMouthGx) - topGy < CrackMinRise)
                {
                    Log("логово: зал над зевом низкий, щели нет");
                    return;
                }
            }
            CarveTunnel(topGx, topGy, _lairCrackGx + WorldGen.genRand.Next(-7, 8), LairRoofGyAt(_lairCrackGx) + 3,
                narrow, wide, TideGrid.Water, ChCanyon + 211, 0.5f);
            _hasCrack = true;
        }

        // Ребро встаёт со дна и клонится: под ним прячутся и от света сбоку, и от света сверху.
        // Клонятся через одно в разные стороны, а со свода между ними свисают такие же
        // Обломки и остов — сами укрытия: ребро встаёт там, где до ближайшего уже далеко
        private void RaiseLairRibs()
        {
            int lean = 1, cover = SiteOf(VerseTrial.Silence).Gx + LairRibStep / 2, gap = LairRibStep;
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
            for (int gx = SiteOf(VerseTrial.Silence).Gx + LairRibStep; gx < _lairMouthGx - 4; gx += LairRibStep + WorldGen.genRand.Next(-1, 4))
            {
                if (Math.Abs(gx - _lairCrackGx) > CrackHalf + 4)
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
            Log($"логово: столбцы {_grid.ToWorldX(ShellThickness)}..{_grid.ToWorldX(_lairMouthGx)}, щель {_grid.ToWorldX(_lairCrackGx)}, "
                + $"балкон {(_hasLoft ? "есть" : "нет")}, дно {_grid.ToWorldY(LairFloorGyAt(ShellThickness + LairEndRound))}..{_grid.ToWorldY(LairFloorGyAt(_lairMouthGx))}");
        }
    }
}
