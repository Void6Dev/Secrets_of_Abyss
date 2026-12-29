using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Enums;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles.Nature
{
    // Просоленная пальма Ничьего берега: обветренный ствол, плотная шапка крупных листьев, плоды
    // светятся ночью (SaltPalmGlow). Растёт и рубится как ванильная пальма, древесина ванильная.
    // Пляж лежит дальше 380 тайлов от края мира, поэтому там игра берёт «оазисную» крону;
    // прибрежная — тот же рисунок, уменьшенный под свой размер кадра.
    // Половина пальм — выгоревшие, см. BleachedSaltPalm. Исходник — ~/.cache/soa-art/beach/palm3.py
    public class SaltPalm : ModPalmTree
    {
        internal const string TexturePath = "SoADev/Content/Tiles/Nature/SaltPalm";
        private const int CoconutChance = 10;

        protected virtual string Sheet => TexturePath;

        public override TreePaintingSettings TreeShaderSettings => new()
        {
            UseSpecialGroups = true,
            SpecialGroupMinimalHueValue = 11f / 72f,
            SpecialGroupMaximumHueValue = 0.25f,
            SpecialGroupMinimumSaturationValue = 0.88f,
            SpecialGroupMaximumSaturationValue = 1f
        };

        public override TreeTypes CountsAsTreeType => TreeTypes.Palm;

        public override void SetStaticDefaults() => GrowsOnTileId = new[] { ModContent.TileType<Tidesand_tile>() };

        public override Asset<Texture2D> GetTexture() => ModContent.Request<Texture2D>(Sheet);

        public override Asset<Texture2D> GetTopTextures() => ModContent.Request<Texture2D>(Sheet + "_Tops");

        public override Asset<Texture2D> GetOasisTopTextures() => ModContent.Request<Texture2D>(Sheet + "_OasisTops");

        public override int DropWood() => ItemID.PalmWood;

        public override int CreateDust() => DustID.t_BorealWood;

        public override int SaplingGrowthType(ref int style)
        {
            style = 0;
            return ModContent.TileType<SaltPalmSapling_tile>();
        }

        // Кокосы ваниль отдаёт только у самого края мира, до нашего пляжа это не достаёт
        public override bool Shake(int x, int y, ref bool createLeaves)
        {
            if (!WorldGen.genRand.NextBool(CoconutChance))
                return true;

            Item.NewItem(WorldGen.GetItemSource_FromTreeShake(x, y), x * 16, y * 16, 16, 16, ItemID.Coconut);
            return false;
        }
    }
}
