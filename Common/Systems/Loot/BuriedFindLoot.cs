using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;
using SoADev.Content.Items.Accessories;
using SoADev.Content.Items.Consumables.Potions;
using SoADev.Content.Items.Materials.FishingDrops;
using SoADev.Content.Items.Placeables;
using SoADev.Content.Items.Weapons;

namespace SoADev.Common.Systems.Loot
{
    // Что лежит под песком. Из каждой ямы — одна вещь: уникальная, деталь мобильника, редкость или добыча.
    // Детали — только те, которых у игрока ещё нет ни в сумке, ни в копилках (собранные приборы
    // считаются); собрал все — вместо детали добыча.
    // Первый мушкетон — гарантированно в 4-й, 5-й или 6-й яме игрока, в любом песке (BuriedFindPlayer);
    // раньше он не попадается, после — выпадает по обычным шансам
    // Редкости и добыча — таблицы с весами: общая часть плюс своя у пустыни, оазиса и пляжа
    public static class BuriedFindLoot
    {
        private const float HomeUniqueChance = 0.1f;    // кольцо в пустыне и у оазиса, мушкетон на пляже
        private const float StrayUniqueChance = 0.03f;  // и наоборот
        private const float PhonePartChance = 0.1f;
        private const float RareChance = 0.15f;
        private const float PopSpeed = 5f;
        private const int GunFirstHole = 4;
        public const int GunLastHole = 6;

        private static readonly (int Type, Func<Player, bool> Has)[] PhoneParts =
        [
            (ItemID.Compass, p => p.accCompass > 0),
            (ItemID.DepthMeter, p => p.accDepthMeter > 0),
            (ItemID.FishermansGuide, p => p.accFishFinder),
            (ItemID.WeatherRadio, p => p.accWeatherRadio),
            (ItemID.Sextant, p => p.accCalendar),
            (ItemID.Radar, p => p.accThirdEye),
            (ItemID.TallyCounter, p => p.accJarOfSouls),
            (ItemID.LifeformAnalyzer, p => p.accCritterGuide),
            (ItemID.Stopwatch, p => p.accStopwatch),
            (ItemID.MetalDetector, p => p.accOreFinder),
            (ItemID.DPSMeter, p => p.accDreamCatcher),
        ];

        // waitingHole — номер ямы, пока игрок ждёт первый мушкетон, иначе 0. Возвращает, он ли это был
        public static bool Drop(Player player, BuriedFind find, int waitingHole)
        {
            (int type, int stack) = Roll(player, find.Ground, waitingHole);
            bool gun = type == ModContent.ItemType<PirateBlunderbuss>();
            Vector2 at = find.Surface - new Vector2(0f, 12f);
            int index = Item.NewItem(new EntitySource_Misc("SoA_BuriedFind"), at, type, stack, prefixGiven: -1);
            if (index >= Main.maxItems)
                return false;
            Main.item[index].velocity = new Vector2(Main.rand.NextFloat(-1f, 1f), -PopSpeed);
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.SyncItem, number: index);
            return gun;
        }

        // 1/3, 1/2, 1 — все три ямы равновероятны
        private static bool IsGunHole(int hole)
            => hole >= GunFirstHole && Main.rand.NextBool(Math.Max(1, GunLastHole - hole + 1));

        public static (int Type, int Stack) Roll(Player player, BuriedGround ground, int waitingHole)
        {
            int ring = ModContent.ItemType<WeddingRing>();
            int gun = ModContent.ItemType<PirateBlunderbuss>();
            if (IsGunHole(waitingHole))
                return (gun, 1);
            (int home, int stray) = ground == BuriedGround.Beach ? (gun, ring) : (ring, gun);

            float roll = Main.rand.NextFloat();
            if ((roll -= HomeUniqueChance) < 0f)
                return Unique(home);
            if ((roll -= StrayUniqueChance) < 0f)
                return Unique(stray);
            if ((roll -= PhonePartChance) < 0f)
                return TryPickPhonePart(player, out int part) ? (part, 1) : RollTreasure(ground);
            if ((roll -= RareChance) < 0f)
                return RollRare(ground);
            return RollTreasure(ground);

            // Мушкетон раньше своей ямы не выпадает
            (int, int) Unique(int type) => type == gun && waitingHole > 0 ? RollTreasure(ground) : (type, 1);
        }

