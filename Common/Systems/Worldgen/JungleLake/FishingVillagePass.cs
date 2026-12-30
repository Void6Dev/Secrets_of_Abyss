using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.Tile_Entities;
using Terraria.ID;
using Terraria.IO;
using Terraria.ModLoader;
using Terraria.WorldBuilding;
using SoADev.Common.Utils;
using SoADev.Content.Items.Consumables.Keys;
using SoADev.Content.Items.Materials.FishingDrops;
using SoADev.Content.Items.Materials.MonsterDrops;
using SoADev.Content.Items.Placeables;
using SoADev.Content.Items.Weapons;

namespace SoADev.Common.Systems.JungleLake
{
    // Дома рыбацкой деревни на озере в джунглях: море деревню погубило, и жить у него больше некому.
    // Сама деревня уже стоит — её целиком ставит JungleLakePass. Здесь то, чего файл постройки
    // не хранит: сундуки с добычей, манекен, закрытые двери, хозяева домов и ключи.
    //
    // Домом считается зона зрения, нарисованная в постройке: одна связная зона — один дом
    public class FishingVillagePass : GenPass
    {
        private const int WaterChestStyle = 17;

        // Area — вместе со стенами, крышей и полом; Chest — первый сундук, -1 — сундука нет
        private readonly record struct Hut(Rectangle Area, int Chest);

        public FishingVillagePass(string name, float loadWeight) : base(name, loadWeight)
        {
        }

        protected override void ApplyPass(GenerationProgress progress, GameConfiguration configuration)
        {
            progress.Message = Terraria.Localization.Language.GetTextValue("Mods.SoADev.WorldGen.Village");

            Rectangle village = JungleLakePass.VillageArea;
            if (village.IsEmpty)
            {
                SoALog.Info("Village", "озера в джунглях нет, деревню ставить некуда");
                return;
            }

            CloseDoors(village);
            PlaceMannequins(village);

            int chestsPlaced = 0;
            var huts = new List<Hut>();
            foreach (Rectangle area in FindHouses(village))
                huts.Add(new Hut(area, FillHouse(area, ref chestsPlaced)));

            int locked = LockHouses(huts);
            SoALog.Info("Village", $"деревня: {village}, сундуков={chestsPlaced}, домов={huts.Count}, заперто={locked}");
        }

        // Постройку сохраняют с дверями в том виде, в каком их оставил автор, а распахнутую дверь
        // запертого дома замок не удержит
        private static void CloseDoors(Rectangle village)
        {
            for (int x = village.Left; x < village.Right; x++)
            {
                for (int y = village.Top; y < village.Bottom; y++)
                {
                    if (Main.tile[x, y].HasTile && TileLoader.CloseDoorID(Main.tile[x, y]) >= 0)
                        WorldGen.CloseDoor(x, y, true);
                }
            }
        }

        // Без сущности манекен стоит, но одеть его нельзя
        private static void PlaceMannequins(Rectangle village)
        {
            for (int x = village.Left; x < village.Right; x++)
            {
                for (int y = village.Top; y < village.Bottom; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.HasTile && tile.TileType == TileID.DisplayDoll && tile.TileFrameX % 36 == 0
                        && tile.TileFrameY == 0 && TEDisplayDoll.Find(x, y) == -1)
                        TEDisplayDoll.Place(x, y);
                }
            }
        }

