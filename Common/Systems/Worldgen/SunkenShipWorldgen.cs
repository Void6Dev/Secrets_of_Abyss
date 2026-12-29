using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using Terraria.WorldBuilding;
using Terraria.ModLoader;
using SoADev.Common.Utils;
using SoADev.Content.Items.Accessories;
using SoADev.Content.Items.Consumables;
using SoADev.Content.Items.Materials.MonsterDrops;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Systems
{
    // Затонувший корабль Ничьего берега: стамп готовой постройки из Assets/Structures/sunken_ship.str
    // (обломки, собранные автором 2026-12-09). Каюта капитана наверху юта — воздушный карман:
    // единственный вход в неё — люк снизу, и вода туда не поднимается (жидкость в Террарии
    // вверх не течёт). Люк заперт до ключа, а весь корабль не ломается, пока жив Король-краб
    // (SunkenShipSystem). По умолчанию нос смотрит вправо; если океан слева от центра мира —
    // постройка отражается по горизонтали. Сундуки структура не хранит,
    // поэтому после установки регистрируем их заново и наполняем кодом.
    public class SunkenShipPass : GenPass
    {
        private const string StructureName = SunkenShipSystem.StructureName;
        private const int BuryDepth = 5;        // нижние ряды корпуса утоплены в дно
        private const int MinWaterDepth = 20;   // столько воды нужно, чтобы корабль ушёл под воду
        private const int WaterOverTop = 4;     // столько воды над верхом юта
        private const int MaxExtraBury = 16;    // глубже в дно корабль не уходит
        private const int ScanStart = 90;       // от края мира вглубь океана
        private const int ScanEnd = 360;
        private const int FallbackOffset = 220;

        private readonly Mod _mod;

        public SunkenShipPass(string name, float loadWeight, Mod mod) : base(name, loadWeight)
        {
            _mod = mod;
        }

        protected override void ApplyPass(GenerationProgress progress, GameConfiguration configuration)
        {
            progress.Message = "Sinking a forgotten ship";

            if (!StructureIO.TryGetSize(_mod, StructureName, out int w, out int h))
                return;

            int jungleDir = -GenVars.dungeonSide;    // океан со стороны джунглей
            bool mirror = jungleDir == -1;           // океан слева → отражаем корабль
            int half = w / 2;

            int bestCx = -1, bestFloor = 0, bestFit = int.MaxValue;

            // Генератор биома специально ровняет террасу зоны 2 под корпус.
            // Свой скан оставляем на случай, если биом не сгенерировался
            if (TideOcean.TideOceanPass.ShipAnchorX != 0)
            {
                bestCx = TideOcean.TideOceanPass.ShipAnchorX;
                bestFloor = TideOcean.TideOceanPass.ShipAnchorFloorY;
            }

            // Скан океана: ищем ровную площадку шириной с корпус
            for (int offset = ScanStart + half; bestCx == -1 && offset <= ScanEnd; offset += 4)
            {
                int cx = jungleDir == -1 ? offset : Main.maxTilesX - offset;
                if (!EvaluateSite(cx, half, out int floorY, out int fit))
                    continue;
                if (fit < bestFit)
                {
                    bestFit = fit;
                    bestCx = cx;
                    bestFloor = floorY;
                }
                if (bestFit <= 6)
                    break;
            }

            // Запасная позиция, если ровной площадки не нашлось
            if (bestCx == -1)
            {
                bestCx = jungleDir == -1 ? FallbackOffset : Main.maxTilesX - FallbackOffset;
                if (!ColumnWaterFloor(bestCx, out _, out bestFloor))
                    return; // воды нет вовсе — корабль тонуть негде
            }

            int topLeftX = bestCx - half;
            int topLeftY = bestFloor + BuryDepth - (h - 1);

            // В мелком море (малый мир: полка всего в ~40 тайлах под водой) ют и обломок
            // мачты торчали над водой. Корабль лежит на дне — сажаем его глубже в ил,
            // но не больше MaxExtraBury: трюм внутри корпуса остаётся, снаружи его заносит песком
            int surfaceY = WaterSurfaceAbove(bestCx, bestFloor);
            topLeftY += Math.Clamp(surfaceY + WaterOverTop - topLeftY, 0, MaxExtraBury);

            FillSeabedUnder(topLeftX, w, topLeftY + h);
            if (!StructureIO.Place(_mod, StructureName, topLeftX, topLeftY, mirror))
                return;
            SunkenShipSystem.Register(new Point(topLeftX, topLeftY), mirror);
            PopulateChests(new Rectangle(topLeftX, topLeftY, w, h));

            WorldGen.RangeFrame(topLeftX - 2, topLeftY - 2, topLeftX + w + 2, topLeftY + h + 2);
        }

        // Ровность дна под всей шириной корпуса + достаточная глубина воды
        private static bool EvaluateSite(int cx, int half, out int floorY, out int fit)
        {
            floorY = 0;
            fit = int.MaxValue;
            int minFloor = int.MaxValue, maxFloor = int.MinValue;
            long sum = 0;
            int count = 0;

            for (int lx = -half + 6; lx <= half - 6; lx += 10)
            {
                int x = cx + lx;
                if (x <= 30 || x >= Main.maxTilesX - 30)
                    return false;
                if (!ColumnWaterFloor(x, out int waterTop, out int floor))
                    return false;
                if (floor - waterTop < MinWaterDepth)
                    return false;

                minFloor = Math.Min(minFloor, floor);
                maxFloor = Math.Max(maxFloor, floor);
                sum += floor;
                count++;
            }

            if (count == 0)
                return false;

            fit = maxFloor - minFloor;
            floorY = (int)(sum / count);
            return true;
        }

        // Поверхность моря над площадкой: от дна вверх по столбу воды. Сверху вниз искать
        // нельзя — первой попадётся вода на летающем острове
        private static int WaterSurfaceAbove(int x, int floorY)
        {
            int y = floorY - 1;
            while (y > 40)
            {
                Tile tile = Main.tile[x, y];
                if (tile.LiquidAmount == 0 || (tile.HasTile && Main.tileSolid[tile.TileType]))
                    break;
                y--;
            }
            return y + 1;
        }

        // Верх воды и первый твёрдый пол под ней в колонке
        private static bool ColumnWaterFloor(int x, out int waterTop, out int floor)
        {
            waterTop = -1;
            floor = -1;
            for (int y = 40; y < (int)Main.worldSurface + 120; y++)
            {
                Tile tile = Main.tile[x, y];
                if (waterTop == -1 && tile.LiquidAmount > 100 && tile.LiquidType == LiquidID.Water)
                    waterTop = y;
                if (waterTop != -1 && tile.HasTile && Main.tileSolid[tile.TileType])
                {
                    floor = y;
                    break;
                }
            }
            return waterTop != -1 && floor != -1;
        }

        // Засыпаем пустоты под корпусом до грунта, чтобы корабль не висел над полостью
        private static void FillSeabedUnder(int leftX, int width, int bottomRowY)
        {
            ushort sand = (ushort)ModContent.TileType<Tidesand_tile>();
            ushort stone = (ushort)ModContent.TileType<Tidestone_tile>();
            int maxY = (int)Main.worldSurface + 140;

            for (int x = leftX; x < leftX + width; x++)
            {
                for (int y = bottomRowY; y < maxY; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.HasTile && Main.tileSolid[tile.TileType])
                        break;
                    tile.ResetToType(y < bottomRowY + 5 ? sand : stone);
                    tile.LiquidAmount = 0;
                }
            }
        }

        // Структура хранит только тайлы сундуков — регистрируем их заново и наполняем.
        // Роль сундука — по его виду (рамка не зависит от отражения постройки):
        // красное дерево — капитанский в сухой каюте, бореальные — рундуки кубрика,
        // бочки — припасы трюма, остальные — трюмные. Капитанский наполняется первым:
        // приманка Короля-краба лежит в нём, а если его нет — в первом трюмном.
        private static void PopulateChests(Rectangle area)
        {
            int captainStyle = ChestStyle(ItemID.RichMahoganyChest);
            int lockerStyle = ChestStyle(ItemID.BorealWoodChest);
            int barrelStyle = ChestStyle(ItemID.Barrel);

            var found = new List<(Chest chest, int style)>();
            for (int x = area.Left; x < area.Right; x++)
            {
                for (int y = area.Top; y < area.Bottom; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (!tile.HasTile || tile.TileType != TileID.Containers)
                        continue;
                    // Только левый-верхний угол сундука
                    if (tile.TileFrameX % 36 != 0 || tile.TileFrameY % 36 != 0)
                        continue;

                    int idx = Chest.CreateChest(x, y);
                    if (idx == -1)
                        idx = Chest.FindChest(x, y);
                    if (idx >= 0)
                        found.Add((Main.chest[idx], tile.TileFrameX / 36));
                }
            }

            bool baitPlaced = false;
            foreach (var (chest, _) in found.Where(c => c.style == captainStyle))
                FillCaptainChest(chest, ref baitPlaced);
            foreach (var (chest, style) in found.Where(c => c.style != captainStyle))
            {
                if (style == lockerStyle)
                    FillLocker(chest);
                else if (style == barrelStyle)
                    FillBarrel(chest, ref baitPlaced);
                else
                    FillHoldChest(chest, ref baitPlaced);
            }
        }

        private static int ChestStyle(int itemType) => ContentSamples.ItemsByType[itemType].placeStyle;

        // Заполнение сундука по порядку слотов
        private sealed class ChestFiller
        {
            private readonly Chest _chest;
            private int _slot;

            public ChestFiller(Chest chest) => _chest = chest;

            public void Add(int type, int stack)
            {
                if (_slot >= Chest.maxItems || type <= 0 || stack <= 0)
                    return;
                _chest.item[_slot].SetDefaults(type);
                _chest.item[_slot].stack = stack;
                _slot++;
            }
        }

        private static void FillCaptainChest(Chest chest, ref bool baitPlaced)
        {
            var fill = new ChestFiller(chest);
            fill.Add(ModContent.ItemType<KunkasBoots>(), 1);
            if (!baitPlaced)
            {
                fill.Add(ModContent.ItemType<CrabRoyalBait>(), 1);
                baitPlaced = true;
            }
            fill.Add(ItemID.GoldCoin, WorldGen.genRand.Next(5, 12));
            fill.Add(ModContent.ItemType<Ichthyofang>(), WorldGen.genRand.Next(1, 6));
            fill.Add(ItemID.GillsPotion, WorldGen.genRand.Next(2, 4));
            fill.Add(ItemID.SwiftnessPotion, WorldGen.genRand.Next(2, 4));
            fill.Add(ItemID.PirateHat, 1);
        }

        // Рундук матроса: личные вещи, немного серебра
        private static void FillLocker(Chest chest)
        {
            var fill = new ChestFiller(chest);
            int[] clothes = { ItemID.SailorHat, ItemID.SailorShirt, ItemID.SailorPants };
            fill.Add(clothes[WorldGen.genRand.Next(clothes.Length)], 1);
            fill.Add(ItemID.SilverCoin, WorldGen.genRand.Next(10, 40));
            fill.Add(ItemID.BottledWater, WorldGen.genRand.Next(1, 4));
            if (WorldGen.genRand.NextBool())
                fill.Add(ItemID.Rope, WorldGen.genRand.Next(10, 30));
            if (WorldGen.genRand.NextBool(3))
                fill.Add(ModContent.ItemType<Ichthyofang>(), WorldGen.genRand.Next(1, 3));
        }

        // Бочка в трюме: судовые припасы
        private static void FillBarrel(Chest chest, ref bool baitPlaced)
        {
            var fill = new ChestFiller(chest);
            if (!baitPlaced)
            {
                fill.Add(ModContent.ItemType<CrabRoyalBait>(), 1);
                baitPlaced = true;
            }
            if (WorldGen.genRand.NextBool())
                fill.Add(ItemID.Cannonball, WorldGen.genRand.Next(3, 9));
            if (WorldGen.genRand.NextBool())
                fill.Add(ItemID.Ale, WorldGen.genRand.Next(1, 4));
            if (WorldGen.genRand.NextBool())
                fill.Add(ItemID.StickyGlowstick, WorldGen.genRand.Next(5, 13));
            fill.Add(ItemID.SilverCoin, WorldGen.genRand.Next(5, 30));
            if (WorldGen.genRand.NextBool(3))
                fill.Add(ModContent.ItemType<Ichthyofang>(), WorldGen.genRand.Next(1, 3));
        }

        private static void FillHoldChest(Chest chest, ref bool baitPlaced)
        {
            var fill = new ChestFiller(chest);
            // Гарантируем призывную приманку хотя бы в одном сундуке
            if (!baitPlaced)
            {
                fill.Add(ModContent.ItemType<CrabRoyalBait>(), 1);
                baitPlaced = true;
            }
            fill.Add(ItemID.SilverCoin, WorldGen.genRand.Next(20, 90));
            fill.Add(ModContent.ItemType<Ichthyofang>(), WorldGen.genRand.Next(1, 4));
            fill.Add(ItemID.Cannonball, WorldGen.genRand.Next(2, 6));
            if (WorldGen.genRand.NextBool())
                fill.Add(ItemID.StickyGlowstick, WorldGen.genRand.Next(8, 20));
        }
    }
}
