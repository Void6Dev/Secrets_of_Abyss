using System.Collections.Generic;
using Terraria;
using Terraria.ModLoader;
using SoADev.Content.Biomes;

namespace SoADev.Common.Systems
{
    // Ниже Затопленного порта (зоны II–V Ничьего берега) никто не появляется сам,
    // ни свои, ни ванильные, ни из других модов. Чёрный лес заселяет ForestLife, глубже пусто. Кто заводит тварей мимо спавна
    // (стайки, колонии, рыбалка, тягуны), сверяется с NobodysShoreWorldData.BelowPort сам
    public class DeepSeaSpawns : GlobalNPC
    {
        // Игрок внизу — вокруг него тихо, и из порта сверху к нему никто не приплывёт
        public override void EditSpawnRate(Player player, ref int spawnRate, ref int maxSpawns)
        {
            if (NobodysShoreWorldData.BelowPort(player.Center))
                maxSpawns = 0;
        }

        // Игрок в порту или в пещере рядом, а место выпало внизу
        public override void EditSpawnPool(IDictionary<int, float> pool, NPCSpawnInfo spawnInfo)
        {
            if (NobodysShoreWorldData.BelowPort(spawnInfo.SpawnTileX, spawnInfo.SpawnTileY))
                pool.Clear();
        }
    }
}
