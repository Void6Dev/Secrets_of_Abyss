using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems.BlackForest;
using SoADev.Common.Systems.Verses;
using SoADev.Common.Utils;
using SoADev.Content.Items.Consumables.Potions;
using SoADev.Content.Items.Materials.FishingDrops;

namespace SoADev.Common.Systems.TideOcean
{
    // Что осталось в Чёрном лесу от ныряльщиков: лагеря на дне ярусов и водолазные колокола на цепях.
    // Чем ближе к логову змея, тем лагеря чаще и сильнее разбиты; самое ценное — в обломках у него в логове.
    // Постройки — черновики Assets/Structures (diver_camp_*, diving_bell*, lair_*): их можно переделать жезлом,
    // код берёт из файла всё, включая размеры. Воздух остаётся там, где у колокола своя стена, остальное затоплено
    public partial class TideOceanPass
    {
        // От целого к разбитому
        private static readonly string[] CampStructures =
            ["diver_camp_1", "diver_camp_2", "diver_camp_3", "diver_camp_4", "diver_camp_5"];
        private const string WholeBell = "diving_bell", PiercedBell = "diving_bell_pierced", TornBell = "diving_bell_torn";
        private const string LairWreck = "lair_wreck", LairCarcass = "lair_carcass";

        private const int MinCamps = 5, MaxCamps = 8;
        private const int CampColumns = 190;           // столбцов всех ярусов на один лагерь
        private const float CampFade = 330f;           // на таком расстоянии от зева лагеря уже целые
        private const int CampGap = 16, TightCampGap = 7;    // между лагерем и всем остальным; второе — когда места мало
        private const int CampTries = 160;
        private const int CampMaxSlope = 7;
        private const float WreckShare = 0.76f;        // место обломков в логове, от торца до зева
        private const int LairSiteGap = 3;

        private const int MinHangingBells = 3, MaxHangingBells = 5;
        private const int BellGap = 70;
        private const int BellMinHall = 38, BellClearance = 3, BellBelow = 12;
        private const float BellHighest = 0.22f, BellLowest = 0.55f;     // верх колокола, доля просвета от свода
        private const int MinChainStub = 5, MaxChainStub = 13;

        #region Разметка

        private void PlanDivers()
        {
            AddStructureSite(LairWreck, BottomLevel, LairShareGx(WreckShare));
            // Остов ложится сразу за раковиной. В коротком логове ему места нет: там хватает обломков
            TryPlanSite(LairCarcass, BottomLevel, SiteOf(VerseTrial.Silence).Gx + LairSiteGap, LairShareGx(WreckShare), LairSiteGap);

            int columns = 0;
            for (int level = FirstLevel; level < _levels; level++)
                columns += LevelEndGx(level) - LevelStartGx(level);
            int wanted = Math.Clamp(columns / CampColumns, MinCamps, MaxCamps);

            // Первый — прямо перед зевом, самый разбитый; оборванный колокол чуть дальше
            TryPlanSite(CampStructures[^1], BottomLevel, _lairMouthGx + 14, _lairMouthGx + 80);
            TryPlanSite(TornBell, BottomLevel, _lairMouthGx + 40, _dellGx - _dellHalf);
            string previous = CampStructures[^1];
            for (int tries = 0; tries < CampTries * 2 && wanted > 1; tries++)
            {
                int level = WorldGen.genRand.NextBool() ? BottomLevel : WorldGen.genRand.Next(FirstLevel, _levels);
                int from = LevelStartGx(level) + 20, to = Math.Min(LevelEndGx(level), _dellGx - _dellHalf);
                int gx = WorldGen.genRand.Next(from, Math.Max(from + 1, to));
                string structure = CampStructures[CampWear(gx, level)];
                if (structure == previous || !TryPlanSite(structure, level, gx, gx + 30, tries < CampTries ? CampGap : TightCampGap))
                    continue;
                previous = structure;
                wanted--;
            }
        }

