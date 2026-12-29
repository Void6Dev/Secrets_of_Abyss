using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems.Verses;
using SoADev.Common.Utils;
using SoADev.Content.Tiles.Nature;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Common.Systems.TideOcean
{
    // Зона II — Чёрный лес: затопленный зал под морским дном, заросший ламинарией во всю высоту.
    //
    // Вход (печать I) — под ареной Короля-краба, выход (печать II) — в дальнем конце зала. Раньше
    // печати стояли в сотне тайлов друг от друга, и две трети зала игрок не видел. Теперь лес надо
    // пройти целиком: по нему разбросаны четыре поющие раковины (VerseSystem), и одна из них —
    // в тупике со стороны моря, в другую сторону от выхода. От моря вглубь суши:
    //   Логово     низкая пещера под дном зала, там спит змей.     Раковина тишины
    //              Вырезает её TideOceanPass.Lair
    //   Опушка     место под входом: подлесок, светло и просторно
    //   Чаща       лоза от пола до свода, поваленные стволы.        Раковина в корнях; выше,
    //              на полке под сводом, —                           раковина эха
    //   Проплешина чаша, где лес не растёт: место боя.              Беглая раковина, алтарь, печать II
    //
    // Высота зала в разных мирах от сотни до трёхсот с лишним тайлов. Высокий делится на ярусы
    // каменными настилами: вход ведёт на верхний, проёмы вниз — в дальних от него концах, поэтому
    // спускаются змейкой, через весь объём. В низком ярус один, и полка эха висит гнездом под сводом.
    //
    // Между раковинами — следы ныряльщиков: лагеря и водолазные колокола (TideOceanPass.Divers).
    //
    // Каменных колонн здесь нет намеренно: вертикаль держат сами водоросли, а частокол из породы резал
    // зал на глухие нефы. Стволы лежат наклонно, полые, с дырами — их обходят, по ним забираются наверх
    public partial class TideOceanPass
    {
        private enum Grove { Hollow, Glade, Thicket, Dell, Trampled }

        // Как растёт лес в каждой части. Fill — высота рощи долей от местного просвета: зал пережимается,
        // и постоянная высота дала бы то лес, то щетину. BareOneIn — каждый такой столбец пустой
        private sealed record GroveStyle(int[] Mix, int MinWidth, int MaxWidth, int MinGap, int MaxGap,
            float MinFill, float MaxFill, int BareOneIn);

        private static readonly GroveStyle[] GroveStyles =
        [
            new([Tidekelp_tile.SpeciesBush, Tidekelp_tile.SpeciesBush, Tidekelp_tile.SpeciesFern],
                6, 15, 14, 30, 0.10f, 0.35f, 2),
            new([Tidekelp_tile.SpeciesFern, Tidekelp_tile.SpeciesFern, Tidekelp_tile.SpeciesBush, Tidekelp_tile.SpeciesSpruce],
                16, 40, 8, 24, 0.20f, 0.55f, 3),
            new([Tidekelp_tile.SpeciesSpruce, Tidekelp_tile.SpeciesSpruce, Tidekelp_tile.SpeciesSpruce,
                    Tidekelp_tile.SpeciesSpruce, Tidekelp_tile.SpeciesFern, Tidekelp_tile.SpeciesBush],
                30, 72, 5, 18, 0.62f, 0.97f, 6),
            new([Tidekelp_tile.SpeciesBush], 3, 8, 16, 34, 0.05f, 0.10f, 3),
            // У зева логова: что змей не выдрал, придавлено ко дну
            new([Tidekelp_tile.SpeciesBush], 4, 9, 3, 8, 0.02f, 0.06f, 2),
        ];

        private const int ForestMaxHeight = 110;       // стебель во всю высоту яруса
        private const int ForestFloorMargin = 6;       // пол зала не ложится на перемычку под ним

        private const float RoofRoom = 30f;            // запас над сводом, в котором он волнуется

        private const int LevelHeight = 85;            // от такой высоты на ярус зал делится надвое, натрое
        private const int MaxLevels = 3;
        private const int MinLevelHeight = 30;         // и в горле ярус не сплющивается ниже
        private const float DeckWander = 11f;          // настил волнуется на столько вверх и вниз
        private const int DeckMinThickness = 6, DeckMaxThickness = 11;
        private const int DeckGapHalf = 13;            // проём, которым спускаются
        private const int DeckWindowHalf = 5;          // и окно посреди чащи, срезать путь

        private const int MinEndRound = 38, MaxEndRound = 76;    // на столько столбцов торцы сходятся сводом
        private const float EndRoundShare = 0.3f;                // от высоты зала
        private const float LandRoofSlope = 3.4f;      // суша над залом нависает: свод отходит от неё не круче, строк на столбец
        private const float LandRoofWander = 16f;

        private const int MinDellHalf = 44, MaxDellHalf = 72;
        private const float DellShare = 0.16f;         // полуширина проплешины от зала между входом и концом
        private const int DellFloorAbove = 11;         // дно чаши над границей зон: ниже стоит печать II
        private const float ExitShare = 0.62f;         // печать II за алтарём, на столько полуширин
        private const float RunawayShare = 0.62f;      // беглая раковина на другом краю чаши

        private const int EntryClear = 20;             // под шахтой входа ничего не растёт и не лежит
        private const int GladeReach = 45;             // от входа до первых раковин по обе стороны
        private const float KnotsShare = 0.28f;        // места раковин в чаще
        private const float NestShare = 0.72f;

        private const int NestHalfWidth = 18, NestThickness = 7;
        private const int NestMinHeadroom = 16;
        private const float NestDepthShare = 0.34f;    // гнездо на трети высоты зала от свода
        private const float TrunkSlope = 0.62f;        // положе единицы: по стволу поднимаются пешком
        private const int TrunkMinHall = 56;           // ниже ствол перегородил бы ярус
        private const int TrunkStep = 105;             // один ствол на столько столбцов яруса
        private const int TrunkHoleStep = 25;

        private const int PadRamp = 7, PadDepth = 5;
        private const int BubbleStep = 38;             // без снаряжения воздуха хватает примерно на полсотни тайлов
        private const int BubbleSearch = 12;

        // Корневые узлы — по сторонам от раковины, до крайних надо добежать; кораллы — ближе, на полке гнезда
        private static readonly int[] KnotOffsets = [-24, -14, 11, 19, 27];
        private static readonly int[] ChimeOffsets = [-13, -7, 7, 13];
        private const int NestBubbleOffset = -10;      // между двумя кораллами

        // Карниз с пузырницей под самым входом: до дна высокого яруса на остатке воздуха не дотянуть
        private const int LedgeDrop = 11, LedgeFrom = -17, LedgeTo = -7, LedgeThickness = 4;
        private const int LedgeBubbleOffset = -10;
        private const int StemSearch = 26, StemRoot = 8;   // где искать низкий свод для опоры и насколько она уходит в него

        private int _forestLimit;                      // последний столбец зала со стороны суши
        private int _forestEntryGx, _forestExitGx;
        private int _dellGx, _dellHalf;
        private int _nestGy;
        private int _levels;                           // ярус 0 — верхний, последний — дно зала
        private int[] _landRoofGy;                     // выше этой строки в столбце уже суша
        private readonly List<(int Deck, int Gx, int Half)> _deckGaps = new();
        private readonly List<ForestSite> _forestSites = new();

        private sealed class ForestSite
        {
            public VerseTrial? Trial;                  // null — алтарь или постройка
            public string Structure;                   // имя .str (TideOceanPass.Divers)
            public int Level;
            public int Gx, Gy = -1;                    // Gy — первая строка грунта
            public int HalfWidth;
            public int Headroom = 9;
            public bool OnNest;
        }

        private int BottomLevel => _levels - 1;

        #region Разметка

        // Всё считается от входа и дальнего конца зала: и длина его, и высота от мира к миру разные
        private void PlanForest()
        {
            _forestEntryGx = ArenaCenterGx;
            _forestLimit = int.MaxValue;
            for (int gy = _gForestBottom - 45; gy <= _gForestBottom; gy++)
                _forestLimit = Math.Min(_forestLimit, InlandEdgeAt(gy) - ShellThickness);
            if (_hasTemple && _templeOuter.Bottom > _gPortBottom && _templeOuter.Y < _gForestBottom + 10)
                _forestLimit = Math.Min(_forestLimit, _templeOuter.X - 4);
            PlanLandRoof();

            _dellHalf = Math.Clamp((int)((_forestLimit - _forestEntryGx) * DellShare), MinDellHalf, MaxDellHalf);
            _dellGx = _forestLimit - _dellHalf - 6;
            _forestExitGx = Math.Min(_dellGx + (int)(_dellHalf * ExitShare), DescentInlandLimit() - ShaftRadius * 3);

            int thicketFrom = _forestEntryGx + GladeReach;
            int thicketTo = _dellGx - _dellHalf;
            int knotsGx = (int)TideNoise.Lerp(thicketFrom, thicketTo, KnotsShare);
            int nestGx = (int)TideNoise.Lerp(thicketFrom, thicketTo, NestShare);

            int middleGx = (thicketFrom + thicketTo) / 2;
            _levels = Math.Clamp((int)MathF.Round((RawDeepFloorGy(middleGx) - RawDeepRoofGy(middleGx)) / LevelHeight), 1, MaxLevels);
            PlanLair();

            _forestSites.Clear();
            _forestSites.Add(new ForestSite { Trial = VerseTrial.Silence, Level = BottomLevel, Gx = ShellThickness + LairEndRound + 4, HalfWidth = 10 });
            // На среднем ярусе, если он есть: там он иначе остался бы просто дорогой
            _forestSites.Add(new ForestSite { Trial = VerseTrial.Knots, Level = _levels == MaxLevels ? 1 : BottomLevel, Gx = knotsGx, HalfWidth = 7 });
            _forestSites.Add(new ForestSite { Trial = VerseTrial.Echo, Level = 0, Gx = nestGx, HalfWidth = NestHalfWidth - 1, OnNest = _levels == 1 });
            _forestSites.Add(new ForestSite { Trial = VerseTrial.Chase, Level = BottomLevel, Gx = _dellGx - (int)(_dellHalf * RunawayShare), HalfWidth = 8 });
            _forestSites.Add(new ForestSite { Level = BottomLevel, Gx = _dellGx, HalfWidth = 9, Headroom = 12 });
            PlanDeckGaps(thicketFrom, thicketTo);
            PlanDivers();
        }

        // Проёмы в настилах. Под входом его нет: с верхнего яруса спускаются в его концах, со среднего —
        // посередине, и каждый ярус приходится пройти. На дно выводят перед зевом логова: внутрь — только щель
        private void PlanDeckGaps(int thicketFrom, int thicketTo)
        {
            _deckGaps.Clear();
            if (_hasLoft || _levels > 1)
                _deckGaps.Add((LevelOverLair, _lairCrackGx, CrackHalf));
            for (int deck = 0; deck < _levels - 1; deck++)
            {
                if (deck == 0)
                {
                    if (deck != LevelOverLair)
                        _deckGaps.Add((deck, ShellThickness + 40, DeckGapHalf));
                    _deckGaps.Add((deck, thicketTo - DeckGapHalf, DeckGapHalf));
                }
                else
                    _deckGaps.Add((deck, Math.Max(_forestEntryGx + WorldGen.genRand.Next(-20, 21), _lairMouthGx + DropFromMouth), DeckGapHalf));

                for (int tries = 0; tries < 20; tries++)
                {
                    int gx = WorldGen.genRand.Next(thicketFrom, thicketTo);
                    if (NearForestSite(gx, deck, KnotOffsets[^1] + 8) || NearDeckGap(gx, deck, 40))
                        continue;
                    _deckGaps.Add((deck, gx, DeckWindowHalf));
                    break;
                }
            }
        }

        // Берег над залом уже самого зала, и свод, упёршись в него, обрывался отвесно. Отводим его заранее, с уклоном
        private void PlanLandRoof()
        {
            _landRoofGy = new int[_grid.Width + 1];
            float limit = 0f;
            int gy = _gForestBottom;
            for (int gx = _grid.Width; gx >= 0; gx--)
            {
                while (gy > _gPortBottom && gx < InlandEdgeAt(gy) - ShellThickness - 2)
                    gy--;
                limit = Math.Max(limit - LandRoofSlope * (0.5f + TideNoise.Fbm(gx * 0.11f, ChRoof + 57, 2)), gy);
                // Выше неровность не поднимает: там оболочка, и срез снова вышел бы прямым
                _landRoofGy[gx] = limit <= _gPortBottom ? 0 : (int)(limit + TideNoise.Fbm(gx * 0.045f, ChRoof + 53, 3) * LandRoofWander);
            }
        }

        // Столбцы, в которых у яруса есть дно с зарослями: в логове не растёт ничего
        private int LevelStartGx(int level) => level == BottomLevel ? _lairMouthGx : ShellThickness + 6;

        private int LevelEndGx(int level) => level == Loft ? _lairMouthGx : _forestLimit;

        private Grove GroveAt(int gx, int level)
        {
            if (level == BottomLevel && gx < _lairMouthGx + TrampledOut)
                return Grove.Trampled;
            if (gx < _forestEntryGx - GladeReach)
                return Grove.Hollow;
            // Светлая опушка — только там, куда и правда входят
            if (gx < _forestEntryGx + GladeReach + 15)
                return level == 0 ? Grove.Glade : Grove.Thicket;
            return gx < _dellGx - _dellHalf || level != BottomLevel ? Grove.Thicket : Grove.Dell;
        }

        // 1 посреди проплешины, 0 за её краем
        private float DellMask(int gx)
            => 1f - TideNoise.SmoothStep(_dellHalf * 0.7f, _dellHalf * 1.25f, Math.Abs(gx - _dellGx));

        private bool NearForestSite(int gx, int level, int margin)
        {
            foreach (ForestSite site in _forestSites)
            {
                if (site.Level == level && Math.Abs(gx - site.Gx) <= site.HalfWidth + margin)
                    return true;
            }
            return level == BottomLevel && Math.Abs(gx - _forestExitGx) <= ShaftRadius + 2 + margin;
        }

        private bool NearDeckGap(int gx, int deck, int margin)
        {
            foreach ((int Deck, int Gx, int Half) gap in _deckGaps)
            {
                if (gap.Deck == deck && Math.Abs(gx - gap.Gx) <= gap.Half + margin)
                    return true;
            }
            return false;
        }

        #endregion

        #region Форма зала

        private void CarveDeepCavern()
        {
            _cavernMinHeight = int.MaxValue;
            _cavernMaxHeight = 0;

            for (int gx = ShellThickness; gx < _forestLimit && gx < _grid.Width; gx++)
            {
                int roofGy = DeepRoofGyAt(gx);
                int floorGy = DeepFloorGyAt(gx);
                for (int gy = roofGy; gy <= floorGy; gy++)
                    CarveIfAllowed(gx, gy, TideGrid.Water);

                // Торцы сходятся в ноль, в счёт высоты не идут
                if (Math.Min(gx - ShellThickness, _forestLimit - gx) < MaxEndRound)
                    continue;
                int height = floorGy - roofGy;
                _cavernMinHeight = Math.Min(_cavernMinHeight, height);
                _cavernMaxHeight = Math.Max(_cavernMaxHeight, height);
            }

            LayDecks();
            CarveLair();
            AddCavernRelief();
            _grid.Warp(_gPortBottom, _gForestBottom, (gx, gy) => WallWarpAt(gx, gy) * HallWarpShare(gx, gy), CanCarve);
            HangEntryLedge();
            CarvePits();
            if (_levels == 1)
                BuildNest();
            LayFallenTrunks();
        }

        // Логово остаётся ровно там, где размечено: змей ползёт по его профилю
        private float HallWarpShare(int gx, int gy)
        {
            const float Fade = 14f;
            int toMouth = gx - _lairMouthGx, toRoof = LairRoofGyAt(Math.Clamp(gx, ShellThickness, _lairMouthGx)) - LairRockThickness - gy;
            return TideNoise.SmoothStep(4f, 4f + Fade, Math.Max(toMouth, toRoof));
        }

        // В торцах свод опускается к полу: в тупик заходят по дну
        private int DeepRoofGyAt(int gx)
        {
            PinchCavern(gx, out float roof, out float floor);
            roof = TideNoise.Lerp(floor, roof, HallEndOpening(gx, floor - roof));
            return (int)Math.Min(floor, Math.Max(roof, _landRoofGy[Math.Clamp(gx, 0, _landRoofGy.Length - 1)]));
        }

        private int DeepFloorGyAt(int gx)
        {
            PinchCavern(gx, out _, out float floor);
            return (int)floor;
        }

        // Свод и пол сводятся к середине зала там, где гребневой шум даёт горло.
        // Считаются вместе, потому что пережим обязан быть общим: разойдись они
        // по фазе — вместо горла получится просто наклонный пол
        private void PinchCavern(int gx, out float roof, out float floor)
        {
            roof = RawDeepRoofGy(gx);
            floor = RawDeepFloorGy(gx);

            float pinch = CavernPinchAt(gx) * (1f - DellMask(gx));
            float middle = (roof + floor) * 0.5f;
            float half = Math.Max(Math.Max(MinDeepCavernHeight, _levels * MinLevelHeight) * 0.5f,
                (floor - roof) * 0.5f * (1f - CavernPinchDepth * pinch));
            roof = middle - half;
            floor = middle + half;
        }

        // Без закругления зал обрывался у края мира отвесной стеной во всю высоту
        private float HallEndOpening(int gx, float height)
        {
            float round = Math.Clamp(height * EndRoundShare, MinEndRound, MaxEndRound);
            float wobble = TideNoise.Signed(gx * 0.07f, ChRoof + 59, 2) * 0.12f;
            float t = TideNoise.Clamp01(Math.Min(gx - ShellThickness, _forestLimit - gx) / round);
            t = TideNoise.Clamp01(t + wobble * t * (1f - t) * 4f);
            return MathF.Sqrt(t * (2f - t));
        }

        private float CavernPinchAt(int gx)
        {
            float ridge = TideNoise.Ridged(gx * CavernPinchFrequency, ChRoof + 41, 1);
            float pinch = TideNoise.SmoothStep(CavernPinchThreshold, 1f, ridge);
            // Сам гребень — ломаная из двух прямых: без волны свод и пол сходились ровным треугольником
            return TideNoise.Clamp01(pinch + TideNoise.Signed(gx * 0.06f, ChRoof + 43, 3) * pinch * (1f - pinch) * 1.2f);
        }

        private float RawDeepRoofGy(int gx)
        {
            float baseRoof = gx <= _shoreGx && gx < _seaFloorGy.Length
                ? _seaFloorGy[gx] + DeepRoofThickness
                : MonolithTopGy(gx) + 12;
            // В глубоких мирах дно моря намного выше зала, и без запаса свод ложился на предел ровной чертой
            baseRoof = Math.Max(baseRoof, _gPortBottom + Math.Min(RoofRoom, (_gForestBottom - _gPortBottom) * 0.11f));

            // Рельеф в обе стороны и мягкий предел снизу. Прежний односторонний Fbm
            // поверх Math.Max по _gPortBottom держал свод в полосе тридцати тайлов
            // на все семьсот столбцов — то есть ровным потолком
            float relief = TideNoise.Signed(gx * 0.011f, ChRoof, 4) * 34f
                         + TideNoise.Signed(gx * 0.047f, ChRoof + 3, 3) * 15f
                         + TideNoise.Signed(gx * 0.13f, ChRoof + 7, 2) * 5f;

            return TideNoise.SoftMax(baseRoof + relief, _gPortBottom + 6, 18f);
        }

        private float RawDeepFloorGy(int gx)
        {
            float p = TideNoise.Clamp01(gx / (float)Math.Max(1, _deepWidth));
            float baseFloor = TideNoise.Lerp(_gForestBottom - 8f, _gForestBottom - 30f, TideNoise.SmoothStep(0f, 0.85f, p));
            float bumps = TideNoise.Signed(gx * 0.019f, ChFloor + 21, 4) * 24f
                        + TideNoise.Signed(gx * 0.081f, ChFloor + 33, 3) * 6f;

            // Проплешина — чаша с почти ровным дном: здесь будет бой
            float dell = DellMask(gx);
            float dellFloor = _gForestBottom - DellFloorAbove + bumps * 0.12f;
            float floor = TideNoise.Lerp(baseFloor + bumps, dellFloor, dell);

            // Предел мягкий: жёсткий кламп раскатывал пол зала в прямую
            return TideNoise.SoftMin(floor, _gForestBottom - ForestFloorMargin, 14f);
        }

        // Верх настила под ярусом deck. Делит зал поровну и волнуется вместе с ним, а в торцах
        // просто уходит в стену: опускайся он за сводом, ярус под ним сплющивался бы в щель
        private int DeckTopGyAt(int gx, int deck)
        {
            PinchCavern(gx, out float roof, out float floor);
            float share = (deck + 1f) / _levels;
            float wander = TideNoise.Signed(gx * 0.017f, ChColumn + 131 + deck * 7, 3) * DeckWander;
            return (int)(TideNoise.Lerp(roof, floor, share) + wander * Math.Min(1f, (floor - roof) / (_levels * LevelHeight)));
        }

        private int DeckThicknessAt(int gx, int deck)
            => (int)TideNoise.Lerp(DeckMinThickness, DeckMaxThickness, TideNoise.Fbm(gx * 0.06f, ChColumn + 151 + deck * 7, 2));

        private int LevelRoofGyAt(int gx, int level)
            => InLairColumns(gx, level) ? LairRoofGyAt(gx)
                : level <= 0 ? DeepRoofGyAt(gx) : Math.Max(DeepRoofGyAt(gx), DeckTopGyAt(gx, level - 1) + DeckThicknessAt(gx, level - 1));

        private int LevelFloorGyAt(int gx, int level)
            => level == Loft ? LoftFloorGyAt(gx)
                : level == BottomLevel ? LairFloorGyAt(gx) : DeckTopGyAt(gx, level);

        // Настилы между ярусами. Края проёмов сходят на нет, а не обрублены
        private void LayDecks()
        {
            const int EdgeTaper = 7;
            for (int deck = 0; deck < _levels - 1; deck++)
            {
                for (int gx = ShellThickness; gx < _forestLimit; gx++)
                {
                    if (NearDeckGap(gx, deck, 0))
                        continue;
                    int thickness = DeckThicknessAt(gx, deck);
                    foreach ((int Deck, int Gx, int Half) gap in _deckGaps)
                    {
                        int toEdge = Math.Abs(gx - gap.Gx) - gap.Half;
                        if (gap.Deck == deck && toEdge < EdgeTaper)
                            thickness = Math.Min(thickness, 3 + (thickness - 3) * toEdge / EdgeTaper);
                    }

                    int topGy = DeckTopGyAt(gx, deck);
                    for (int gy = topGy; gy < topGy + thickness; gy++)
                        CarveIfAllowed(gx, gy, TideGrid.Stone);
                }
            }
        }

        // Сталактиты и наросты на полу и своде каждого яруса. Держат рельеф зала: без них
        // между рощами остаётся пустой коридор, и зал читается плоским.
        // В проплешине корни свисают со свода гуще, а дно чистое
        private void AddCavernRelief()
        {
            for (int level = FirstLevel; level < _levels; level++)
            {
                int gx = LevelStartGx(level) + (level == BottomLevel ? 8 : 0);
                while (gx < LevelEndGx(level) - 6)
                {
                    int roofGy = LevelRoofGyAt(gx, level);
                    int floorGy = LevelFloorGyAt(gx, level);
                    int height = floorGy - roofGy;
                    bool dell = GroveAt(gx, level) == Grove.Dell;
                    bool fromRoof = dell || WorldGen.genRand.NextBool();
                    // Над проёмом и под ним расти не из чего
                    bool hanging = fromRoof ? level > 0 && NearDeckGap(gx, level - 1, 2) : level < BottomLevel && NearDeckGap(gx, level, 2);

                    bool underEntry = level == 0 && Math.Abs(gx - _forestEntryGx) < EntryClear;
                    if (height >= 20 && !hanging && !underEntry && (fromRoof || !NearForestSite(gx, level, 6)))
                    {
                        int length = WorldGen.genRand.Next(4, Math.Min(dell ? 26 : 18, height / 3));   // свод с полом не смыкаются
                        float baseRadius = WorldGen.genRand.NextFloat(2.2f, 4.5f);
                        float lean = TideNoise.Signed(gx * 0.31f, ChColumn + 73, 2) * 0.45f;
                        int anchor = fromRoof ? roofGy : floorGy;
                        int tip = fromRoof ? roofGy + length : floorGy - length;

                        for (int gy = Math.Min(anchor, tip); gy <= Math.Max(anchor, tip); gy++)
                        {
                            float taper = Math.Abs(gy - tip) / (float)length;
                            _grid.Disc(gx + lean * Math.Abs(gy - anchor), gy, Math.Max(1.2f, baseRadius * taper), TideGrid.Stone,
                                ChColumn + 71, footprintOnly: true);
                        }
                    }

                    gx += WorldGen.genRand.Next(dell ? 8 : 11, dell ? 20 : 38);
                }
            }
        }

        private bool HasEntryLedge => LevelFloorGyAt(_forestEntryGx, 0) - DeepRoofGyAt(_forestEntryGx) >= TrunkMinHall;

        private void HangEntryLedge()
        {
            if (!HasEntryLedge)
                return;
            int ledgeGy = DeepRoofGyAt(_forestEntryGx) + LedgeDrop;
            // Держится там, где свод ниже всего: прямо над карнизом он бывает и на полсотни строк выше,
            // и опора выходила длинной ровной палкой
            int footGx = _forestEntryGx + LedgeFrom + 2, stemGx = footGx;
            for (int gx = footGx - StemSearch; gx <= footGx; gx++)
            {
                if (gx > ShellThickness && DeepRoofGyAt(gx) + (footGx - gx) / 2 > DeepRoofGyAt(stemGx) + (footGx - stemGx) / 2)
                    stemGx = gx;
            }
            int stemGy = Math.Min(DeepRoofGyAt(stemGx), ledgeGy) - StemRoot;
            float girth = 2.6f + (ledgeGy - stemGy) * 0.05f;
            float kneeGx = TideNoise.Lerp(stemGx, footGx, 0.35f), kneeGy = TideNoise.Lerp(stemGy, ledgeGy, 0.6f);
            _grid.Capsule(stemGx, stemGy, kneeGx, kneeGy, girth, TideGrid.Stone, ChColumn + 113, 0.35f, footprintOnly: true);
            _grid.Capsule(kneeGx, kneeGy, footGx, ledgeGy + 1, 2.6f, TideGrid.Stone, ChColumn + 113, 0.25f, footprintOnly: true);
            for (int dx = LedgeFrom; dx <= LedgeTo; dx++)
            {
                for (int dy = 0; dy < LedgeThickness; dy++)
                    CarveIfAllowed(_forestEntryGx + dx, ledgeGy + dy, TideGrid.Stone);
            }
        }

        // Ямы в полу чащи: извилистые, книзу сужаются до щели. Глубже перемычки не идут —
        // она срезала бы низ, и под ней остался бы запертый карман
        private void CarvePits()
        {
            const int MinDepth = 14, SiteMargin = 30, Tries = 40, PitFromMouth = 24;
            int deepest = _gForestBottom - ForestFloorMargin - 2;
            int wanted = WorldGen.genRand.Next(2, 5);

            for (int i = 0; i < Tries && wanted > 0; i++)
            {
                int gx = WorldGen.genRand.Next(_lairMouthGx + PitFromMouth, Math.Max(_lairMouthGx + PitFromMouth + 20, _forestLimit - 40));
                int floorGy = DeepFloorGyAt(gx);
                if (deepest - floorGy < MinDepth || NearForestSite(gx, BottomLevel, SiteMargin))
                    continue;

                float drift = TideNoise.Signed(gx * 0.09f, ChCanyon, 2) * 14f;
                CarveTunnel(gx, floorGy - 4, gx + drift, deepest - 4, 2.2f, 5.5f, TideGrid.Water, ChCanyon + i * 17, 0.5f);
                wanted--;
            }
        }

        private ForestSite SiteOf(VerseTrial trial) => _forestSites.Find(site => site.Trial == trial);

        // Гнездо: полка под сводом чащи, когда ярус один. Плоская сверху, снизу выпуклая
        private void BuildNest()
        {
            int nestGx = SiteOf(VerseTrial.Echo).Gx;
            int roofGy = DeepRoofGyAt(nestGx);
            int height = DeepFloorGyAt(nestGx) - roofGy;
            _nestGy = roofGy + Math.Max(NestMinHeadroom, (int)(height * NestDepthShare));

            for (int dx = -NestHalfWidth; dx <= NestHalfWidth; dx++)
            {
                float round = MathF.Sqrt(1f - dx * dx / (float)((NestHalfWidth + 1) * (NestHalfWidth + 1)));
                int thickness = 2 + (int)((NestThickness - 2) * round + TideNoise.Fbm(dx * 0.3f, ChColumn + 83, 2) * 2f);
                for (int dy = 0; dy < thickness; dy++)
                    CarveIfAllowed(nestGx + dx, _nestGy + dy, TideGrid.Stone);
            }
        }

        // Поваленные окаменевшие стволы: занимают толщу ярусов, а в одноярусном зале первый ведёт к гнезду
        private void LayFallenTrunks()
        {
            int nestFootGx = -1;
            if (_levels == 1)
                nestFootGx = LayTrunkToNest();

            for (int level = 0; level < _levels; level++)
            {
                int to = level == BottomLevel ? _dellGx - _dellHalf : _forestLimit - 60;
                int from = level == BottomLevel ? _lairMouthGx + 8 : ShellThickness + 20;
                int gx = Math.Max(from, ShellThickness + 70) + WorldGen.genRand.Next(0, 30);
                while (gx < to)
                {
                    int side = WorldGen.genRand.NextBool() ? 1 : -1;
                    int height = LevelFloorGyAt(gx, level) - LevelRoofGyAt(gx, level);
                    int run = Math.Min(WorldGen.genRand.Next(44, 74), (int)(height * 0.9f));
                    int endGx = gx + side * run;
                    // Комель не ложится ни на раковину, ни в проём, ствол не накрывает щель логова и не задевает тот, что к гнезду
                    bool blocked = NearForestSite(gx, level, 14) || NearForestSite(endGx, level, 4)
                        || level < BottomLevel && NearDeckGap(gx, level, 10)
                        || level == LevelOverLair && Math.Min(gx, endGx) < _lairCrackGx + CrackClear && Math.Max(gx, endGx) > _lairCrackGx - CrackClear
                        || level == 0 && Math.Min(gx, endGx) < _forestEntryGx + EntryClear && Math.Max(gx, endGx) > _forestEntryGx - EntryClear
                        || nestFootGx >= 0 && Math.Abs(gx - nestFootGx) < run + 30
                        || _levels == 1 && Math.Abs(endGx - SiteOf(VerseTrial.Echo).Gx) < NestHalfWidth + 16;
                    if (!blocked && height >= TrunkMinHall && endGx > from && endGx < to)
                    {
                        float rise = Math.Min(run * WorldGen.genRand.NextFloat(0.4f, 0.75f), height * 0.55f);
                        LayTrunk(gx, LevelFloorGyAt(gx, level) + 2, endGx, LevelFloorGyAt(gx, level) - rise, height);
                    }
                    gx += blocked ? 14 : TrunkStep + WorldGen.genRand.Next(-20, 21);
                }
            }
        }

        // К гнезду подходит с той стороны, где длиннее разбег: там подъём положе. Возвращает столбец комля
        private int LayTrunkToNest()
        {
            int nestGx = SiteOf(VerseTrial.Echo).Gx;
            int seawardRoom = nestGx - NestHalfWidth - SiteOf(VerseTrial.Knots).Gx - KnotOffsets[^1] - 6;
            int inlandRoom = _dellGx - _dellHalf + _dellHalf / 3 - nestGx - NestHalfWidth;
            int side = seawardRoom >= inlandRoom ? -1 : 1;
            int room = Math.Max(seawardRoom, inlandRoom);

            int topGx = nestGx + side * (NestHalfWidth - 2);
            int topGy = _nestGy + 4;
            int run = 24;
            while (run < room && (DeepFloorGyAt(topGx + side * run) - topGy) / (float)run > TrunkSlope)
                run++;
            int footGx = topGx + side * run;
            LayTrunk(footGx, DeepFloorGyAt(footGx) + 2, topGx, topGy, DeepFloorGyAt(footGx) - DeepRoofGyAt(footGx));
            return footGx;
        }

        // Полый ствол, прогнутый и тоньше к вершине. Внутрь заходят у комля, в дыры по бокам и с верхнего торца
        private void LayTrunk(int footGx, int footGy, float topGx, float topGy, int hallHeight)
        {
            float outer = Math.Clamp(hallHeight * 0.09f, 6f, 9.5f);
            float inner = outer * 0.44f;
            var from = new Vector2(footGx, footGy);
            var to = new Vector2(topGx, topGy);
            Vector2 middle = (from + to) * 0.5f + new Vector2(0f, Vector2.Distance(from, to) * 0.09f);   // провис
            float length = Vector2.Distance(from, to);

            Vector2 At(float t) => Vector2.Lerp(Vector2.Lerp(from, middle, t), Vector2.Lerp(middle, to, t), t);
            float Taper(float t) => 1f - 0.32f * t;

            for (float d = 0f; d <= length; d += 1.5f)
            {
                Vector2 at = At(d / length);
                _grid.Disc(at.X, at.Y, outer * Taper(d / length), TideGrid.Stone, ChColumn + 97, 0.2f, footprintOnly: true);
            }
            for (float d = 7f; d <= length + outer; d += 1.5f)
            {
                Vector2 at = At(d / length);
                _grid.Disc(at.X, at.Y, inner * Taper(Math.Min(1f, d / length)), TideGrid.Water, ChColumn + 101, 0.14f, footprintOnly: true);
            }

            // Первая дыра сквозная: у комля ствол иначе запер бы проход по дну
            int holeSide = 0;
            for (float d = 14f; d < length - 6f; d += TrunkHoleStep + WorldGen.genRand.Next(-4, 5))
            {
                Vector2 along = Vector2.Normalize(At(Math.Min(1f, d / length + 0.02f)) - At(d / length));
                var across = new Vector2(along.Y, -along.X);
                if (across.Y > 0f)
                    across = -across;   // вверх
                Vector2 center = At(d / length);
                if (holeSide == 0)
                {
                    Vector2 through = across * (outer + 2f);
                    _grid.Capsule(center.X - through.X, center.Y - through.Y, center.X + through.X, center.Y + through.Y, 3.4f,
                        TideGrid.Water, ChColumn + 109, 0.1f, footprintOnly: true);
                    holeSide = 1;
                    continue;
                }
                Vector2 hole = center + across * (outer * 0.75f * holeSide);
                _grid.Disc(hole.X, hole.Y, inner * 0.8f, TideGrid.Water, ChColumn + 103, 0.2f, footprintOnly: true);
                holeSide = -holeSide;
            }
        }

        #endregion

        #region Площадки и постройки

        // Ровное место под раковину и алтарь. После сглаживания: оно снова сделало бы его бугристым
        private void LevelForestSites()
        {
            foreach (ForestSite site in _forestSites)
            {
                site.Gy = site.OnNest ? _nestGy : GroundGyAt(site.Gx, site.Level);
                int ramp = site.OnNest ? 0 : PadRamp;
                int depth = site.OnNest ? 3 : PadDepth;

                for (int gx = site.Gx - site.HalfWidth - ramp; gx <= site.Gx + site.HalfWidth + ramp; gx++)
                {
                    int originalGy = site.OnNest ? site.Gy : GroundGyAt(gx, site.Level);
                    float flatness = 1f - TideNoise.SmoothStep(site.HalfWidth, site.HalfWidth + ramp + 0.5f, Math.Abs(gx - site.Gx));
                    int shapedGy = (int)MathF.Round(TideNoise.Lerp(originalGy, site.Gy, flatness));

                    for (int gy = shapedGy - site.Headroom; gy < shapedGy; gy++)
                        CarveIfAllowed(gx, gy, TideGrid.Water);
                    for (int gy = shapedGy; gy < Math.Max(shapedGy, originalGy) + depth; gy++)
                        CarveIfAllowed(gx, gy, TideGrid.Stone);
                }
            }
        }

        // Первая строка грунта яруса. Ищем снизу: сверху мешают стволы и гнездо
        private int GroundGyAt(int gx, int level)
        {
            const int Headroom = 5;
            int from = level == BottomLevel ? _gForestBottom - 3 : LevelFloorGyAt(gx, level) + DeckMinThickness / 2;
            int to = LevelRoofGyAt(gx, level);
            int open = 0;
            for (int gy = from; gy > to; gy--)
            {
                open = TideGrid.IsSolid(_grid.Get(gx, gy)) ? 0 : open + 1;
                if (open >= Headroom)
                    return Math.Min(from, gy + Headroom);
            }
            return LevelFloorGyAt(gx, level);
        }

        private void PlaceForestProps()
        {
            var shells = new List<VerseShell>();
            var knots = new List<Point>();
            var chimes = new List<Point>();
            Point altar = Point.Zero;

            foreach (ForestSite site in _forestSites)
            {
                if (site.Structure != null)
                    continue;
                if (site.Trial == null)
                {
                    altar = PlaceProp((ushort)ModContent.TileType<VerseAltar_tile>(), site.Gx, site.Gy,
                        VerseAltar_tile.Width, VerseAltar_tile.Height);
                    continue;
                }

                shells.Add(new VerseShell(site.Trial.Value, PlaceProp((ushort)ModContent.TileType<VerseShell_tile>(),
                    site.Gx, site.Gy, VerseShell_tile.Width, VerseShell_tile.Height)));

                if (site.Trial == VerseTrial.Knots)
                {
                    foreach (int offset in KnotOffsets)
                    {
                        int gx = site.Gx + offset * WorldGen.genRand.Next(90, 111) / 100;
                        knots.Add(PlaceProp((ushort)ModContent.TileType<RootKnot_tile>(), gx, GroundGyAt(gx, site.Level),
                            RootKnot_tile.Size, RootKnot_tile.Size));
                    }
                }
                else if (site.Trial == VerseTrial.Echo)
                {
                    for (int i = 0; i < ChimeOffsets.Length; i++)
                        chimes.Add(PlaceProp((ushort)ModContent.TileType<ChimeCoral_tile>(), site.Gx + ChimeOffsets[i], site.Gy,
                            ChimeCoral_tile.Width, ChimeCoral_tile.Height, i));
                }
            }

            // На мировой порядок (слева направо) кораллы не завязаны: ноту хранит стиль тайла
            VerseSystem.Register(shells, knots, chimes, altar);
            PlaceDivers();
            PublishLair();
            int bubbles = PlaceBubbleShells();

            Log($"чёрный лес: ярусов {_levels}, вход {_grid.ToWorldX(_forestEntryGx)}, выход {_grid.ToWorldX(_forestExitGx)}, зал до {_grid.ToWorldX(_forestLimit)}, "
                + $"проплешина {_grid.ToWorldX(_dellGx)}±{_dellHalf}, алтарь {altar}, раковин {shells.Count}: "
                + string.Join("; ", shells.ConvertAll(shell => $"{shell.Trial} {shell.Origin}"))
                + $"; пузырьковых ракушек {bubbles}");
        }

        // Многотайл на грунт floorGy, серединой на столбец. Кадры руками, как у замка печати: опоры он не требует,
        // и поздние пассы его не снесут. Возвращает левый верхний тайл
        private Point PlaceProp(ushort type, int centerGx, int floorGy, int width, int height, int style = 0)
        {
            int left = _grid.ToWorldX(centerGx) - width / 2;
            int top = _grid.ToWorldY(floorGy) - height;
            ushort stone = (ushort)ModContent.TileType<Tidestone_tile>();

            for (int x = left; x < left + width; x++)
            {
                for (int dy = 0; dy < height; dy++)
                {
                    GenTiles.Flood(x, top + dy);
                    GenTiles.SetFrame(x, top + dy, type, x - left + style * width, dy);
                }

                // Ступенька в тайл под краем — обычное дело, висеть над ней он не должен
                for (int dy = 0; dy < 2; dy++)
                {
                    if (!WorldGen.SolidTile(x, top + height + dy))
                        GenTiles.PlaceSolid(x, top + height + dy, stone);
                }
            }
            return new Point(left, top);
        }

        // Воздух по всему лесу: ровным шагом по дну и у каждой раковины. Без него зал длиной
        // в полтысячи тайлов под давлением не пройти
        private int PlaceBubbleShells()
        {
            int placed = 0;
            foreach (ForestSite site in _forestSites)
            {
                if (site.Structure != null)
                    continue;
                bool done = site.Trial == VerseTrial.Echo
                    ? TryPlaceBubble(site.Gx + NestBubbleOffset, site.Gy, 0)
                    : TryPlaceBubbleNear(site.Gx + site.HalfWidth - 1, site.Level);
                placed += done ? 1 : 0;
            }

            if (HasEntryLedge)
            {
                int ledgeGx = _forestEntryGx + LedgeBubbleOffset;
                int ledgeGy = DeepRoofGyAt(_forestEntryGx) + LedgeDrop - 3;
                while (ledgeGy < LevelFloorGyAt(ledgeGx, 0) && !TideGrid.IsSolid(_grid.Get(ledgeGx, ledgeGy)))
                    ledgeGy++;
                placed += TryPlaceBubble(ledgeGx, ledgeGy, 1) ? 1 : 0;
            }

            for (int level = FirstLevel; level < _levels; level++)
            {
                for (int gx = ShellThickness + 16; gx < LevelEndGx(level) - 12; gx += (InLairColumns(gx, level) ? LairBubbleStep : BubbleStep) + WorldGen.genRand.Next(-4, 5))
                    placed += TryPlaceBubbleNear(gx, level) ? 1 : 0;
            }
            return placed;
        }

        private bool TryPlaceBubbleNear(int gx, int level)
        {
            for (int step = 0; step <= BubbleSearch * 2; step++)
            {
                int column = gx + (step % 2 == 0 ? step / 2 : -(step + 1) / 2);
                if (level < BottomLevel && NearDeckGap(column, level, 2))
                    continue;
                if (TryPlaceBubble(column, GroundGyAt(column, level), 1))
                    return true;
            }
            return false;
        }

        private bool TryPlaceBubble(int gx, int floorGy, int stepLimit)
        {
            const int Size = BubbleShell_tile.Size;
            if (gx <= ShellThickness + 2 || gx >= _forestLimit - 2)
                return false;

            int left = _grid.ToWorldX(gx) - Size / 2;
            int top = _grid.ToWorldY(floorGy) - Size;
            for (int x = left; x < left + Size; x++)
            {
                int supported = 0;
                for (int dy = 0; dy <= stepLimit; dy++)
                    supported += WorldGen.SolidTile(x, top + Size + dy) ? 1 : 0;
                if (supported == 0)
                    return false;
                for (int y = top - 2; y < top + Size; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.HasTile || tile.LiquidAmount < 200)
                        return false;
                }
            }

            PlaceProp((ushort)ModContent.TileType<BubbleShell_tile>(), gx, floorGy, Size, Size);
            return true;
        }

        // То же растение, что в порту, но у каждой части леса своя густота. Чаща — почти без разрывов:
        // сквозь неё надо продираться, это и есть обещанный лабиринт растительности
        private void PlantBlackForest()
        {
            ushort kelpType = (ushort)ModContent.TileType<Tidekelp_tile>();
            ushort tidesandType = (ushort)ModContent.TileType<Tidesand_tile>();
            ushort tidestoneType = (ushort)ModContent.TileType<Tidestone_tile>();

            int strands = 0;
            for (int level = FirstLevel; level < _levels; level++)
            {
                int gx = LevelStartGx(level) - (level == BottomLevel ? TrampledIn : 0);
                int endGx = LevelEndGx(level);
                while (gx < endGx)
                {
                    GroveStyle style = GroveStyles[(int)GroveAt(gx, level)];
                    int width = WorldGen.genRand.Next(style.MinWidth, style.MaxWidth + 1);
                    int groveSpecies = style.Mix[WorldGen.genRand.Next(style.Mix.Length)];
                    float groveFill = WorldGen.genRand.NextFloat(style.MinFill, style.MaxFill);

                    for (int column = gx; column < Math.Min(gx + width, endGx); column++)
                    {
                        if (WorldGen.genRand.NextBool(style.BareOneIn) || NearForestSite(column, level, 1)
                            || level < BottomLevel && NearDeckGap(column, level, 1))
                            continue;

                        int roofGy = LevelRoofGyAt(column, level);
                        int floorGy = LevelFloorGyAt(column, level);
                        int species = PickSpecies(style.Mix, groveSpecies);
                        int height = Math.Max(Tidekelp_tile.MinHeightOf(species) + 2,
                            (int)((floorGy - roofGy) * groveFill) + WorldGen.genRand.Next(-6, 7));
                        if (PlantFloraStrand(column, height, species, ForestMaxHeight,
                                _topY + roofGy + 2, _topY + floorGy + ForestFloorMargin,
                                kelpType, tidesandType, tidestoneType))
                            strands++;
                    }

                    gx += width + WorldGen.genRand.Next(style.MinGap, style.MaxGap + 1);
                }
            }

            Log($"чёрный лес: {strands} стеблей");
        }

        #endregion
    }
}
