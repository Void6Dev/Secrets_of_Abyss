using Terraria.GameContent.Drawing;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles.Nature
{
    // Выгоревшая просоленная пальма: растёт вперемешку с обычной, отличается только рисунком.
    // Игра берёт лист пальмы по песку под ней, один на вид песка. Поэтому второй рисунок записан
    // на росток (на нём пальма вырасти не может), а подменяет его SaltPalmVariants
    public class BleachedSaltPalm : SaltPalm
    {
        protected override string Sheet => TexturePath + "Bleached";

        public override void SetStaticDefaults() => GrowsOnTileId = new[] { ModContent.TileType<SaltPalmSapling_tile>() };

        // Вид решает столбец: ствол, крона и росток совпадают, по сети и в сохранение ничего не идёт
        internal static bool GrowsAt(int x)
        {
            uint hash = unchecked((uint)x * 73856093u);
            hash = unchecked((hash ^ (hash >> 13)) * 1274126177u);
            return ((hash ^ (hash >> 16)) & 1) == 0;
        }
    }

    public class SaltPalmVariants : ModSystem
    {
        public override void Load() => On_TileDrawing.GetPalmTreeVariant += PickVariant;

        // Номер листа — 8 + тип тайла, со знаком минус у «оазисной» кроны
        private static int PickVariant(On_TileDrawing.orig_GetPalmTreeVariant orig, TileDrawing self, int x, int y)
        {
            int style = orig(self, x, y);
            int sand = ModPalmTree.VanillaStyleCount + ModContent.TileType<Tidesand_tile>();
            if (style != sand && style != -sand || !BleachedSaltPalm.GrowsAt(x))
                return style;

            int bleached = ModPalmTree.VanillaStyleCount + ModContent.TileType<SaltPalmSapling_tile>();
            return style < 0 ? -bleached : bleached;
        }
    }
}