        private static bool TryPickPhonePart(Player player, out int type)
        {
            // На сервере ваниль эти флаги не считает
            player.RefreshInfoAccs();
            var missing = new List<int>();
            int watch = WorldGen.SavedOreTiers.Gold == TileID.Platinum ? ItemID.PlatinumWatch : ItemID.GoldWatch;
            if (player.accWatch < 3 && !IsStored(player, watch))
                missing.Add(watch);
            foreach ((int part, Func<Player, bool> has) in PhoneParts)
            {
                if (!has(player) && !IsStored(player, part))
                    missing.Add(part);
            }
            type = missing.Count > 0 ? Main.rand.Next(missing) : ItemID.None;
            return missing.Count > 0;
        }

        private static bool IsStored(Player player, int type)
        {
            foreach (Chest bank in new[] { player.bank, player.bank2, player.bank3, player.bank4 })
            {
                foreach (Item item in bank.item)
                {
                    if (!item.IsAir && item.type == type)
                        return true;
                }
            }
            return false;
        }

        // Аксессуары, оружие и редкие вещи: всегда одна штука
        private static (int, int) RollRare(BuriedGround ground)
        {
            var table = new WeightedRandom<(int, int)>(Main.rand);
            void Add(int type, double weight) => table.Add((type, 1), weight);

            Add(ItemID.MagicMirror, 6);
            Add(ItemID.LuckyHorseshoe, 6);
            Add(ItemID.TreasureMagnet, 6);
            Add(ItemID.BandofRegeneration, 6);
            if (Main.hardMode)
            {
                Add(ItemID.GoldRing, 3);
                Add(ItemID.CrossNecklace, 3);
                Add(ItemID.PhilosophersStone, 3);
            }

            switch (ground)
            {
                case BuriedGround.Desert:
                    Add(ItemID.SandstorminaBottle, 8);
                    Add(ItemID.FlyingCarpet, 8);
                    Add(ItemID.AncientChisel, 10);
                    Add(ItemID.SandBoots, 10);
                    Add(ItemID.ThunderSpear, 8);
                    Add(ItemID.ThunderStaff, 8);
                    Add(ItemID.MysticCoilSnake, 8);
                    Add(ItemID.CatBast, 8);
                    Add(ItemID.AntlionClaw, 8);
                    Add(ItemID.DesertMinecart, 6);
                    if (Main.hardMode)
                    {
                        Add(ItemID.DjinnsCurse, 6);
                        Add(ItemID.DjinnLamp, 6);
                    }
                    break;
                case BuriedGround.Oasis:
                    Add(ItemID.MagicConch, 10);
                    Add(ItemID.SandBoots, 8);
                    Add(ItemID.WaterWalkingBoots, 10);
                    Add(ItemID.Flipper, 8);
                    Add(ItemID.FrogLeg, 8);
                    Add(ItemID.HighTestFishingLine, 8);
                    Add(ItemID.AnglerEarring, 8);
                    Add(ItemID.TackleBox, 8);
                    Add(ItemID.SandstorminaBottle, 4);
                    Add(ItemID.FlyingCarpet, 4);
                    break;
                default:
                    Add(ItemID.Trident, 10);
                    Add(ItemID.BreathingReed, 8);
                    Add(ItemID.Flipper, 10);
                    Add(ItemID.WaterWalkingBoots, 8);
                    Add(ItemID.FloatingTube, 8);
                    Add(ItemID.DivingHelmet, 8);
                    Add(ItemID.SharkToothNecklace, 6);
                    Add(ItemID.MagicConch, 6);
                    if (Main.hardMode)
                    {
                        Add(ItemID.Cutlass, 8);
                        Add(ItemID.PirateMap, 8);
                        Add(ItemID.DiscountCard, 2);
                        Add(ItemID.LuckyCoin, 1);
                    }
                    break;
            }
            return table.Get();
        }

