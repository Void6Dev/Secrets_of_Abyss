using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using Terraria.ModLoader;
using Terraria.WorldBuilding;
using SoA.Common.Utils;
using SoA.Content.Items.Consumables.Keys;
using SoA.Content.Items.Materials.FishingDrops;
using SoA.Content.Items.Materials.MonsterDrops;
using SoA.Content.Items.Placeables;
using SoA.Content.Items.Weapons;
using SoA.Content.Tiles.Furniture;
using SoA.Content.Tiles.Lighthouse;
using SoA.Content.Tiles.Shrines;

namespace SoA.Common.Systems.JungleLake
{
    // Рыбацкая деревня на сваях. Стоит на озере в джунглях, а не в океане:
    // море деревню погубило, и жить у него больше некому.
    //
    // Разделение труда осознанное. Хижины — авторские постройки, они стампятся
    // из Assets/Structures готовыми. Сваи, мосты и разрушения генерируются кодом,
    // потому что глубина под каждой платформой своя и заранее её не нарисовать.
    // Пока хижин нет, ставится процедурная заглушка — деревня работает уже сейчас.
    public class FishingVillagePass : GenPass
    {
        // Дерево джунглевое: доски деревня брала из того леса, в котором стояла
        private const ushort DeckTile = TileID.RichMahogany;
        private const ushort PileTile = TileID.RichMahoganyBeam;
        private const ushort HutWallType = WallID.RichMaogany;

        private const int MinPlatforms = 4;
        private const int MaxPlatforms = 7;
        private const int MinDeckWidth = 12;
        private const int MaxDeckWidth = 23;
        private const int PileSpacing = 5;

        // Деревня пала: просевших платформ теперь треть, а не четверть
        private const int RuinedPlatformChanceDenominator = 3;
        private const int LakeEdgeMargin = 3;   // у самого берега сваи ставить некуда

        // Названия модулей хижин. Строишь их в игре, экспортируешь StructureWand,
        // кладёшь в Assets/Structures — генератор подхватит автоматически
        private static readonly string[] HutModules = { "village_hut_a", "village_hut_b", "village_hut_c" };

        private const int WaterChestStyle = 17;

        // Целый дом: занимаемые клетки (без настила) и его первый сундук, -1 — сундука нет
        private readonly record struct Hut(Rectangle Area, int Chest);

        private readonly List<Hut> _huts = new();
        private readonly Mod _mod;
        private int _seabedScanBottom;

        public FishingVillagePass(string name, float loadWeight, Mod mod) : base(name, loadWeight)
        {
            _mod = mod;
        }

        protected override void ApplyPass(GenerationProgress progress, GameConfiguration configuration)
        {
            progress.Message = "Stilts rise from the shallows";

            if (!JungleLakeWorldData.Exists)
            {
                SoALog.Info("Village", "озера в джунглях нет, деревню ставить некуда");
                return;
            }

            int anchorX = JungleLakeWorldData.CenterX;
            int waterTop = JungleLakeWorldData.WaterTopY;
            int leftLimit = JungleLakeWorldData.LeftX + LakeEdgeMargin;
            int rightLimit = JungleLakeWorldData.RightX - LakeEdgeMargin;

            // Дно озера близко, глубоко сканировать нечего
            _seabedScanBottom = Math.Min(Main.maxTilesY - 40, JungleLakeWorldData.BedY + 8);

            _huts.Clear();
            int platforms = WorldGen.genRand.Next(MinPlatforms, MaxPlatforms + 1);
            int startX = Math.Max(leftLimit, anchorX - EstimateSpan(platforms) / 2);
            int cursorX = startX;

            int widestDeckX = -1, widestRoofY = 0, widestWidth = 0;
            int previousEdgeX = -1, previousDeckY = 0;
            int chestsPlaced = 0;

            for (int index = 0; index < platforms; index++)
            {
                int width = WorldGen.genRand.Next(MinDeckWidth, MaxDeckWidth);

                // За берег деревня не вылезает: дальше сваям не во что упираться
                if (cursorX + width > rightLimit)
                    break;

                int deckY = waterTop - WorldGen.genRand.Next(4, 16);

                // Просевшая платформа стоит почти у воды и без хижины. Разрушение
                // должно быть выборочным, иначе деревня читается как ровный ряд
                bool ruined = WorldGen.genRand.NextBool(RuinedPlatformChanceDenominator);
                if (ruined)
                    deckY = waterTop - WorldGen.genRand.Next(-2, 3);

                if (!BuildPlatform(cursorX, deckY, width, ruined, ref chestsPlaced))
                {
                    cursorX += width + WorldGen.genRand.Next(9, 24);
                    continue;
                }

                if (!ruined && width > widestWidth)
                {
                    widestWidth = width;
                    widestDeckX = cursorX;
                    widestRoofY = _huts.Count > 0 ? _huts[^1].Area.Top : deckY;
                }

                if (previousEdgeX != -1)
                    BuildBridge(previousEdgeX, previousDeckY, cursorX, deckY);

                previousEdgeX = cursorX + width - 1;
                previousDeckY = deckY;
                cursorX += width + WorldGen.genRand.Next(9, 24);
            }

            // Вышка вытягивает силуэт вверх: у деревни он низкий, и без неё
            // она теряется среди джунглевых деревьев. Стоит на крыше самого широкого дома:
            // от настила её столбы прошли бы сквозь комнату и сундук
            if (widestDeckX != -1)
                BuildWatchtower(widestDeckX + widestWidth / 2, widestRoofY);

            int locked = LockHouses();

            WorldGen.RangeFrame(startX - 8, waterTop - 60, cursorX + 8, _seabedScanBottom);
            SoALog.Info("Village",
                $"деревня на озере: x={startX}..{cursorX}, зеркало={waterTop}, сундуков={chestsPlaced}, домов={_huts.Count}, заперто={locked}");
        }

