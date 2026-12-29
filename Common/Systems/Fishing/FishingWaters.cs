using System;
using System.Collections.Generic;
using System.Linq;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Common.Systems.JungleLake;
using SoADev.Content.Biomes;

namespace SoADev.Common.Systems.Fishing
{
    // Слой мира в пределах одних вод: на поверхности и в пещерах клюёт разное.
    // Ice — ледяные пещеры, заражённые порчей, багрянцем или освящением: чешуйчатый трюфель.
    // Sky, Lava, Honey — только у биомов других модов: у своих вод на это отдельные страницы
    public enum WaterDepth : byte
    {
        Surface,
        Cavern,
        Ice,
        Sky,
        Lava,
        Honey,
    }

    // Воды для журнала смотрительницы. Place ставит рыбака в эти воды — включает ему те же
    // флаги зон, по которым улов выбирает ванилла. Zone — зона Ничьего берега, 0 — не он.
    // Icon — значок биома из бестиария: кадр Icon_Tags_Shadow или ShoreIcon — значок Ничьего берега.
    // У мёда и лавы своих нет: у них подземные джунгли, где ульи, и ад.
    // Open — открыты ли воды сейчас; закрытые стоят в книге под замком. OpensAt — ступень мира,
    // раньше которой туда не попасть: улов закрытых вод считается с неё.
    // Biome — биом другого мода (ModdedWaters)
    public sealed record FishingWater(string Key, int Icon)
    {
        public const int ShoreIcon = -1;
        public const int NoIcon = -2;

        public int Zone { get; init; }
        public bool Shore { get; init; }
        public bool VillageLake { get; init; }
        public bool Lava { get; init; }
        public bool Honey { get; init; }
        public bool Ocean { get; init; }
        public bool Sky { get; init; }
        public bool LiveWire { get; init; }     // клюёт угорь — Живой провод (TideFishingPlayer.OpenWaterCatch)
        public WaterDepth[] Depths { get; init; } = [WaterDepth.Surface];
        public Action<Player> Place { get; init; } = _ => { };
        public Func<bool> Open { get; init; } = () => true;
        public WorldStage OpensAt { get; init; } = WorldStage.Now;
        public ModBiome Biome { get; init; }

        public string Name => Biome?.DisplayName.Value
            ?? Terraria.Localization.Language.GetTextValue($"Mods.SoADev.Logbook.Waters.{Key}");

        public bool LavaAt(WaterDepth depth) => Lava || depth == WaterDepth.Lava;
        public bool HoneyAt(WaterDepth depth) => Honey || depth == WaterDepth.Honey;

        // Слой высоты в счёте ваниллы: 0 — небо, 1 — поверхность, 2 — подземелье, 3 — пещеры, 4 — ад
        public int HeightLevel(WaterDepth depth)
        {
            if (Sky || depth == WaterDepth.Sky)
                return 0;
            if (LavaAt(depth))
                return 4;
            if (Zone > 1 && NobodysShoreWorldData.HasBounds)
                return FishingWaters.HeightAt(NobodysShoreWorldData.ZoneBottomY[Zone - 1]);
            return depth == WaterDepth.Surface && Zone <= 1 ? 1 : 3;
        }
    }

    public static class FishingWaters
    {
        private const int OceanEdgeTiles = 380;   // ближе к краю мира ванилла считает воду океаном
        private static readonly WaterDepth[] Layers = [WaterDepth.Surface, WaterDepth.Cavern];
        private static readonly WaterDepth[] LayersAndIce = [WaterDepth.Surface, WaterDepth.Cavern, WaterDepth.Ice];
        private static readonly WaterDepth[] CavernOnly = [WaterDepth.Cavern];

