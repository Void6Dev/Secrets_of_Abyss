using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Common.Systems.Fishing;
using SoADev.Common.Systems.JungleLake;
using SoADev.Content.Items.Consumables.Keys;
using SoADev.Content.Items.Materials.Fishes;
using SoADev.Content.Items.Materials.FishingDrops;
using SoADev.Content.Items.Materials.MonsterDrops;
using SoADev.Content.Items.Placeables;
using SoADev.Content.Items.Tools.FishingRods;
using SoADev.Content.Items.Weapons;
using SoADev.Content.Biomes;

namespace SoADev.Common.Players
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
        // То же для Живого провода: порт — его дом, в обычном океане и в лесу он гость
        private const int PortLiveWireDenominator = 2;
        private const int OpenWaterLiveWireDenominator = 4;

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
            // Журнал бросает сам и зону называет сам
            if (CatchOdds.Rolling || attempt.inLava || attempt.inHoney)
                return;

            if (JungleLakeWorldData.IsNear(attempt.X, attempt.Y, 0) && VillageKeyBites(attempt))
            {
                itemDrop = ModContent.ItemType<FishermanKey>();
                npcSpawn = 0;
                return;
            }

            int zone = TideZoneAt(Player, attempt.X, attempt.Y);
            // Ниже порта никто не водится, и в кровавую луну на крючок тоже никто не сядет
            if (zone > CoastalZoneMax)
                npcSpawn = 0;

            itemDrop = zone > 0
                ? ZoneCatch(zone, attempt, itemDrop)
                : OpenWaterCatch(FishingWaters.At(Player), attempt, itemDrop);
        }

        // Обычные воды: улов ванильный, но в океане и в лесу изредка клюёт Живой провод.
        // Квестовую рыбу и ящик он не перебивает. Отсюда же берёт шансы журнал (CatchOdds)
        public static int OpenWaterCatch(FishingWater water, in FishingAttempt attempt, int vanillaCatch)
        {
            if (!water.LiveWire || attempt.crate || !attempt.veryrare
                || vanillaCatch > 0 && vanillaCatch == attempt.questFish)
                return vanillaCatch;

            return Main.rand.NextBool(OpenWaterLiveWireDenominator) ? ModContent.ItemType<LiveWire>() : vanillaCatch;
        }

        // Ключ рыбака лежит в озере у его же деревни
        public static bool VillageKeyBites(in FishingAttempt attempt)
            => !attempt.crate && VillageLockSystem.KeyWanted(VillageResident.Fisherman) && Main.rand.NextBool(FishermanKeyDenominator);

        // Улов зоны вместо ванильного; своего не выпало — остаётся ванильный. Отсюда же
        // берёт шансы журнал смотрительницы (CatchOdds)
        public static int ZoneCatch(int zone, in FishingAttempt attempt, int vanillaCatch)
        {
            if (zone == 0)
                return vanillaCatch;

            if (attempt.questFish == ModContent.ItemType<LanternfishQuestFish>() && attempt.uncommon)
                return ModContent.ItemType<LanternfishQuestFish>();

            if (attempt.crate)
                return CrateForZone(zone);

            int catchType = zone switch
            {
                1 => PortCatch(attempt),
                2 => BlackForestCatch(attempt),
                3 => DeepCatch(attempt, signature: 0),
                4 => DeepCatch(attempt, signature: ModContent.ItemType<Archerfish>()),
                _ => BottomCatch(attempt),
            };
            return catchType > 0 ? catchType : vanillaCatch;
        }

        // Тёмный люминофор капает пучком, одна капля за подсечку выглядела бы издевательством
        public override void ModifyCaughtFish(Item item)
        {
            if (item.type == ModContent.ItemType<DarkLumen>())
                item.stack = Main.rand.Next(LumenStackMin, LumenStackMax);
        }

        // Зона по обмерам генерации; в водоёмах, построенных руками, границ нет,
        // поэтому там биом определяется по тайлам и считается Прибрежьем
        public static int TideZoneAt(Player player, int tileX, int tileY)
        {
            int zone = NobodysShoreWorldData.ZoneAt(tileX, tileY);
            if (zone != 0)
                return zone;

            return player.InModBiome<NobodysShoreBiome>() ? 1 : 0;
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
                return Main.rand.NextBool(PortLiveWireDenominator) ? ModContent.ItemType<LiveWire>() : ModContent.ItemType<DarkLumen>();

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
