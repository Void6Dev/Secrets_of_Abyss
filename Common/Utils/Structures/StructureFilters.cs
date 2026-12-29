using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Utils
{
    // Что выкинуть из постройки при экспорте
    [Flags]
    public enum StructureFilter
    {
        None = 0,
        SkipWalls = 1,
        SkipLiquids = 2,
        SkipGrass = 4,
        SkipCobwebs = 8,
        SkipVines = 16,
        SkipLightSources = 32
    }

    // Категории тайлов для галочек «игнорируемые тайлы» в диалоге сохранения.
    // Категории считаются по ванильным наборам, а не по спискам ID, поэтому
    // модовые тайлы попадают в них автоматически.
    public static class StructureFilters
    {
        public static bool Skips(int tileType, StructureFilter filters)
        {
            if (Has(filters, StructureFilter.SkipCobwebs) && tileType == TileID.Cobweb)
                return true;
            if (Has(filters, StructureFilter.SkipVines) && IsVine(tileType))
                return true;
            if (Has(filters, StructureFilter.SkipGrass) && IsGrassOrPlant(tileType))
                return true;
            if (Has(filters, StructureFilter.SkipLightSources) && Main.tileLighted[tileType])
                return true;
            return false;
        }

        private static bool Has(StructureFilter filters, StructureFilter flag) => (filters & flag) != 0;

        private static bool IsVine(int tileType) => TileID.Sets.IsVine[tileType];

        // Трава — это и сами блоки травы, и всё срезаемое, кроме лиан и паутины:
        // у тех свои галочки. Флора Ничьего берега оружием не срезается, но тоже сюда
        private static bool IsGrassOrPlant(int tileType)
            => TileID.Sets.Conversion.Grass[tileType]
            || ModContent.GetModTile(tileType) is CoralTile or Tidekelp_tile
            || (Main.tileCut[tileType] && !IsVine(tileType) && tileType != TileID.Cobweb);
    }
}