        private static int EstimateSpan(int platforms)
            => platforms * ((MinDeckWidth + MaxDeckWidth) / 2 + 16);

        // Настил, сваи под ним и хижина сверху
        private bool BuildPlatform(int leftX, int deckY, int width, bool ruined, ref int chestsPlaced)
        {
            if (leftX < 40 || leftX + width >= Main.maxTilesX - 40)
                return false;

            // Настил под хижиной обязан быть ровным: пол вело волной, хижина строилась
            // по уровню первого столбца, и под сундуком оказывалась пустота — поэтому
            // сундуки не ставились вообще. Волну оставляем только просевшим платформам,
            // и по смыслу так честнее: целый помост ровный, рухнувший перекошен
            int[] deckLevel = new int[width];
            int tilt = ruined ? WorldGen.genRand.Next(-1, 2) : 0;
            for (int i = 0; i < width; i++)
            {
                deckLevel[i] = deckY + (int)(tilt * i / (float)width * 3f);
                if (ruined && WorldGen.genRand.NextBool(6))
                    deckLevel[i]++;
            }

            bool anyDeck = false;
            for (int i = 0; i < width; i++)
            {
                // У просевшей платформы настил рваный
                if (ruined && WorldGen.genRand.NextBool(3))
                    continue;

                int x = leftX + i;
                PlaceSolid(x, deckLevel[i], DeckTile);
                anyDeck = true;

                if (i % PileSpacing == WorldGen.genRand.Next(PileSpacing))
                    BuildPile(x, deckLevel[i] + 1, ruined);
            }

            if (!anyDeck)
                return false;

            // Крайние сваи ставим всегда — без них настил висит в воздухе
            BuildPile(leftX, deckLevel[0] + 1, ruined);
            BuildPile(leftX + width - 1, deckLevel[width - 1] + 1, ruined);

            if (!ruined)
                RaiseHut(leftX, deckLevel[0], width, ref chestsPlaced);

            return true;
        }

        // Свая от настила до дна. Дно ищем по месту: под каждой платформой оно своё
        private void BuildPile(int x, int fromY, bool ruined)
        {
            int floorY = FindSeabed(x, fromY);
            if (floorY == -1)
                return;

            // Часть свай подломлена и не достаёт дна
            int stopY = ruined || WorldGen.genRand.NextBool(4)
                ? floorY - WorldGen.genRand.Next(3, 12)
                : floorY;

            int lean = WorldGen.genRand.NextBool(3) ? WorldGen.genRand.Next(-1, 2) : 0;
            for (int y = fromY; y <= stopY; y++)
            {
                int drift = lean == 0 ? 0 : (y - fromY) / 9 * lean;
                PlaceSolid(x + drift, y, PileTile);
            }

            // Подпорка-раскос у дна
            if (!ruined && WorldGen.genRand.NextBool(3) && stopY - 6 > fromY)
            {
                int braceDir = WorldGen.genRand.NextBool() ? 1 : -1;
                for (int step = 1; step <= WorldGen.genRand.Next(3, 7); step++)
                    PlaceSolid(x + braceDir * step, stopY - step, PileTile);
            }
        }

