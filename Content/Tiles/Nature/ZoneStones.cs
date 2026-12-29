using System;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles.Nature
{
    // Какая порода лежит в какой зоне Ничьего берега. Всё, что спрашивает «это камень моря?»
    // (счётчик биома, опоры кораллов и ракушек, пыль), спрашивает здесь, а не про один Tidestone
    public static class ZoneStones
    {
        private static int[] _all;

        // Зоны I–V сверху вниз. Типы известны только после загрузки контента
        public static int[] All => _all ??=
        [
            ModContent.TileType<Tidestone_tile>(),
            ModContent.TileType<Rootstone_tile>(),
            ModContent.TileType<Shellstone_tile>(),
            ModContent.TileType<RiftSlate_tile>(),
            ModContent.TileType<AbyssStone_tile>()
        ];

        // zone 1..5
        public static ushort Of(int zone) => (ushort)All[zone - 1];

        public static bool Contains(int type) => Array.IndexOf(All, type) >= 0;
    }
}
