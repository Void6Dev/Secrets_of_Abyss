using System;
using System.Collections.Generic;
using Terraria.ModLoader;
using Terraria.WorldBuilding;
using SoADev.Common.Systems.JungleLake;
using SoADev.Common.Systems.TideOcean;

namespace SoADev.Common.Systems
{
    // Регистрирует генпассы мода в строгом порядке. Каждый следующий работает
    // по готовому рельефу предыдущего, поэтому переставлять их нельзя:
    // лепка биома → галеон → камера с мерцанием → арка-ориентир → чистка обрезанных кораллов →
    // породы по зонам → озеро с деревней в джунглях → её дома, сундуки и ключи → эфириевый грот → череп в данже → лава в озере червя
    public class NobodysShoreWorldgen : ModSystem
    {
        public override void ModifyWorldGenTasks(List<GenPass> tasks, ref double totalWeight)
        {
            // Мерцание теперь только в камере под Ничьим берегом, ванильного Эфира нет.
            // Место под эфириевый грот выбирается, когда храм, ульи и святилища уже стоят
            AetherGrottoSitePass.Reset();
            int shimmerIndex = tasks.FindIndex(genpass => genpass.Name.Equals("Shimmer"));
            if (shimmerIndex != -1)
            {
                tasks[shimmerIndex].Disable();
                int siteIndex = Math.Max(shimmerIndex, tasks.FindLastIndex(
                    genpass => genpass.Name is "Jungle Temple" or "Hives" or "Jungle Chests"));
                tasks.Insert(siteIndex + 1, new AetherGrottoSitePass("SoADev Aether Grotto Site", 20f));
            }

            // Комната с черепом — часть данжа и строится сразу за ним
            int dungeonIndex = tasks.FindIndex(genpass => genpass.Name.Equals("Dungeon"));
            if (dungeonIndex != -1)
                tasks.Insert(dungeonIndex + 1, new SkullRoomPass("SoADev Skull Room", 20f));

            // Озеро лавового червя — сразу за ванильной Преисподней: горшки и горны лягут уже на его острова
            int underworldIndex = tasks.FindIndex(genpass => genpass.Name.Equals("Underworld"));
            if (underworldIndex != -1)
                tasks.Insert(underworldIndex + 1, new LavaLairPass("SoADev Lava Lair", 20f));

            int cleanupIndex = tasks.FindIndex(genpass => genpass.Name.Equals("Final Cleanup"));
            if (cleanupIndex == -1)
                return;

            tasks.InsertRange(cleanupIndex + 1, new GenPass[]
            {
                new TideOceanPass("SoADev Nobody's Shore Ocean", 320f),
                new SunkenShipPass("SoADev Sunken Ship", 180f, Mod),
                new ShimmerVaultPass("SoADev Shimmer Vault", 30f),
                new CoralArchPass("SoADev Coral Arch", 60f),
                new ReefCleanupPass("SoADev Reef Cleanup", 10f),
                new ZoneStonePass("SoADev Zone Stones", 40f),
                new JungleLakePass("SoADev Jungle Lake", 120f, Mod),
                new FishingVillagePass("SoADev Fishing Village", 20f),
                new AetherGrottoPass("SoADev Aether Grotto", 20f),
                new SkullPlacePass("SoADev Skull", 1f),
                new LavaLairFillPass("SoADev Lava Lair Fill", 1f),
            });
        }
    }
}