        private int LairShareGx(float share) => (int)TideNoise.Lerp(ShellThickness, _lairMouthGx, share);

        // Номер в CampStructures: у логова разбиты, вдали целы
        private int CampWear(int gx, int level)
        {
            float distance = level == BottomLevel ? gx - _lairMouthGx : Math.Abs(gx - _lairCrackGx) + CampFade * 0.3f;
            float wear = (1f - TideNoise.Clamp01(distance / CampFade)) * (CampStructures.Length - 1);
            return Math.Clamp((int)MathF.Round(wear + WorldGen.genRand.NextFloat(-0.9f, 0.9f)), 0, CampStructures.Length - 1);
        }

        private bool TryPlanSite(string structure, int level, int fromGx, int toGx, int gap = CampGap)
        {
            if (!StructureIO.TryGetSize(ModContent.GetInstance<SoADev>(), structure, out int width, out _))
                return false;
            int half = width / 2 + 1;
            for (int gx = fromGx + half; gx < toGx + half && gx + half < LevelEndGx(level); gx += 3)
            {
                bool taken = NearForestSite(gx, level, half + gap) || NearDeckGap(gx, level, half + 6)
                    || level == 0 && Math.Abs(gx - _forestEntryGx) < half + EntryClear;
                if (taken || FloorSwing(gx, half, level) > CampMaxSlope)
                    continue;
                AddStructureSite(structure, level, gx);
                return true;
            }
            return false;
        }

        private int FloorSwing(int centerGx, int half, int level)
        {
            int highest = int.MaxValue, lowest = 0;
            for (int gx = centerGx - half; gx <= centerGx + half; gx++)
            {
                int floorGy = LevelFloorGyAt(gx, level);
                highest = Math.Min(highest, floorGy);
                lowest = Math.Max(lowest, floorGy);
            }
            return lowest - highest;
        }

        private void AddStructureSite(string structure, int level, int gx)
        {
            if (StructureIO.TryGetSize(ModContent.GetInstance<SoADev>(), structure, out int width, out int height))
                _forestSites.Add(new ForestSite { Structure = structure, Level = level, Gx = gx, HalfWidth = width / 2 + 1, Headroom = height + 2 });
        }

        #endregion

        #region Постановка

        private void PlaceDivers()
        {
            var bells = new List<Rectangle>();
            var camps = new List<Point>();
            var placed = new List<string>();
            foreach (ForestSite site in _forestSites)
            {
                StructureData data = site.Structure == null ? null : StructureIO.Load(ModContent.GetInstance<SoADev>(), site.Structure);
                if (data == null)
                    continue;

                int left = _grid.ToWorldX(site.Gx) - data.Width / 2, top = _grid.ToWorldY(site.Gy) - data.Height;
                PlaceSunken(data, left, top, WorldGen.genRand.NextBool(), keepsAir: false);
                FillChests(left, top, data.Width, data.Height, InLairColumns(site.Gx, site.Level));
                if (site.Structure == TornBell)
                    HangChainStub(site);
                else if (!InLairColumns(site.Gx, site.Level))
                    camps.Add(new Point(_grid.ToWorldX(site.Gx), _grid.ToWorldY(site.Gy)));
                placed.Add($"{site.Structure} {_grid.ToWorldX(site.Gx)},{_grid.ToWorldY(site.Gy)}");
            }
            HangBells(bells, placed);
            BlackForestSystem.RegisterPlaces(bells, camps);
            Log($"ныряльщики: лагерей {camps.Count}, колоколов с воздухом {bells.Count}: {string.Join("; ", placed)}");
        }

