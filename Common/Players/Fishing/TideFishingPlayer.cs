using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoA.Common.Systems;
using SoA.Common.Systems.JungleLake;
using SoA.Content.Items.Consumables.Food;
using SoA.Content.Items.Consumables.Keys;
using SoA.Content.Items.Materials.Fishes;
using SoA.Content.Items.Materials.FishingDrops;
using SoA.Content.Items.Materials.MonsterDrops;
using SoA.Content.Items.Placeables;
using SoA.Content.Items.Tools.FishingRods;
using SoA.Content.Items.Weapons;
using SoA.Content.Biomes;

namespace SoA.Common.Players
{
    // Клёв на Ничьём берегу. Улов решает зона биома, а не только сила ловли:
    // зоны 1-2 — открытая вода Прибрежья и средней глубины, зоны 3-5 — затопленные
    // пещеры за печатями, туда попадают только с прогрессом и снаряжением
    public class TideFishingPlayer : ModPlayer
    {
        // Последняя зона, которая считается «верхней» водой
        // Прибрежье — это только Затопленный порт (зона I). Прежние зоны 1-2
        // слиты в одну, поэтому граница клёва поехала с 2 на 1
        private const int CoastalZoneMax = 1;

        private const int CommonFishChanceDenominator = 3;
        private const int JunkChanceDenominator = 4;
        private const int FishermanKeyDenominator = 10;
        private const int LumenStackMin = 2;
        private const int LumenStackMax = 5;
        // Шанс, что очень редкий улов окажется легендарной вещью зоны: 1 из N
        private const int SignatureVeryRareDenominator = 4;

        // Удочки Ничьего берега (RingRod) держат рыбу, как с прочной леской, а в своём биоме ловят сильнее.
        // Оба флага сбрасываются каждый кадр, поэтому выставляем их, пока удочка в руках.
        // Прибавка — к самой силе ловли (fishingSkill): GetFishingLevel в tML получает
        // множитель, и «+4» там умножало силу впятеро
        public override void PostUpdateEquips()
        {
            if (HeldRingRod is not RingRod rod)
                return;

            Player.accFishingLine = true;
            if (Player.InModBiome<NobodysShoreBiome>())
                Player.fishingSkill += rod.BiomeFishingBonus;
        }

        public override bool? CanConsumeBait(Item bait)
        {
            if (HeldRingRod is RingRod rod && Main.rand.Next(100) < rod.BaitSaveChancePercent)
                return false;

            return null;
        }

        private RingRod HeldRingRod => Player.HeldItem.ModItem as RingRod;

        public override void CatchFish(FishingAttempt attempt, ref int itemDrop, ref int npcSpawn,
            ref AdvancedPopupRequest sonar, ref Vector2 sonarPosition)
        {
            if (attempt.inLava || attempt.inHoney)
                return;

            // Ключ рыбака лежит в озере у его же деревни
            if (JungleLakeWorldData.IsNear(attempt.X, attempt.Y, 0) && !attempt.crate
                && VillageLockSystem.KeyWanted(VillageResident.Fisherman) && Main.rand.NextBool(FishermanKeyDenominator))
            {
                itemDrop = ModContent.ItemType<FishermanKey>();
                npcSpawn = 0;
                return;
            }

            int zone = TideZoneAt(attempt.X, attempt.Y);
            if (zone == 0)
                return;

            if (attempt.questFish == ModContent.ItemType<LanternfishQuestFish>() && attempt.uncommon)
            {
                itemDrop = ModContent.ItemType<LanternfishQuestFish>();
                return;
            }

            if (attempt.crate)
            {
                itemDrop = CrateForZone(zone);
                return;
            }

            int catchType = zone switch
            {
                1 => PortCatch(attempt),
                2 => BlackForestCatch(attempt),
                3 => DeepCatch(attempt, signature: 0),
                4 => DeepCatch(attempt, signature: ModContent.ItemType<Archerfish>()),
                _ => BottomCatch(attempt),
            };
            if (catchType > 0)
                itemDrop = catchType;
        }

        // Тёмный люминофор капает пучком, одна капля за подсечку выглядела бы издевательством
        public override void ModifyCaughtFish(Item item)
        {
            if (item.type == ModContent.ItemType<DarkLumen>())
                item.stack = Main.rand.Next(LumenStackMin, LumenStackMax);
        }