        // Обычная добыча: золото, камни, припасы и всякая всячина
        private static (int, int) RollTreasure(BuriedGround ground)
        {
            var table = new WeightedRandom<(int, int)>(Main.rand);
            void Add(int type, double weight, int min = 1, int max = 1)
                => table.Add((type, Main.rand.Next(min, max + 1)), weight);

            bool platinum = WorldGen.SavedOreTiers.Gold == TileID.Platinum;
            Add(platinum ? ItemID.PlatinumBar : ItemID.GoldBar, 14, 6, 12);
            Add(ItemID.GoldCoin, 14, 1, 3);
            Add(platinum ? ItemID.PlatinumCrown : ItemID.GoldCrown, 5);
            Add(ItemID.GoldenKey, 5);
            Add(ItemID.AncientGoldHelmet, 2);
            Add(ItemID.LifeCrystal, 3);
            Add(ItemID.GoldenCrate, 3);
            Add(ItemID.GoldChest, 3);
            Add(ItemID.Geode, 4, 1, 3);
            Add(ItemID.Amethyst, 2, 5, 10);
            Add(ItemID.Topaz, 2, 5, 10);
            Add(ItemID.Sapphire, 2, 4, 8);
            Add(ItemID.Emerald, 2, 4, 8);
            Add(ItemID.Ruby, 2, 3, 6);
            Add(ItemID.Diamond, 2, 3, 6);
            Add(ItemID.HealingPotion, 4, 3, 7);
            Add(ItemID.SpelunkerPotion, 3, 1, 3);
            Add(ItemID.TreasureMap, 2);
            Add(ItemID.Dynamite, 3, 2, 5);
            // Хлам: без него находка — не находка
            Add(ItemID.TinCan, 2);
            Add(ItemID.OldShoe, 2);

            switch (ground)
            {
                case BuriedGround.Desert:
                    Add(ItemID.FossilOre, 8, 4, 10);
                    Add(ItemID.Amber, 7, 3, 7);
                    Add(ItemID.ScarabBomb, 6, 5, 12);
                    Add(ItemID.AntlionMandible, 5, 2, 5);
                    Add(ItemID.PharaohsMask, 4);
                    Add(ItemID.PharaohsRobe, 4);
                    Add(ItemID.OasisCrate, 5);
                    if (Main.hardMode)
                    {
                        Add(ItemID.AncientCloth, 5, 2, 4);
                        Add(ItemID.LightShard, 4);
                        Add(ItemID.DarkShard, 4);
                        Add(ItemID.AncientBattleArmorMaterial, 3);
                    }
                    break;
                case BuriedGround.Oasis:
                    Add(ItemID.OasisCrate, 10, 1, 2);
                    Add(ItemID.Waterleaf, 5, 3, 7);
                    Add(ItemID.Amber, 5, 3, 7);
                    Add(ItemID.JourneymanBait, 5, 3, 6);
                    Add(ItemID.MasterBait, 3, 2, 4);
                    Add(ItemID.FishingPotion, 4, 1, 3);
                    Add(ItemID.CratePotion, 4, 1, 3);
                    Add(ItemID.SonarPotion, 4, 1, 3);
                    Add(ItemID.GillsPotion, 4, 1, 3);
                    if (Main.hardMode)
                        Add(ItemID.OasisCrateHard, 6);
                    break;
                default:
                    Add(ItemID.WhitePearl, 6);
                    Add(ItemID.BlackPearl, 3);
                    Add(ItemID.PinkPearl, 1);
                    Add(ItemID.JunoniaShell, 3);
                    Add(ItemID.LightningWhelkShell, 3, 1, 3);
                    Add(ItemID.TulipShell, 3, 1, 3);
                    Add(ItemID.SharkFin, 3, 1, 3);
                    Add(ItemID.OceanCrate, 6);
                    Add(ItemID.ShipsWheel, 2);
                    Add(ItemID.ShipInABottle, 2);
                    Add(ItemID.SailorHat, 2);
                    Add(ItemID.EyePatch, 2);
                    Add(ModContent.ItemType<WineCask>(), 3);
                    Add(ModContent.ItemType<SunkenTackle>(), 4, 3, 6);
                    Add(ModContent.ItemType<DeepBreathingTechniquePotion>(), 4, 1, 3);
                    Add(ModContent.ItemType<GripPotion>(), 4, 1, 3);
                    if (Main.hardMode)
                    {
                        Add(ItemID.OceanCrateHard, 6);
                        Add(ItemID.Cannonball, 3, 15, 30);
                    }
                    break;
            }
            return table.Get();
        }
    }
}
