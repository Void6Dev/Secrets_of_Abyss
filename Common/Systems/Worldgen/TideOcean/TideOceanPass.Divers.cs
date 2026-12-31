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
using SoADev.Content.Items.Materials;
using SoADev.Content.Items.Materials.FishingDrops;
using SoADev.Content.Tiles.Furniture.Sets;

namespace SoADev.Common.Systems.TideOcean
{
    // Что осталось в Чёрном лесу от ныряльщиков: лагеря на дне этажей и водолазные колокола на цепях.
    // Чем ближе к логову змея, тем лагеря сильнее разбиты; самое ценное — в обломках у него в логове.
    // Места у них одни во всех мирах, в Большой воде нет ни тех, ни других.
    // Постройки — черновики Assets/Structures (diver_camp_*, diving_bell*, lair_*): их можно переделать жезлом,
    // код берёт из файла всё, включая размеры. Воздух остаётся там, где у колокола своя стена, остальное затоплено
    public partial class TideOceanPass
    {
        // От целого к разбитому
        private static readonly string[] CampStructures =
            ["diver_camp_1", "diver_camp_2", "diver_camp_3", "diver_camp_4", "diver_camp_5"];
        private const string WholeBell = "diving_bell", PiercedBell = "diving_bell_pierced", TornBell = "diving_bell_torn";
        private const string LairWreck = "lair_wreck", LairCarcass = "lair_carcass";

        private const int CampGap = 7;                 // между лагерем и всем остальным
        private const int CampReach = 60;              // не встал на своё место — ищем рядом, не дальше
        private const int CampMaxSlope = 7;

        private const int BellMinHall = 38, BellClearance = 3, BellBelow = 12;
        private const int BellReach = 34, BellTries = 160;
        private const float BellHighest = 0.22f, BellLowest = 0.55f;     // верх колокола, доля просвета от свода
        private const int MinChainStub = 5, MaxChainStub = 13;

        #region Разметка

        private void PlanDivers()
        {
            AddStructureSite(LairCarcass, BottomLevel, LairShareGx(CarcassShare));
            AddStructureSite(LairWreck, BottomLevel, LairShareGx(WreckShare));

            // Предупреждение тем, кто свернул не туда: по пути к зеву — раздавленный лагерь и упавший колокол
            PlanSite(CampStructures[4], BottomLevel, _lairMouthGx + 26);
            PlanSite(TornBell, BottomLevel, _lairMouthGx + 58);
            PlanSite(CampStructures[0], 0, _forestEntryGx + 46);
            PlanSite(CampStructures[1], 0, _rimEastGx + 24);
            PlanSite(CampStructures[WorldGen.genRand.Next(2, 4)], 0, ShellThickness + SilenceFromEnd + ShelterHalf + 25);
        }

        private int LairShareGx(float share) => (int)TideNoise.Lerp(ShellThickness, _lairMouthGx, share);

        private void PlanSite(string structure, int level, int gx)
        {
            if (!StructureIO.TryGetSize(ModContent.GetInstance<SoADev>(), structure, out int width, out _))
                return;
            int half = width / 2 + 1;
            gx += PlaceShift();
            for (int step = 0; step <= CampReach * 2; step++)
            {
                int column = gx + (step % 2 == 0 ? step / 2 : -(step + 1) / 2);
                if (!SiteFits(column, level, half) || FloorSwing(column, half, level) > CampMaxSlope)
                    continue;
                AddStructureSite(structure, level, column);
                return;
            }
        }

        private bool SiteFits(int gx, int level, int half)
            => gx - half > LevelStartGx(level) + CampGap && gx + half < _forestLimit - CampGap
                && !NearForestSite(gx, level, half + CampGap) && !InGreatWater(gx, half + CampGap)
                && !(level == 0 && (NearDeckGap(gx, half + CampGap) || Math.Abs(gx - _forestEntryGx) < half + EntryClear));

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
            _bellAir = bells;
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