        // Слева направо. Зона закрашивает нутро дома, поэтому берём на клетку шире: стены, крыша и пол
        private static List<Rectangle> FindHouses(Rectangle village)
        {
            var houses = new List<Rectangle>();
            var seen = new HashSet<Point>();
            var queue = new Queue<Point>();
            for (int x = village.Left; x < village.Right; x++)
            {
                for (int y = village.Top; y < village.Bottom; y++)
                {
                    if (!SightZoneSystem.Contains(x, y) || !seen.Add(new Point(x, y)))
                        continue;

                    Point min = new(x, y), max = new(x, y);
                    queue.Enqueue(new Point(x, y));
                    while (queue.Count > 0)
                    {
                        Point cell = queue.Dequeue();
                        min = new Point(Math.Min(min.X, cell.X), Math.Min(min.Y, cell.Y));
                        max = new Point(Math.Max(max.X, cell.X), Math.Max(max.Y, cell.Y));
                        foreach (Point next in new[] { new Point(cell.X + 1, cell.Y), new Point(cell.X - 1, cell.Y),
                            new Point(cell.X, cell.Y + 1), new Point(cell.X, cell.Y - 1) })
                        {
                            if (village.Contains(next) && SightZoneSystem.Contains(next.X, next.Y) && seen.Add(next))
                                queue.Enqueue(next);
                        }
                    }
                    houses.Add(new Rectangle(min.X - 1, min.Y - 1, max.X - min.X + 3, max.Y - min.Y + 3));
                }
            }
            return houses;
        }

        // Раздаёт дома хозяевам и прячет ключи. Один дом остаётся открытым (если он не единственный):
        // деревня должна что-то давать сразу. Запираются только дома с дверью и сундуком —
        // без двери ключ не к чему приложить
        private static int LockHouses(List<Hut> huts)
        {
            var free = new List<Hut>();
            foreach (Hut hut in huts)
            {
                if (hut.Chest >= 0 && HasDoor(hut.Area))
                    free.Add(hut);
            }
            // Крайний левый: его сундук первый и несёт удочку, а в полу лаз из озера — запирать его бессмысленно
            if (free.Count > 1)
                free.RemoveAt(0);

            int locked = 0;
            void Settle(VillageResident owner, Hut hut)
            {
                free.Remove(hut);
                VillageLockSystem.Register(owner, hut.Area);
                AddLockedLoot(hut.Chest, owner);
                locked++;
            }

            // Староста живёт на дереве, выше всех. Единственным запертым его дом не бывает — ключ у мини-босса
            if (free.Count > 1)
            {
                Hut highest = free[0];
                foreach (Hut hut in free)
                {
                    if (hut.Area.Top < highest.Area.Top)
                        highest = hut;
                }
                Settle(VillageResident.Elder, highest);
            }

            // Остальных домов меньше, чем хозяев, поэтому набор у каждого мира свой
            var owners = new List<VillageResident> { VillageResident.Netmaker, VillageResident.Fisherman, VillageResident.Diver };
            for (int i = owners.Count - 1; i > 0; i--)
            {
                int j = WorldGen.genRand.Next(i + 1);
                (owners[i], owners[j]) = (owners[j], owners[i]);
            }

            foreach (VillageResident owner in owners)
            {
                if (free.Count == 0)
                    break;
                if (owner == VillageResident.Diver && !PlaceSpringChest())
                    continue;

                Settle(owner, free[WorldGen.genRand.Next(free.Count)]);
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

        // Регистрирует сундуки дома и возвращает первый или -1. Комод тоже хранилище, но добычи в нём нет
        private static int FillHouse(Rectangle area, ref int chestsPlaced)
        {
            int first = -1;
            for (int x = area.Left; x < area.Right; x++)
            {
                for (int y = area.Top; y < area.Bottom; y++)
                {
                    Tile tile = Main.tile[x, y];
                    // Не tileContainer: под ним ходит и манекен, и удочка досталась бы ему
                    bool dresser = tile.HasTile && TileID.Sets.BasicDresser[tile.TileType];
                    if (!dresser && (!tile.HasTile || !TileID.Sets.BasicChest[tile.TileType]))
                        continue;

                    if (tile.TileFrameX % (dresser ? 54 : 36) != 0 || tile.TileFrameY % 36 != 0)
                        continue;

                    int index = Chest.FindChest(x, y);
                    if (index == -1)
                        index = Chest.CreateChest(x, y);
                    if (index < 0 || dresser)
                        continue;

                    FillVillageChest(Main.chest[index], chestsPlaced);
                    chestsPlaced++;
                    if (first < 0)
                        first = index;
                }
            }
            return first;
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
    }
}