        // Постройка под водой: породная стена за её клетками остаётся, пустоты залиты, кроме воздуха под колоколом.
        // Возвращает границы этого воздуха
        private static Rectangle PlaceSunken(StructureData data, int left, int top, bool mirror, bool keepsAir)
        {
            var walls = new ushort[data.CellCount];
            for (int dx = 0; dx < data.Width; dx++)
                for (int dy = 0; dy < data.Height; dy++)
                    walls[data.Index(dx, dy)] = Main.tile[left + dx, top + dy].WallType;

            StructureIO.Place(data, left, top, mirror);

            Rectangle air = Rectangle.Empty;
            for (int dx = 0; dx < data.Width; dx++)
            {
                for (int dy = 0; dy < data.Height; dy++)
                {
                    int source = data.Index(mirror ? data.Width - 1 - dx : dx, dy);
                    if (!data.InStructure(source))
                        continue;
                    int x = left + dx, y = top + dy;
                    Tile tile = Main.tile[x, y];
                    bool ownWall = data.WallTypes[source] != StructureData.NoType;
                    if (!ownWall)
                        tile.WallType = walls[data.Index(dx, dy)];

                    bool holdsWater = !tile.HasTile || !Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType];
                    bool dry = keepsAir && ownWall;
                    tile.LiquidType = LiquidID.Water;
                    tile.LiquidAmount = (byte)(holdsWater && !dry ? 255 : 0);
                    if (dry && holdsWater)
                        air = air.IsEmpty ? new Rectangle(x, y, 1, 1) : Rectangle.Union(air, new Rectangle(x, y, 1, 1));
                }
            }
            return air;
        }

        // Колокола висят в толще, где до пузырниц на дне далеко. Первый — у логова: туда идут с полной грудью
        private void HangBells(List<Rectangle> bells, List<string> placed)
        {
            var taken = new List<Point>();
            int wanted = WorldGen.genRand.Next(MinHangingBells, MaxHangingBells + 1);
            for (int tries = 0; tries < 400 && taken.Count < wanted; tries++)
            {
                bool nearLair = taken.Count == 0 && tries < 80;
                int level = nearLair ? BottomLevel : WorldGen.genRand.Next(FirstLevel, _levels);
                int from = LevelStartGx(level) + 12, to = Math.Min(LevelEndGx(level) - 12, _dellGx - _dellHalf);
                if (nearLair)
                    to = Math.Min(to, from + 90);
                if (to <= from)
                    continue;

                // Второй по счёту — пробитый: пусть воздуху в них верят не сразу
                string structure = taken.Count % 3 == 1 ? PiercedBell : WholeBell;
                StructureData data = StructureIO.Load(ModContent.GetInstance<SoADev>(), structure);
                if (data == null)
                    return;
                int gx = WorldGen.genRand.Next(from, to);
                if (!TryFindBellSpot(gx, level, data, taken, out int left, out int top))
                    continue;

                Rectangle air = PlaceSunken(data, left, top, WorldGen.genRand.NextBool(), keepsAir: structure == WholeBell);
                if (!air.IsEmpty)
                    bells.Add(air);
                HangChain(left + data.Width / 2, top - 1, int.MaxValue);
                taken.Add(new Point(gx, level));
                placed.Add($"{structure} {left + data.Width / 2},{top}");
            }
        }

        private bool TryFindBellSpot(int gx, int level, StructureData data, List<Point> taken, out int left, out int top)
        {
            left = _grid.ToWorldX(gx) - data.Width / 2;
            int roofGy = LevelRoofGyAt(gx, level), floorGy = LevelFloorGyAt(gx, level);
            top = _grid.ToWorldY(roofGy + (int)((floorGy - roofGy) * WorldGen.genRand.NextFloat(BellHighest, BellLowest)));
            int half = data.Width / 2 + BellClearance;
            if (floorGy - roofGy < BellMinHall || _grid.ToWorldY(floorGy) - top - data.Height < BellBelow
                || level == 0 && Math.Abs(gx - _forestEntryGx) < EntryClear + half
                || NearDeckGap(gx, level, half + 4) || NearDeckGap(gx, level - 1, half + 4)
                || taken.Exists(other => other.Y == level && Math.Abs(other.X - gx) < BellGap))
                return false;

            for (int x = left - BellClearance; x < left + data.Width + BellClearance; x++)
            {
                for (int y = top - BellClearance; y < top + data.Height + BellBelow; y++)
                {
                    if (!WorldGen.InWorld(x, y, 10) || Main.tile[x, y].HasTile || Main.tile[x, y].LiquidAmount < 200)
                        return false;
                }
            }
            return true;
        }

