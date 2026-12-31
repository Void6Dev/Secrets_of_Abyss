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
    // Форма у него одна на все миры, любого размера, и снята с рисунка: контур зала — узлы кривых ниже. От мира
    // к миру меняются только складки камня, кромки и на сколько-то тайлов — места. От моря вглубь суши:
    //
    //   верхний этаж   раковина тишины | ВХОД, под ним лаз | раковина в корнях | каменный язык ===>  | раковина эха, храм
    //                  ======= настил, в толще лаз ================= клык                  спуск    ==== балкон ====
    //   нижний этаж    логово змея (тупик) | зев, разбитые лагеря |        БОЛЬШАЯ ВОДА              | алтарь, ПЕЧАТЬ II
    //
    // Верхний настил уходит от берега языком через полморя и обрывается у дальнего балкона: вниз ныряют там.
    // Под языком — Большая вода: от каменного клыка до балкона ни настилов, ни стволов, ни построек, только лоза.
    // Дорога от печати к печати идёт от неё вглубь суши; другая сторона нижнего этажа никуда не ведёт, в конце её
    // спит змей (TideOceanPass.Lair). Туда же петлёй спускается лаз из-под самого входа, но устье его завалено.
    //
    // Между раковинами — следы ныряльщиков: лагеря и водолазные колокола (TideOceanPass.Divers).
    // В торце балкона — храм первой жемчужины (TideOceanPass.PearlTemple).
    //
    // Кое-где стоят полые деревья (TideOceanPass.HollowTrees), воздух — у считаных пузырниц (TideOceanPass.Air).
    //
    // Каменных колонн здесь нет намеренно: вертикаль держат сами водоросли, а частокол из породы резал
    // зал на глухие нефы. Стволы лежат наклонно, полые, с дырами — их обходят, по ним забираются наверх
    public partial class TideOceanPass
    {
        private enum Grove { Hollow, Glade, Thicket, Deep, Dell, Trampled }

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
            // Большая вода: рощи разной высоты с просветами, сквозь которые видно, как она велика
            new([Tidekelp_tile.SpeciesSpruce, Tidekelp_tile.SpeciesSpruce, Tidekelp_tile.SpeciesSpruce,
                    Tidekelp_tile.SpeciesSpruce, Tidekelp_tile.SpeciesFern, Tidekelp_tile.SpeciesBush],
                18, 44, 6, 18, 0.42f, 0.93f, 5),
            new([Tidekelp_tile.SpeciesBush], 3, 8, 16, 34, 0.05f, 0.10f, 3),
            // У зева логова: что змей не выдрал, придавлено ко дну
            new([Tidekelp_tile.SpeciesBush], 4, 9, 3, 8, 0.02f, 0.06f, 2),
        ];

        // --- Обмеры зала, одни на все миры. Столбцы — от края мира, строки — от границ зоны ---
        private const int ForestHeight = 200;          // от дна порта до дна леса
        private const int ForestReach = 596;           // последний столбец зала
        private const int ForestEdgeRoom = 16;         // запас под волну стенки чаши
        private const int EdgeOpenFrom = -14, EdgeOpenTo = 62;    // на этих строках от дна порта стенка отходит под сушу
        private const int WestRimAt = 285, EastRimAt = 473;       // берега Большой воды: каменный клык и балкон
        private const int EastWingWidth = 121;         // за ней до конца зала: балкон, под ним алтарь
        private const int DescentWidth = 24;           // от конца языка до балкона
        private const int MinWaterWidth = 150, MinLowerGallery = 70;    // и если Храм Джунглей отнял место
        private const int ToothReach = 30;             // клык начинается за столько столбцов до берега
        private const int PlaceJitter = 5;             // на столько места сдвигаются от мира к миру

        private const int ForestMaxHeight = 150;       // стебель во всю высоту Большой воды
        private const int ForestFloorMargin = 6;       // пол зала не ложится на перемычку под ним

        private const int Levels = 2, BottomLevel = 1; // этаж 0 — верхний
        private const float RoofWave = 2.5f, RoofRipple = 1.8f;   // складки поверх общей формы, тайлов в обе стороны
        private const float FloorWave = 2.5f, FloorRipple = 2f;
        private const float DeckWave = 1.6f, DeckRipple = 1.2f;
        private const float UnderWave = 1.8f, UnderRipple = 1.8f;
        private const float RoofFromPort = 11f;        // выше — перемычка под дном порта
        private const int DeckMinThickness = 7;
        private const int RimRound = 8;                // конец языка и нос балкона — круглый лоб, а не полка

        private const float LandRoofSlope = 3.4f;      // суша над залом нависает: свод отходит от неё не круче, строк на столбец
        private const float LandRoofWander = 16f;

        private const int DellHalf = 58;               // проплешина у алтаря
        private const int DellFromEnd = 6;
        private const float DellFloorAbove = 11f;      // дно чаши над границей зон: ниже стоит печать II
        private const float ExitShare = 0.62f;         // печать II за алтарём, на столько полуширин
        private const float RunawayShare = 0.62f;      // беглая раковина на другом краю чаши

        private const int EntryClear = 20;             // под шахтой входа ничего не растёт и не лежит
        private const int GladeReach = 45;             // от входа до первых раковин по обе стороны
        private const int SilenceFromEnd = 42;         // раковина тишины — в тупике верхнего этажа, над логовом
        private const float KnotsShare = 0.35f;        // раковина в корнях — между опушкой и клыком
        private const int EchoFromRim = 55, EchoHalfWidth = 17;   // раковина эха — посреди дальнего балкона
        private const int EchoBubbleOffset = -10;      // пузырница между двумя её кораллами

        private const float TrunkMinRise = 0.4f, TrunkMaxRise = 0.75f;    // положе единицы: по стволу поднимаются пешком
        private const int TrunkMinHall = 56;           // ниже ствол перегородил бы этаж
        private const int TrunkStep = 105;             // один ствол на столько столбцов этажа
        private const int TrunkHoleStep = 25;

        private const int PadRamp = 7, PadDepth = 5;

        // Кораллы вокруг раковины эха
        private static readonly int[] ChimeOffsets = [-13, -7, 7, 13];

        // Карниз с пузырницей под самым входом: до дна этажа на остатке воздуха не дотянуть
        private const int LedgeDrop = 11, LedgeFrom = -17, LedgeTo = -7, LedgeThickness = 4;
        private const int StemSearch = 26, StemRoot = 8;   // где искать низкий свод для опоры и насколько она уходит в него

        // Контур зала: узлы кривых. Столбец — от торца, лаза, зева логова, клыка, конца языка, балкона или конца зала
        private enum From { SeaEnd, Passage, Mouth, WestRim, Tongue, EastRim, End }

        private readonly record struct ShapeNode(From From, float At, float Rows);

        // Свод: строк под дном порта. В обоих торцах сходится с полом верхнего этажа
        private static readonly ShapeNode[] RoofShape =
        [
            new(From.SeaEnd, 0f, 97f), new(From.SeaEnd, 3f, 82f), new(From.SeaEnd, 8f, 66f), new(From.SeaEnd, 16f, 52f), new(From.SeaEnd, 27f, 40f),
            new(From.SeaEnd, 37f, 28f), new(From.SeaEnd, 45f, 21f), new(From.SeaEnd, 76f, 23f), new(From.SeaEnd, 93f, 26f), new(From.SeaEnd, 107f, 21f),
            new(From.SeaEnd, 121f, 17f), new(From.SeaEnd, 135f, 20f), new(From.WestRim, -82f, 23f), new(From.WestRim, -62f, 25f), new(From.WestRim, -35f, 28f),
            new(From.WestRim, -3f, 23f), new(From.WestRim, 26f, 18f), new(From.WestRim, 46f, 15f), new(From.WestRim, 65f, 17f), new(From.Tongue, -40f, 23f),
            new(From.Tongue, -5f, 27f), new(From.EastRim, 4f, 23f), new(From.EastRim, 24f, 21f), new(From.EastRim, 53f, 16f), new(From.EastRim, 63f, 18f),
            new(From.End, -50f, 22f), new(From.End, -40f, 28f), new(From.End, -30f, 38f), new(From.End, -21f, 58f), new(From.End, -11f, 96f), new(From.End, 0f, 100f),
        ];

        // Верх настила: строк под дном порта. За клыком он взбирается к своду и тянется языком
        private static readonly ShapeNode[] DeckShape =
        [
            new(From.SeaEnd, 0f, 96f), new(From.SeaEnd, 67f, 97f), new(From.SeaEnd, 166f, 97f), new(From.WestRim, -70f, 94f), new(From.WestRim, -42f, 88f),
            new(From.WestRim, -10f, 93f), new(From.WestRim, 0f, 92f), new(From.WestRim, 8f, 88f), new(From.WestRim, 16f, 81f), new(From.WestRim, 26f, 70f),
            new(From.WestRim, 36f, 61f), new(From.WestRim, 46f, 55f), new(From.WestRim, 56f, 50f), new(From.WestRim, 85f, 46f), new(From.Tongue, -30f, 53f), new(From.Tongue, 0f, 51f),
            new(From.EastRim, 0f, 88f), new(From.EastRim, 9f, 85f), new(From.EastRim, 24f, 88f), new(From.EastRim, 64f, 92f), new(From.End, -30f, 97f), new(From.End, 0f, 91f),
        ];

        // Низ настила: стенка над зевом логова, галерея, клык, язык; за спуском — брюхо балкона и купол над алтарём
        private static readonly ShapeNode[] UnderShape =
        [
            new(From.Mouth, 0f, 159f), new(From.Mouth, 4f, 146f), new(From.Mouth, 9f, 126f), new(From.Mouth, 14f, 112f), new(From.Mouth, 20f, 109f),
            new(From.WestRim, -80f, 107f), new(From.WestRim, -42f, 110f), new(From.WestRim, -27f, 115f), new(From.WestRim, -20f, 122f), new(From.WestRim, -16f, 136f),
            new(From.WestRim, -13f, 151f), new(From.WestRim, -6f, 153f), new(From.WestRim, -1f, 137f), new(From.WestRim, 7f, 118f), new(From.WestRim, 14f, 107f),
            new(From.WestRim, 21f, 99f), new(From.WestRim, 46f, 84f), new(From.WestRim, 75f, 72f), new(From.WestRim, 95f, 68f), new(From.Tongue, -30f, 72f), new(From.Tongue, 0f, 66f),
            new(From.EastRim, 0f, 97f), new(From.EastRim, 3f, 104f), new(From.EastRim, 14f, 125f), new(From.EastRim, 24f, 143f), new(From.EastRim, 34f, 148f),
            new(From.EastRim, 44f, 146f), new(From.EastRim, 53f, 138f), new(From.EastRim, 63f, 131f), new(From.EastRim, 74f, 127f), new(From.End, -40f, 127f),
            new(From.End, -21f, 134f), new(From.End, -11f, 143f), new(From.End, -4f, 154f), new(From.End, 0f, 170f),
        ];

        // Дно: строк над границей зон. Глубже всего посреди Большой воды
        private static readonly ShapeNode[] FloorShape =
        [
            new(From.SeaEnd, 0f, 15f), new(From.SeaEnd, 60f, 12.5f), new(From.Mouth, 0f, 13.5f), new(From.WestRim, -91f, 21f), new(From.WestRim, -72f, 18f),
            new(From.WestRim, -23f, 15f), new(From.WestRim, 20f, 14f), new(From.WestRim, 46f, 8f), new(From.WestRim, 72f, 5f), new(From.Tongue, -69f, 6f),
            new(From.Tongue, -45f, 10f), new(From.Tongue, -20f, 12.5f), new(From.EastRim, 25f, 11f), new(From.End, 0f, 9f),
        ];

        private int _forestLimit;                      // последний столбец зала со стороны суши
        private int _forestEntryGx, _forestExitGx;
        private int _rimWestGx, _rimEastGx;            // Большая вода между ними
        private int _tongueGx;                         // конец языка: от него до балкона — спуск вниз
        private float[] _roofRows, _deckRows, _underRows, _floorRows;    // контур по столбцам, строк от дна порта
        private int _dellGx;
        private float _forestScale;                    // 1, пока зоне хватило высоты
        private int[] _landRoofGy;                     // выше этой строки в столбце уже суша
        private readonly List<(int Gx, int Half)> _deckGaps = new();    // где настила нет: спуск и лаз к логову
        private readonly List<ForestSite> _forestSites = new();

        private sealed class ForestSite
        {
            public VerseTrial? Trial;                  // null — алтарь, корень, дерево или постройка
            public bool Root;                          // корень, который держит раковину чащи (TideOceanPass.Roots)
            public bool Tree;                          // место под полое дерево (TideOceanPass.HollowTrees)
            public string Structure;                   // имя .str (TideOceanPass.Divers)
            public int Level;
            public int Gx, Gy = -1;                    // Gy — первая строка грунта
            public int HalfWidth;
            public int Headroom = 9;

            public bool Altar => Trial == null && Structure == null && !Root && !Tree;
        }

        #region Разметка

        private void PlanForest()
        {
            _forestScale = (_gForestBottom - _gPortBottom) / (float)ForestHeight;
            _forestEntryGx = ArenaCenterGx;
            _forestLimit = ForestReach;
            for (int gy = _gPortBottom + EdgeOpenTo; gy <= _gForestBottom; gy++)
                _forestLimit = Math.Min(_forestLimit, InlandEdgeAt(gy) - ShellThickness);
            if (_hasTemple && _templeOuter.Bottom > _gPortBottom && _templeOuter.Y < _gForestBottom + 10)
            {
                YieldToJungleTemple();
                _forestLimit = Math.Min(_forestLimit, _templeOuter.X - 4);
            }
            PlanLandRoof();

            _lairMouthGx = ShellThickness + LairWidth;
            _passageGx = Math.Clamp(_forestEntryGx, _lairMouthGx - PassageFarthest, _lairMouthGx - PassageNearest);
            _rimEastGx = Math.Min(EastRimAt + PlaceShift(), _forestLimit - EastWingWidth);
            _rimWestGx = Math.Max(_lairMouthGx + MinLowerGallery, Math.Min(WestRimAt + PlaceShift(), _rimEastGx - MinWaterWidth));
            _tongueGx = _rimEastGx - DescentWidth + WorldGen.genRand.Next(-1, 2);
            _dellGx = _forestLimit - DellHalf - DellFromEnd;
            _deckGaps.Clear();
            _deckGaps.Add(((_tongueGx + _rimEastGx) / 2, (_rimEastGx - _tongueGx + 1) / 2));
            _deckGaps.Add((_passageGx + (PassageLeft + PassageRight) / 2, (PassageRight - PassageLeft) / 2));

            _roofRows = TraceShape(RoofShape);
            _deckRows = TraceShape(DeckShape);
            _underRows = TraceShape(UnderShape);
            _floorRows = TraceShape(FloorShape);
            PlanLair();
            PlanPearlTemple();

            _forestExitGx = Math.Min(_dellGx + (int)(DellHalf * ExitShare), DescentInlandLimit() - ShaftRadius * 3);
            int knotsGx = (int)TideNoise.Lerp(_forestEntryGx + GladeReach, _rimWestGx - ToothReach, KnotsShare);

            _forestSites.Clear();
            _forestSites.Add(new ForestSite { Trial = VerseTrial.Silence, Level = 0, Gx = ShellThickness + SilenceFromEnd, HalfWidth = ShelterHalf + 1, Headroom = ShelterHeadroom });
            _forestSites.Add(new ForestSite { Trial = VerseTrial.Knots, Level = 0, Gx = knotsGx, HalfWidth = 7 });
            _forestSites.Add(new ForestSite { Trial = VerseTrial.Echo, Level = 0, Gx = _rimEastGx + EchoFromRim, HalfWidth = EchoHalfWidth });
            _forestSites.Add(new ForestSite { Trial = VerseTrial.Chase, Level = BottomLevel, Gx = _dellGx - (int)(DellHalf * RunawayShare), HalfWidth = 8 });
            _forestSites.Add(new ForestSite { Level = BottomLevel, Gx = _dellGx, HalfWidth = 9, Headroom = 12 });
            PlanHollowTrees();
            PlanDivers();
            PlanRoots();
        }

        private static int PlaceShift() => WorldGen.genRand.Next(-PlaceJitter, PlaceJitter + 1);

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

        // Столбцы, в которых у этажа есть дно с зарослями: в логове не растёт ничего
        private int LevelStartGx(int level) => level == BottomLevel ? _lairMouthGx : ShellThickness + 6;

        private bool InGreatWater(int gx, int margin = 0) => gx > _rimWestGx - margin && gx < _rimEastGx + margin;

        // Между концом языка и балконом вода стоит от свода до дна
        private bool InDescent(int gx) => gx > _tongueGx && gx < _rimEastGx;

        private Grove GroveAt(int gx, int level)
        {
            if (level == BottomLevel)
            {
                if (gx < _lairMouthGx + TrampledOut)
                    return Grove.Trampled;
                return InGreatWater(gx) ? Grove.Deep : gx < _rimWestGx ? Grove.Thicket : Grove.Dell;
            }
            if (gx < _forestEntryGx - GladeReach)
                return Grove.Hollow;
            // Светлая опушка — там, куда входят, и на языке: до свода там рукой подать
            return gx < _forestEntryGx + GladeReach + 15 || InGreatWater(gx, ToothReach / 2) ? Grove.Glade : Grove.Thicket;
        }

        // 1 посреди проплешины, 0 за её краем
        private float DellMask(int gx)
            => 1f - TideNoise.SmoothStep(DellHalf * 0.7f, DellHalf * 1.25f, Math.Abs(gx - _dellGx));

        private bool NearForestSite(int gx, int level, int margin)
        {
            if (level == 0 && NearPearlTemple(gx, margin))
                return true;
            foreach (ForestSite site in _forestSites)
            {
                if (site.Level == level && Math.Abs(gx - site.Gx) <= site.HalfWidth + margin)
                    return true;
            }
            return level == BottomLevel && Math.Abs(gx - _forestExitGx) <= ShaftRadius + 2 + margin;
        }

        // Рядом ли место, где под верхним этажом нет настила
        private bool NearDeckGap(int gx, int margin)
        {
            foreach ((int Gx, int Half) gap in _deckGaps)
            {
                if (Math.Abs(gx - gap.Gx) <= gap.Half + margin)
                    return true;
            }
            return false;
        }

        #endregion

        #region Форма зала

        private void CarveDeepCavern()
        {
            for (int gx = ShellThickness; gx < _forestLimit && gx < _grid.Width; gx++)
            {
                int floorGy = DeepFloorGyAt(gx), underGy = LevelRoofGyAt(gx, BottomLevel);
                (float deckGy, float deckEndGy) = InDescent(gx) ? (floorGy, floorGy) : RoundedDeckAt(gx, underGy);
                for (int gy = DeepRoofGyAt(gx); gy <= floorGy; gy++)
                    CarveIfAllowed(gx, gy, gy >= deckGy && gy < deckEndGy ? TideGrid.Stone : TideGrid.Water);
            }

            CarveLair();
            AddCavernRelief();
            _grid.Warp(_gPortBottom, _gForestBottom, (gx, gy) => WallWarpAt(gx, gy) * HallWarpShare(gx, gy), CanCarve);
            HangEntryLedge();
            LayFallenTrunks();
        }

        // Логово остаётся ровно там, где размечено: змей ползёт по его профилю
        private float HallWarpShare(int gx, int gy)
        {
            const float Fade = 14f;
            int toMouth = gx - _lairMouthGx, toRoof = LairRoofGyAt(Math.Clamp(gx, ShellThickness, _lairMouthGx)) - LairRockThickness - gy;
            return TideNoise.SmoothStep(4f, 4f + Fade, Math.Max(toMouth, toRoof));
        }

        private float NodeGx(ShapeNode node) => node.At + node.From switch
        {
            From.SeaEnd => ShellThickness,
            From.Passage => _passageGx,
            From.Mouth => _lairMouthGx,
            From.WestRim => _rimWestGx,
            From.Tongue => _tongueGx,
            From.EastRim => _rimEastGx,
            _ => _forestLimit,
        };

        // Плавная кривая через узлы, без выбросов между ними (монотонный кубический сплайн). Берега сдвигаются от мира
        // к миру: узел, который обогнал соседний, пропускается
        private float[] TraceShape(ShapeNode[] shape)
        {
            var at = new List<Vector2>();
            foreach (ShapeNode node in shape)
            {
                float gx = NodeGx(node);
                if (at.Count == 0 || gx > at[^1].X)
                    at.Add(new Vector2(gx, node.Rows * _forestScale));
            }

            var slope = new float[at.Count];
            for (int i = 1; i < at.Count - 1; i++)
            {
                float before = (at[i].Y - at[i - 1].Y) / (at[i].X - at[i - 1].X), after = (at[i + 1].Y - at[i].Y) / (at[i + 1].X - at[i].X);
                slope[i] = before * after <= 0f ? 0f : 2f * before * after / (before + after);
            }

            var rows = new float[_grid.Width + 1];
            for (int gx = 0, i = 0; gx < rows.Length; gx++)
            {
                while (i < at.Count - 2 && gx > at[i + 1].X)
                    i++;
                float width = at[i + 1].X - at[i].X, t = TideNoise.Clamp01((gx - at[i].X) / width);
                rows[gx] = MathHelper.Hermite(at[i].Y, slope[i] * width, at[i + 1].Y, slope[i + 1] * width, t);
            }
            return rows;
        }

        private static float RowsAt(float[] shape, int gx) => shape[Math.Clamp(gx, 0, shape.Length - 1)];

        private int LandRoofGyAt(int gx) => _landRoofGy[Math.Clamp(gx, 0, _landRoofGy.Length - 1)];

        // Свод верхнего этажа. В торцах ложится на его пол
        private int DeepRoofGyAt(int gx)
        {
            float roof = _gPortBottom + RowsAt(_roofRows, gx)
                + TideNoise.Signed(gx * 0.021f, ChRoof, 3) * RoofWave + TideNoise.Signed(gx * 0.09f, ChRoof + 3, 2) * RoofRipple;
            roof = TideNoise.SoftMax(roof, _gPortBottom + RoofFromPort, 5f);
            return (int)Math.Min(InDescent(gx) ? DeepFloorGyAt(gx) : DeckTopGyAt(gx), Math.Max(roof, LandRoofGyAt(gx)));
        }

        private int DeepFloorGyAt(int gx)
        {
            float bumps = TideNoise.Signed(gx * 0.023f, ChFloor + 21, 3) * FloorWave + TideNoise.Signed(gx * 0.085f, ChFloor + 33, 2) * FloorRipple;
            // Проплешина — чаша с почти ровным дном: здесь будет бой
            float rows = TideNoise.Lerp(RowsAt(_floorRows, gx) + bumps, DellFloorAbove + bumps * 0.15f, DellMask(gx));
            return (int)TideNoise.SoftMin(_gForestBottom - rows, _gForestBottom - ForestFloorMargin, 5f);
        }

        // Верх настила между этажами
        private int DeckTopGyAt(int gx)
            => (int)(_gPortBottom + RowsAt(_deckRows, gx)
                + TideNoise.Signed(gx * 0.026f, ChColumn + 131, 3) * DeckWave + TideNoise.Signed(gx * 0.11f, ChColumn + 137, 2) * DeckRipple);

        private int DeckUnderGyAt(int gx)
        {
            float under = _gPortBottom + RowsAt(_underRows, gx)
                + TideNoise.Signed(gx * 0.03f, ChColumn + 151, 3) * UnderWave + TideNoise.Signed(gx * 0.13f, ChColumn + 157, 2) * UnderRipple;
            return (int)Math.Min(DeepFloorGyAt(gx), Math.Max(Math.Max(under, DeckTopGyAt(gx) + DeckMinThickness), LandRoofGyAt(gx)));
        }

        private int LevelRoofGyAt(int gx, int level)
        {
            if (InLairColumns(gx, level))
                return LairRoofGyAt(gx);
            return level == 0 || InDescent(gx) ? DeepRoofGyAt(gx) : DeckUnderGyAt(gx);
        }

        private int LevelFloorGyAt(int gx, int level) => level == BottomLevel ? LairFloorGyAt(gx) : DeckTopGyAt(gx);

        // Верх и низ камня в столбце: к спуску настил кончается круглым лбом
        private (float Top, float Bottom) RoundedDeckAt(int gx, int underGy)
        {
            float topGy = DeckTopGyAt(gx), thickness = underGy - topGy;
            int toDescent = Math.Max(0, Math.Max(_tongueGx - gx, gx - _rimEastGx));
            if (toDescent >= RimRound)
                return (topGy, underGy);
            float t = (toDescent + 0.5f) / RimRound, round = MathF.Sqrt(t * (2f - t));
            float middleGy = topGy + thickness * 0.5f;
            return (middleGy - thickness * 0.5f * round, middleGy + thickness * 0.5f * round);
        }

        // Сталактиты и наросты на полу и своде каждого этажа. Держат рельеф зала: без них
        // между рощами остаётся пустой коридор, и зал читается плоским.
        // В проплешине корни свисают со свода гуще, а дно чистое
        private void AddCavernRelief()
        {
            for (int level = 0; level < Levels; level++)
            {
                int gx = LevelStartGx(level) + (level == BottomLevel ? 8 : 0);
                while (gx < _forestLimit - 6)
                {
                    int roofGy = LevelRoofGyAt(gx, level);
                    int height = LevelFloorGyAt(gx, level) - roofGy;
                    bool open = GroveAt(gx, level) is Grove.Dell or Grove.Deep;
                    bool fromRoof = open || WorldGen.genRand.NextBool();
                    // Спуск держим чистым, у его кромок и над лазом расти не из чего
                    bool hanging = NearDeckGap(gx, 2);

                    bool underEntry = level == 0 && Math.Abs(gx - _forestEntryGx) < EntryClear;
                    if (height >= 20 && !hanging && !underEntry && (fromRoof || !NearForestSite(gx, level, 6)))
                    {
                        int length = WorldGen.genRand.Next(4, Math.Min(open ? 26 : 18, height / 3));   // свод с полом не смыкаются
                        float baseRadius = WorldGen.genRand.NextFloat(2.2f, 4.5f);
                        float lean = TideNoise.Signed(gx * 0.31f, ChColumn + 73, 2) * 0.45f;
                        int anchor = fromRoof ? roofGy : roofGy + height;
                        int tip = fromRoof ? anchor + length : anchor - length;

                        for (int gy = Math.Min(anchor, tip); gy <= Math.Max(anchor, tip); gy++)
                        {
                            float taper = Math.Abs(gy - tip) / (float)length;
                            _grid.Disc(gx + lean * Math.Abs(gy - anchor), gy, Math.Max(1.2f, baseRadius * taper), TideGrid.Stone,
                                ChColumn + 71, footprintOnly: true);
                        }
                    }

                    gx += WorldGen.genRand.Next(open ? 8 : 11, open ? 30 : 38);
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

        private ForestSite SiteOf(VerseTrial trial) => _forestSites.Find(site => site.Trial == trial);

        // Поваленные окаменевшие стволы занимают толщу этажей. В Большой воде их нет
        private void LayFallenTrunks()
        {
            for (int level = 0; level < Levels; level++)
            {
                int from = level == BottomLevel ? _lairMouthGx + 8 : ShellThickness + 20;
                int to = level == BottomLevel ? _rimWestGx - ToothReach : _forestLimit - 60;
                int gx = from + 30 + WorldGen.genRand.Next(0, 30);
                while (gx < to)
                {
                    int side = WorldGen.genRand.NextBool() ? 1 : -1;
                    int height = LevelFloorGyAt(gx, level) - LevelRoofGyAt(gx, level);
                    int run = Math.Min(WorldGen.genRand.Next(44, 74), (int)(height * 0.9f));
                    int endGx = gx + side * run, left = Math.Min(gx, endGx), right = Math.Max(gx, endGx);
                    // Комель не ложится на раковину, ствол не накрывает лаз к логову и не лежит на языке
                    bool blocked = NearForestSite(gx, level, 14) || NearForestSite(endGx, level, 4)
                        || level == 0 && left < ShellThickness + SilenceFromEnd + ShelterHalf && right > ShellThickness + SilenceFromEnd - ShelterHalf
                        || left < _rimEastGx + RimRound && right > _rimWestGx - RimRound
                        || level == 0 && left < _passageGx + PassageRight + PassageClear && right > _passageGx + PassageLeft - PassageClear
                        || level == 0 && left < _forestEntryGx + EntryClear && right > _forestEntryGx - EntryClear;
                    if (!blocked && height >= TrunkMinHall && endGx > from && endGx < to)
                    {
                        float rise = Math.Min(run * WorldGen.genRand.NextFloat(TrunkMinRise, TrunkMaxRise), height * 0.55f);
                        LayTrunk(gx, LevelFloorGyAt(gx, level) + 2, endGx, LevelFloorGyAt(gx, level) - rise, height);
                    }
                    gx += blocked ? 14 : TrunkStep + WorldGen.genRand.Next(-20, 21);
                }
            }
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
                site.Gy = GroundGyAt(site.Gx, site.Level);

                for (int gx = site.Gx - site.HalfWidth - PadRamp; gx <= site.Gx + site.HalfWidth + PadRamp; gx++)
                {
                    int originalGy = GroundGyAt(gx, site.Level);
                    float flatness = 1f - TideNoise.SmoothStep(site.HalfWidth, site.HalfWidth + PadRamp + 0.5f, Math.Abs(gx - site.Gx));
                    int shapedGy = (int)MathF.Round(TideNoise.Lerp(originalGy, site.Gy, flatness));

                    for (int gy = shapedGy - site.Headroom; gy < shapedGy; gy++)
                        CarveIfAllowed(gx, gy, TideGrid.Water);
                    for (int gy = shapedGy; gy < Math.Max(shapedGy, originalGy) + PadDepth; gy++)
                        CarveIfAllowed(gx, gy, TideGrid.Stone);
                }
            }
        }

        // Первая строка грунта этажа. Ищем снизу: сверху мешают стволы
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
                if (site.Structure != null || site.Tree)
                    continue;
                if (site.Root)
                {
                    knots.Add(PlaceRoot(site));
                    continue;
                }
                if (site.Altar)
                {
                    altar = PlaceProp((ushort)ModContent.TileType<VerseAltar_tile>(), site.Gx, site.Gy,
                        VerseAltar_tile.Width, VerseAltar_tile.Height);
                    continue;
                }

                shells.Add(new VerseShell(site.Trial.Value, PlaceProp((ushort)ModContent.TileType<VerseShell_tile>(),
                    site.Gx, site.Gy, VerseShell_tile.Width, VerseShell_tile.Height)));

                if (site.Trial == VerseTrial.Echo)
                {
                    for (int i = 0; i < ChimeOffsets.Length; i++)
                        chimes.Add(PlaceProp((ushort)ModContent.TileType<ChimeCoral_tile>(), site.Gx + ChimeOffsets[i], site.Gy,
                            ChimeCoral_tile.Width, ChimeCoral_tile.Height, i));
                }
            }

            // На мировой порядок (слева направо) кораллы не завязаны: ноту хранит стиль тайла
            VerseSystem.Register(shells, knots, chimes, altar);
            PlacePearlTemple();
            PlantHollowTrees();
            BlockPassage();
            PlaceDivers();
            PublishLair();
            PublishShelter();
            PublishGreatWater();
            int bubbles = PlaceBubbleShells();

            Log($"чёрный лес: вход {_grid.ToWorldX(_forestEntryGx)}, выход {_grid.ToWorldX(_forestExitGx)}, зал до {_grid.ToWorldX(_forestLimit)}, "
                + $"Большая вода {_grid.ToWorldX(_rimWestGx)}..{_grid.ToWorldX(_rimEastGx)}, конец языка {_grid.ToWorldX(_tongueGx)}, проплешина {_grid.ToWorldX(_dellGx)}±{DellHalf}, алтарь {altar}, раковин {shells.Count}: "
                + string.Join("; ", shells.ConvertAll(shell => $"{shell.Trial} {shell.Origin}"))
                + $"; корней {knots.Count}: {string.Join("; ", knots)}; пузырниц {bubbles}");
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

        // То же растение, что в порту, но у каждой части леса своя густота. Чаща — почти без разрывов:
        // сквозь неё надо продираться, это и есть обещанный лабиринт растительности
        private void PlantBlackForest()
        {
            ushort kelpType = (ushort)ModContent.TileType<Tidekelp_tile>();
            ushort tidesandType = (ushort)ModContent.TileType<Tidesand_tile>();
            ushort tidestoneType = (ushort)ModContent.TileType<Tidestone_tile>();

            int strands = 0;
            for (int level = 0; level < Levels; level++)
            {
                int gx = LevelStartGx(level) - (level == BottomLevel ? TrampledIn : 0);
                int endGx = _forestLimit;
                while (gx < endGx)
                {
                    GroveStyle style = GroveStyles[(int)GroveAt(gx, level)];
                    int width = WorldGen.genRand.Next(style.MinWidth, style.MaxWidth + 1);
                    int groveSpecies = style.Mix[WorldGen.genRand.Next(style.Mix.Length)];
                    float groveFill = WorldGen.genRand.NextFloat(style.MinFill, style.MaxFill);

                    for (int column = gx; column < Math.Min(gx + width, endGx); column++)
                    {
                        if (WorldGen.genRand.NextBool(style.BareOneIn) || NearForestSite(column, level, 1) || NearTree(column, level)
                            || level == 0 && NearDeckGap(column, 1))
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