        // Хижина: стамп авторского модуля, а пока его нет — процедурная заглушка
        private void RaiseHut(int leftX, int deckY, int width, ref int chestsPlaced)
        {
            string module = HutModules[WorldGen.genRand.Next(HutModules.Length)];
            if (StructureIO.TryGetSize(_mod, module, out int w, out int h) && w <= width + 4)
            {
                int topLeftX = leftX + (width - w) / 2;
                int topLeftY = deckY - h;
                if (StructureIO.Place(_mod, module, topLeftX, topLeftY, WorldGen.genRand.NextBool()))
                {
                    int chest = PopulateStructureChests(topLeftX, topLeftY, w, h, ref chestsPlaced);
                    _huts.Add(new Hut(new Rectangle(topLeftX, topLeftY, w, h), chest));
                    return;
                }
            }

            BuildFallbackHut(leftX, deckY, width, ref chestsPlaced);
        }

        private void BuildFallbackHut(int leftX, int deckY, int width, ref int chestsPlaced)
        {
            int hutWidth = Math.Min(width - 2, WorldGen.genRand.Next(8, 14));
            if (hutWidth < 5)
                return;

            int hutLeft = leftX + (width - hutWidth) / 2;
            int height = WorldGen.genRand.Next(5, 8);
            int roofY = deckY - height;

            for (int x = hutLeft; x < hutLeft + hutWidth; x++)
            {
                for (int y = roofY; y < deckY; y++)
                {
                    bool isEdge = x == hutLeft || x == hutLeft + hutWidth - 1 || y == roofY;
                    // Проёмы в обеих боковых стенах: мосты подходят с двух сторон
                    bool doorway = y >= deckY - 3 && y != roofY && (x == hutLeft || x == hutLeft + hutWidth - 1);

                    if (isEdge && !doorway)
                        PlaceSolid(x, y, DeckTile);
                    else
                        ClearAndWall(x, y);
                }
            }

            PlaceDoor(hutLeft, deckY - 2);
            PlaceDoor(hutLeft + hutWidth - 1, deckY - 2);

            // Свет виден издалека и делает деревню заметной ночью. Под крышей: ниже он мешал бы двери
            if (WorldGen.genRand.NextBool(2))
                WorldGen.PlaceTile(hutLeft + 2, deckY - 4, ModContent.TileType<Ttorch_tile>(), true);

            // Сундук есть в каждом целом доме: пустой дом незачем и запирать
            int chest = PlaceVillageChest(hutLeft + hutWidth / 2 - 1, deckY - 1, chestsPlaced);
            if (chest >= 0)
                chestsPlaced++;

            _huts.Add(new Hut(new Rectangle(hutLeft, roofY, hutWidth, height), chest));
        }

        private static void PlaceDoor(int x, int middleY)
            => WorldGen.PlaceDoor(x, middleY, TileID.ClosedDoor, ContentSamples.ItemsByType[ItemID.RichMahoganyDoor].placeStyle);

        // Раздаёт дома хозяевам и прячет ключи. Один дом остаётся открытым (если он не единственный):
        // деревня должна что-то давать сразу. Запираются только дома с дверью и сундуком —
        // без двери ключ не к чему приложить
        private int LockHouses()
        {
            var free = new List<Hut>();
            foreach (Hut hut in _huts)
            {
                if (hut.Chest >= 0 && HasDoor(hut.Area))
                    free.Add(hut);
            }
            if (free.Count > 1)
                free.RemoveAt(0);   // первый сундук несёт удочку — он и открыт

            // Домов обычно меньше, чем хозяев, поэтому набор у каждого мира свой. Староста всегда
            // второй: его дом есть почти везде, но единственным запертым не бывает — ключ у мини-босса
            var owners = new List<VillageResident> { VillageResident.Netmaker, VillageResident.Fisherman, VillageResident.Diver };
            for (int i = owners.Count - 1; i > 0; i--)
            {
                int j = WorldGen.genRand.Next(i + 1);
                (owners[i], owners[j]) = (owners[j], owners[i]);
            }
            owners.Insert(1, VillageResident.Elder);

            int locked = 0;
            foreach (VillageResident owner in owners)
            {
                if (free.Count == 0)
                    break;
                if (owner == VillageResident.Diver && !PlaceSpringChest())
                    continue;

                int pick = WorldGen.genRand.Next(free.Count);
                Hut hut = free[pick];
                free.RemoveAt(pick);

                Rectangle area = hut.Area;
                area.Height++;   // ряд настила: иначе в дом войдут снизу
                VillageLockSystem.Register(owner, area);
                AddLockedLoot(hut.Chest, owner);
                MarkSightZone(hut.Area);
                locked++;
            }
            return locked;
        }

