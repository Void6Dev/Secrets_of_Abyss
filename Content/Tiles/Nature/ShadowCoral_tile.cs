using Microsoft.Xna.Framework;
using Terraria.ID;

namespace SoADev.Content.Tiles.Nature
{
    // Теневой коралл: мелкая оленерогая поросль. Три варианта 1x2
    public class ShadowCoral_tile : CoralTile
    {
        protected override int Width => 1;
        protected override int Height => 2;
        protected override int CoralDrop => 1;
        protected override int StyleCount => 3;
        protected override Vector3 LightColor => new(0.22f, 0.08f, 0.34f);
        protected override Color MapColor => new(96, 54, 148);
        protected override int CoralDust => DustID.PurpleTorch;
    }
}
