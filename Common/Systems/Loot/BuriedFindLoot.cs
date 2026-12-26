using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;
using SoA.Content.Items.Accessories;
using SoA.Content.Items.Weapons;

namespace SoA.Common.Systems.Loot
{
    // Что лежит под песком. Из каждой ямы — одна вещь: уникальная, деталь мобильника или золото.
    // Детали — только те, которых у игрока ещё нет ни в сумке, ни в копилках (собранные приборы
    // считаются); собрал все — вместо детали золото
    public static class BuriedFindLoot
    {
        private const float HomeUniqueChance = 0.1f;    // кольцо в пустыне и у оазиса, мушкетон на пляже
        private const float StrayUniqueChance = 0.03f;  // и наоборот
        private const float PhonePartChance = 0.1f;
        private const float PopSpeed = 5f;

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

        public static void Drop(Player player, BuriedFind find)
        {
            (int type, int stack) = Roll(player, find.Ground);
            Vector2 at = find.Surface - new Vector2(0f, 12f);
            int index = Item.NewItem(new EntitySource_Misc("SoA_BuriedFind"), at, type, stack);
            if (index >= Main.maxItems)
                return;
            Main.item[index].velocity = new Vector2(Main.rand.NextFloat(-1f, 1f), -PopSpeed);
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.SyncItem, number: index);
        }

        public static (int Type, int Stack) Roll(Player player, BuriedGround ground)
        {
            int ring = ModContent.ItemType<WeddingRing>();
            int gun = ModContent.ItemType<PirateBlunderbuss>();
            (int home, int stray) = ground == BuriedGround.Beach ? (gun, ring) : (ring, gun);

            float roll = Main.rand.NextFloat();
            if (roll < HomeUniqueChance)
                return (home, 1);
            if (roll < HomeUniqueChance + StrayUniqueChance)
                return (stray, 1);
            if (roll < HomeUniqueChance + StrayUniqueChance + PhonePartChance && TryPickPhonePart(player, out int part))
                return (part, 1);
            return RollGold();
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

        private static (int, int) RollGold()
        {
            bool platinum = WorldGen.SavedOreTiers.Gold == TileID.Platinum;
            var gold = new WeightedRandom<(int, int)>(Main.rand);
            gold.Add((platinum ? ItemID.PlatinumBar : ItemID.GoldBar, Main.rand.Next(6, 13)), 40);
            gold.Add((ItemID.GoldCoin, Main.rand.Next(1, 4)), 30);
            gold.Add((platinum ? ItemID.PlatinumCrown : ItemID.GoldCrown, 1), 12);
            gold.Add((ItemID.GoldenKey, 1), 10);
            gold.Add((ItemID.AncientGoldHelmet, 1), 5);
            if (Main.hardMode)
                gold.Add((ItemID.GoldRing, 1), 3);
            return gold.Get();
        }
    }
}