        private static bool HasDoor(Rectangle area)
        {
            for (int x = area.Left; x < area.Right; x++)
            {
                for (int y = area.Top; y < area.Bottom; y++)
                {
                    if (Main.tile[x, y].HasTile && TileLoader.OpenDoorID(Main.tile[x, y]) >= 0)
                        return true;
                }
            }
            return false;
        }

        // Снаружи не видно, что в запертом доме. У авторских модулей зона нарисована в самом .str
        private static void MarkSightZone(Rectangle area)
        {
            for (int x = area.Left; x < area.Right; x++)
            {
                for (int y = area.Top; y < area.Bottom; y++)
                {
                    if (SightZoneSystem.Contains(x, y))
                        return;
                }
            }
            SightZoneSystem.SetArea(new Rectangle(area.Left + 1, area.Top + 1, area.Width - 2, area.Height - 1), true);
        }

        // Жерло родника у дна шириной ровно в сундук (JungleLakePass.CarveSpring)
        private static bool PlaceSpringChest()
        {
            if (!JungleLakeWorldData.HasSpring)
                return false;
            int index = WorldGen.PlaceChest(JungleLakeWorldData.SpringX - 1, JungleLakeWorldData.SpringY,
                TileID.Containers, false, WaterChestStyle);
            if (index < 0)
                return false;
            TryAdd(index, ModContent.ItemType<DiverKey>(), 1);
            TryAdd(index, ItemID.GillsPotion, WorldGen.genRand.Next(2, 4));
            TryAdd(index, ItemID.SilverCoin, WorldGen.genRand.Next(40, 90));
            return true;
        }

        // За запертой дверью лежит больше, чем в открытом доме; у старосты — больше всего
        private static void AddLockedLoot(int chest, VillageResident owner)
        {
            TryAdd(chest, ItemID.GoldCoin, WorldGen.genRand.Next(1, 4));
            switch (owner)
            {
                case VillageResident.Netmaker:
                    TryAdd(chest, ItemID.Rope, WorldGen.genRand.Next(50, 100));
                    TryAdd(chest, ItemID.CratePotion, WorldGen.genRand.Next(1, 3));
                    break;
                case VillageResident.Fisherman:
                    TryAdd(chest, ModContent.ItemType<LiveBait>(), 1);
                    TryAdd(chest, ItemID.FishingPotion, WorldGen.genRand.Next(2, 4));
                    TryAdd(chest, ItemID.SonarPotion, WorldGen.genRand.Next(1, 3));
                    break;
                case VillageResident.Elder:
                    TryAdd(chest, ItemID.GoldCoin, WorldGen.genRand.Next(3, 6));
                    TryAdd(chest, ModContent.ItemType<Ichthyofang>(), WorldGen.genRand.Next(4, 8));
                    TryAdd(chest, ModContent.ItemType<TideCrate>(), 2);
                    break;
                case VillageResident.Diver:
                    TryAdd(chest, ItemID.FlipperPotion, WorldGen.genRand.Next(2, 4));
                    TryAdd(chest, ItemID.ShinePotion, WorldGen.genRand.Next(2, 4));
                    break;
            }
        }

        // В первую свободную ячейку сундука
        private static bool TryAdd(int chest, int type, int stack)
        {
            if (chest < 0)
                return false;
            foreach (Item item in Main.chest[chest].item)
            {
                if (!item.IsAir)
                    continue;
                item.SetDefaults(type);
                item.stack = stack;
                return true;
            }
            return false;
        }