        // Колокола висят в толще, где до пузырниц на дне далеко: перед зевом логова, у раковины тишины, над обоими
        // берегами Большой воды. Второй — пробитый: пусть воздуху в них верят не сразу
        private void HangBells(List<Rectangle> bells, List<string> placed)
        {
            HangBell(WholeBell, BottomLevel, _lairMouthGx + 44, bells, placed);
            HangBell(PiercedBell, 0, ShellThickness + SilenceFromEnd + ShelterHalf + 17, bells, placed);
            HangBell(WholeBell, 0, _rimWestGx - 62, bells, placed);
            HangBell(WholeBell, 0, _rimEastGx + 30, bells, placed);
        }

        private void HangBell(string structure, int level, int gx, List<Rectangle> bells, List<string> placed)
        {
            StructureData data = StructureIO.Load(ModContent.GetInstance<SoADev>(), structure);
            for (int tries = 0; data != null && tries < BellTries; tries++)
            {
                int reach = PlaceJitter + (BellReach - PlaceJitter) * tries / BellTries;
                if (!TryFindBellSpot(gx + WorldGen.genRand.Next(-reach, reach + 1), level, data, out int left, out int top))
                    continue;

                Rectangle air = PlaceSunken(data, left, top, WorldGen.genRand.NextBool(), keepsAir: structure == WholeBell);
                if (!air.IsEmpty)
                    bells.Add(air);
                HangChain(left + data.Width / 2, top - 1, int.MaxValue);
                placed.Add($"{structure} {left + data.Width / 2},{top}");
                return;
            }
        }

        private bool TryFindBellSpot(int gx, int level, StructureData data, out int left, out int top)
        {
            left = _grid.ToWorldX(gx) - data.Width / 2;
            int roofGy = LevelRoofGyAt(gx, level), floorGy = LevelFloorGyAt(gx, level);
            top = _grid.ToWorldY(roofGy + (int)((floorGy - roofGy) * WorldGen.genRand.NextFloat(BellHighest, BellLowest)));
            int half = data.Width / 2 + BellClearance;
            if (floorGy - roofGy < BellMinHall || _grid.ToWorldY(floorGy) - top - data.Height < BellBelow
                || level == 0 && Math.Abs(gx - _forestEntryGx) < EntryClear + half || NearDeckGap(gx, half + 4))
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
                    // В черновиках стоят обычные сундуки и бочки, в мире на их месте — сундук бездны
                    ChestTiles.Retype(x, y, FurnitureSets.Abyss.TileType(FurnitureKind.Chest));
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
            fill.Add(ModContent.ItemType<DeepBreathingTechniquePotion>(), WorldGen.genRand.Next(1, 3));
            if (WorldGen.genRand.NextBool())
                fill.Add(ModContent.ItemType<SunkenTackle>(), WorldGen.genRand.Next(3, 8));
            if (WorldGen.genRand.NextBool(3))
                fill.Add(ModContent.ItemType<TidewovenLine>());
            if (WorldGen.genRand.NextBool(3))
                fill.Add(ItemID.Dynamite, WorldGen.genRand.Next(1, 4));
            if (WorldGen.genRand.NextBool())
                fill.Add(ItemID.Chain, WorldGen.genRand.Next(8, 21));
            if (WorldGen.genRand.NextBool())
                fill.Add(ModContent.ItemType<Rubber>(), WorldGen.genRand.Next(2, 5));
            fill.Add(ItemID.HealingPotion, WorldGen.genRand.Next(2, 5));
            fill.Add(ItemID.SilverCoin, WorldGen.genRand.Next(30, 95));
        }

        // Своей добычи у леса пока нет; здесь лучшее из того, что в моде уже есть
        private static void FillLairChest(ref ChestFill fill)
        {
            fill.Add(ItemID.GoldCoin, WorldGen.genRand.Next(9, 17));
            fill.Add(ModContent.ItemType<TidewovenLine>(), WorldGen.genRand.Next(2, 4));
            fill.Add(ModContent.ItemType<FangHook>());
            fill.Add(ModContent.ItemType<DeepBreathingTechniquePotion>(), WorldGen.genRand.Next(3, 6));
            fill.Add(ModContent.ItemType<GripPotion>(), WorldGen.genRand.Next(2, 4));
            fill.Add(ItemID.Dynamite, WorldGen.genRand.Next(4, 9));
            fill.Add(ItemID.DivingHelmet);
        }

        #endregion
    }
}