        // Зона по обмерам генерации; в водоёмах, построенных руками, границ нет,
        // поэтому там биом определяется по тайлам и считается Прибрежьем
        private int TideZoneAt(int tileX, int tileY)
        {
            int zone = NobodysShoreWorldData.ZoneAt(tileX, tileY);
            if (zone != 0)
                return zone;

            return Player.InModBiome<NobodysShoreBiome>() ? 1 : 0;
        }

        // Зоны открываются печатями по ступеням мира, поэтому у каждой свой улов:
        // I — порт (с начала), II — Чёрный лес (после первой печати), III — город (хардмод),
        // IV — Разлом (после Плантеры), V — дно (после Лунного лорда).
        // В порту легендарный улов не перехватывается намеренно: ванильный океан отдаёт там
        // Reaver Shark и прочее, и для морского биома это уместнее своей мелочи
        private static int PortCatch(FishingAttempt attempt)
        {
            if (attempt.legendary)
                return 0;

            if (attempt.veryrare)
                return ModContent.ItemType<DarkLumen>();

            if (attempt.rare)
                return Main.rand.NextBool(3) ? ModContent.ItemType<GlowGuppy>() : ModContent.ItemType<PilotFish>();

            if (attempt.uncommon)
            {
                return Main.rand.Next(4) switch
                {
                    0 => ModContent.ItemType<PilotFish>(),
                    1 => ModContent.ItemType<SunkenTackle>(),
                    _ => ModContent.ItemType<GlowGuppy>(),
                };
            }

            if (!attempt.common)
                return 0;

            if (Main.rand.NextBool(CommonFishChanceDenominator))
                return ModContent.ItemType<BlubFish>();

            return Main.rand.NextBool(JunkChanceDenominator) ? ModContent.ItemType<SunkenTackle>() : 0;
        }

        private static int BlackForestCatch(FishingAttempt attempt)
        {
            if (attempt.legendary)
                return ModContent.ItemType<LiveWire>();

            if (attempt.veryrare)
                return Main.rand.NextBool(SignatureVeryRareDenominator) ? ModContent.ItemType<LiveWire>() : ModContent.ItemType<Ichthyofang>();

            if (attempt.rare)
                return Main.rand.NextBool() ? ModContent.ItemType<Potbelly>() : ModContent.ItemType<DarkLumen>();

            if (attempt.uncommon)
                return Main.rand.NextBool() ? ModContent.ItemType<Potbelly>() : ModContent.ItemType<GlowGuppy>();

            return CommonDeepCatch(attempt);
        }

        // Город и Разлом. signature — легендарный улов зоны, он же изредка попадается
        // и как очень редкий. 0 — своего нет
        private static int DeepCatch(FishingAttempt attempt, int signature)
        {
            if (signature > 0 && (attempt.legendary || attempt.veryrare && Main.rand.NextBool(SignatureVeryRareDenominator)))
                return signature;

            if (attempt.legendary || attempt.veryrare)
                return ModContent.ItemType<Ichthyofang>();

            if (attempt.rare)
                return ModContent.ItemType<AbyssGrouper>();

            if (attempt.uncommon)
            {
                return Main.rand.Next(3) switch
                {
                    0 => ModContent.ItemType<Potbelly>(),
                    1 => ModContent.ItemType<DarkLumen>(),
                    _ => ModContent.ItemType<AbyssGrouper>(),
                };
            }

            return CommonDeepCatch(attempt);
        }

        // Дно: легендарная — Пелагиевая удочка, Брызгун из Разлома заходит и сюда
        private static int BottomCatch(FishingAttempt attempt)
        {
            if (attempt.legendary)
                return ModContent.ItemType<PelagiumRod>();

            return DeepCatch(attempt, signature: ModContent.ItemType<Archerfish>());
        }

        private static int CommonDeepCatch(FishingAttempt attempt)
        {
            if (!attempt.common)
                return 0;

            return Main.rand.NextBool(CommonFishChanceDenominator)
                ? ModContent.ItemType<BlubFish>()
                : ModContent.ItemType<GlowGuppy>();
        }

        // Ящик бездны лежит за печатями и требует хардмода: до Стены Плоти в глубину не пройти
        private static int CrateForZone(int zone)
        {
            if (zone > CoastalZoneMax && Main.hardMode)
                return ModContent.ItemType<AbyssCrate>();

            return ModContent.ItemType<TideCrate>();
        }
    }
}