        // Верёвочный мост между платформами: провисает по параболе
        private void BuildBridge(int fromX, int fromY, int toX, int toY)
        {
            int span = toX - fromX;
            if (span < 3 || span > 40)
                return;

            int sag = Math.Max(1, span / 6 + WorldGen.genRand.Next(0, 3));
            for (int i = 1; i < span; i++)
            {
                float t = i / (float)span;
                float curve = 4f * t * (1f - t);   // 0 на концах, 1 в середине
                int y = (int)(TideNoise.Lerp(fromY, toY, t) + curve * sag);

                // Обрыв в середине пролёта: не все мосты пережили годы
                if (WorldGen.genRand.NextBool(24))
                    break;

                WorldGen.PlaceTile(fromX + i, y, TileID.Platforms, true, false, -1, 0);
            }
        }

        private void BuildWatchtower(int x, int baseY)
        {
            int height = WorldGen.genRand.Next(15, 25);
            int topY = baseY - height;

            for (int y = baseY - 1; y >= topY; y--)
            {
                PlaceSolid(x - 1, y, PileTile);
                PlaceSolid(x + 1, y, PileTile);
                // Поперечины через неравные промежутки
                if ((baseY - y) % WorldGen.genRand.Next(3, 6) == 0)
                    PlaceSolid(x, y, PileTile);
            }

            for (int dx = -2; dx <= 2; dx++)
                PlaceSolid(x + dx, topY - 1, DeckTile);

            WorldGen.PlaceTile(x, topY - 2, ModContent.TileType<Ttorch_tile>(), true);
        }

        // Возвращает первый сундук постройки или -1
        private int PopulateStructureChests(int left, int top, int w, int h, ref int chestsPlaced)
        {
            int first = -1;
            for (int x = left; x < left + w; x++)
            {
                for (int y = top; y < top + h; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (!tile.HasTile || !Main.tileContainer[tile.TileType])
                        continue;
                    if (tile.TileFrameX % 36 != 0 || tile.TileFrameY % 36 != 0)
                        continue;

                    int index = Chest.CreateChest(x, y);
                    if (index == -1)
                        index = Chest.FindChest(x, y);
                    if (index < 0)
                        continue;

                    FillVillageChest(Main.chest[index], chestsPlaced);
                    chestsPlaced++;
                    if (first < 0)
                        first = index;
                }
            }
            return first;
        }

        private static int PlaceVillageChest(int x, int y, int alreadyPlaced)
        {
            int index = WorldGen.PlaceChest(x, y, TileID.Containers, false, 0);
            if (index >= 0)
                FillVillageChest(Main.chest[index], alreadyPlaced);
            return index;
        }

        // Лут рыбацкий, а не пиратский: снасти, наживка, припасы.
        // Первый сундук содержит вещь, ради которой стоит сюда доплыть
        private static void FillVillageChest(Chest chest, int alreadyPlaced)
        {
            var fill = new ChestFill(chest);

            if (alreadyPlaced == 0)
            {
                fill.Add(ItemID.ReinforcedFishingPole);
                fill.Add(ModContent.ItemType<Ichthyofang>(), WorldGen.genRand.Next(2, 6));
            }

            // Снасти деревни — единственный запас на удочку прилива до того,
            // как игрок начнёт вылавливать их сам
            fill.Add(ModContent.ItemType<SunkenTackle>(), WorldGen.genRand.Next(2, 6));
            fill.Add(ItemID.SilverCoin, WorldGen.genRand.Next(15, 70));
            fill.Add(ModContent.ItemType<Tidesand>(), WorldGen.genRand.Next(20, 50));
            fill.Add(ItemID.GillsPotion, WorldGen.genRand.Next(1, 3));

            if (WorldGen.genRand.NextBool(3))
                fill.Add(ModContent.ItemType<TideCrate>());

            if (WorldGen.genRand.NextBool())
                fill.Add(ItemID.MasterBait, WorldGen.genRand.Next(1, 3));
            else
                fill.Add(ItemID.ApprenticeBait, WorldGen.genRand.Next(2, 6));

            if (WorldGen.genRand.NextBool(3))
                fill.Add(ItemID.Sextant);
        }

        private int FindSeabed(int x, int fromY) => GenTiles.FindFloor(x, fromY, _seabedScanBottom);

        private static void PlaceSolid(int x, int y, ushort type) => GenTiles.PlaceSolid(x, y, type);

        private static void ClearAndWall(int x, int y) => GenTiles.Clear(x, y, HutWallType);
    }
}