        public static readonly FishingWater[] All =
        [
            ShoreZone("Port", 1),
            ShoreZone("BlackForest", 2),
            ShoreZone("City", 3),
            ShoreZone("Rift", 4),
            ShoreZone("Bottom", 5),
            new("VillageLake", 22)
            {
                Shore = true, VillageLake = true, Place = p => p.ZoneJungle = true, Open = () => JungleLakeWorldData.Exists
            },

            new("Forest", 0) { LiveWire = true },
            new("Caverns", 2) { Depths = CavernOnly },
            new("Sky", 26) { Sky = true },
            new("Ocean", 28) { Ocean = true, LiveWire = true, Place = p => p.ZoneBeach = true },
            new("Jungle", 22) { Depths = Layers, Place = p => p.ZoneJungle = true },
            new("Snow", 5) { Depths = Layers, Place = p => p.ZoneSnow = true },
            new("Desert", 3) { Depths = Layers, Place = p => p.ZoneDesert = true },
            // Чужое для мира зло в хардмоде можно посеять: семена продаёт Дриада на кладбище
            new("Corruption", 7)
            {
                Depths = LayersAndIce, Place = p => p.ZoneCorrupt = true, Open = () => !WorldGen.crimson || Main.drunkWorld || Main.hardMode
            },
            new("Crimson", 12)
            {
                Depths = LayersAndIce, Place = p => p.ZoneCrimson = true, Open = () => WorldGen.crimson || Main.drunkWorld || Main.hardMode
            },
            new("Hallow", 17)
            {
                Depths = LayersAndIce, Place = p => p.ZoneHallow = true, Open = () => Main.hardMode, OpensAt = WorldStage.Hardmode
            },
            new("Dungeon", 32)
            {
                Depths = CavernOnly, Place = p => p.ZoneDungeon = true, Open = () => NPC.downedBoss3, OpensAt = WorldStage.Skeletron
            },
            new("Mushroom", 25) { Depths = CavernOnly, Place = p => p.ZoneGlowshroom = true },
            new("Honey", 23) { Honey = true, Depths = CavernOnly },
            new("Lava", 33) { Lava = true, Depths = CavernOnly },
        ];

        // Порт открыт с начала, дальше каждую зону держит печать над ней
        private static FishingWater ShoreZone(string key, int zone) => new(key, FishingWater.ShoreIcon)
        {
            Zone = zone,
            Shore = true,
            Ocean = zone == 1,
            Place = p => p.ZoneBeach = zone == 1,
            Open = () => NobodysShoreWorldData.HasBounds && (zone == 1 || TideSealSystem.IsOpened(zone - 1)),
            // Печать города ломается в хардмоде, Разлома — после Плантеры, дна — после Лунного лорда
            OpensAt = zone switch { <= 2 => WorldStage.Now, 3 => WorldStage.Hardmode, _ => WorldStage.MoonLord },
        };

        public static FishingWater Find(string key) => Array.Find(All, water => water.Key == key);

        // Свои воды и биомы других модов, которые уже нашлись
        public static IEnumerable<FishingWater> Known => All.Concat(ModdedWaters.Found);

        // В каких водах стоит игрок. Порядок — как у ваниллы: кто раньше, того и улов
        public static FishingWater At(Player player)
        {
            (int tileX, int tileY) = player.Center.ToTileCoordinates();
            int zone = TideFishingPlayer.TideZoneAt(player, tileX, tileY);
            if (zone > 0)
                return Array.Find(All, water => water.Zone == zone);
            if (JungleLakeWorldData.IsNear(tileX, tileY, 0))
                return Find("VillageLake");
            if (ModdedWaters.At(player) is { } modded)
                return modded;

            int height = HeightAt(tileY);
            bool edge = tileX < OceanEdgeTiles || tileX > Main.maxTilesX - OceanEdgeTiles;
            return Find(player switch
            {
                { ZoneDungeon: true } when NPC.downedBoss3 => "Dungeon",
                { ZoneCorrupt: true } => "Corruption",
                { ZoneCrimson: true } => "Crimson",
                { ZoneHallow: true } => "Hallow",
                { ZoneGlowshroom: true } => "Mushroom",
                { ZoneSnow: true } => "Snow",
                { ZoneJungle: true } => "Jungle",
                _ when edge && height <= 1 => "Ocean",
                { ZoneDesert: true } => "Desert",
                _ => height switch { 0 => "Sky", 1 => "Forest", _ => "Caverns" },
            });
        }

        public static int HeightAt(int tileY)
        {
            if (tileY < Main.worldSurface * 0.5)
                return 0;
            if (tileY < Main.worldSurface)
                return 1;
            if (tileY < Main.rockLayer)
                return 2;
            return tileY < Main.maxTilesY - 300 ? 3 : 4;
        }
    }
}