        // Цепь от этой клетки вверх до первого блока. Возвращает её длину
        private static int HangChain(int x, int fromY, int longest)
        {
            int length = 0;
            for (int y = fromY; length < longest && WorldGen.InWorld(x, y, 10) && !WorldGen.SolidTile(x, y); y--, length++)
            {
                Tile tile = Main.tile[x, y];
                tile.HasTile = true;
                tile.TileType = TileID.Chain;
                WorldGen.SquareTileFrame(x, y);
            }
            return length;
        }

        // Над упавшим колоколом со свода свисает обрывок
        private void HangChainStub(ForestSite site)
        {
            int x = _grid.ToWorldX(site.Gx), y = _grid.ToWorldY(site.Gy) - site.Headroom;
            while (WorldGen.InWorld(x, y, 10) && !WorldGen.SolidTile(x, y))
                y--;
            int stub = WorldGen.genRand.Next(MinChainStub, MaxChainStub + 1);
            HangChain(x, y + stub, stub);
        }

        #endregion

        #region Добыча

        private static void FillChests(int left, int top, int width, int height, bool lair)
        {
            for (int x = left; x < left + width; x++)
            {
                for (int y = top; y < top + height; y++)
                {
                    // Верхний левый тайл сундука 2x2
                    Tile tile = Main.tile[x, y];
                    if (!tile.HasTile || !TileID.Sets.BasicChest[tile.TileType] || tile.TileFrameX % 36 != 0 || tile.TileFrameY % 36 != 0)
                        continue;
                    int index = Chest.FindChest(x, y);
                    if (index < 0)
                        index = Chest.CreateChest(x, y);
                    if (index < 0)
                        continue;
                    var fill = new ChestFill(Main.chest[index]);
                    if (lair)
                        FillLairChest(ref fill);
                    else
                        FillCampChest(ref fill);
                }
            }
        }

        // Припасы на одно погружение
        private static void FillCampChest(ref ChestFill fill)
        {
            fill.Add(WorldGen.genRand.NextBool() ? ModContent.ItemType<DeepBreathPotion>() : ItemID.GillsPotion, WorldGen.genRand.Next(1, 3));
            if (WorldGen.genRand.NextBool())
                fill.Add(ModContent.ItemType<SunkenTackle>(), WorldGen.genRand.Next(3, 8));
            if (WorldGen.genRand.NextBool(3))
                fill.Add(ModContent.ItemType<TidewovenLine>());
            if (WorldGen.genRand.NextBool(3))
                fill.Add(ItemID.Dynamite, WorldGen.genRand.Next(1, 4));
            if (WorldGen.genRand.NextBool())
                fill.Add(ItemID.Chain, WorldGen.genRand.Next(8, 21));
            fill.Add(ItemID.HealingPotion, WorldGen.genRand.Next(2, 5));
            fill.Add(ItemID.SilverCoin, WorldGen.genRand.Next(30, 95));
        }

        // Своей добычи у леса пока нет; здесь лучшее из того, что в моде уже есть
        private static void FillLairChest(ref ChestFill fill)
        {
            fill.Add(ItemID.GoldCoin, WorldGen.genRand.Next(9, 17));
            fill.Add(ModContent.ItemType<TidewovenLine>(), WorldGen.genRand.Next(2, 4));
            fill.Add(ModContent.ItemType<FangHook>());
            fill.Add(ModContent.ItemType<DeepBreathPotion>(), WorldGen.genRand.Next(3, 6));
            fill.Add(ModContent.ItemType<GripPotion>(), WorldGen.genRand.Next(2, 4));
            fill.Add(ItemID.Dynamite, WorldGen.genRand.Next(4, 9));
            fill.Add(ItemID.DivingHelmet);
        }

        #endregion
    }
}
