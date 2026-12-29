using Microsoft.Xna.Framework;
using Terraria.ID;

namespace SoADev.Content.Tiles.Nature
{
    // Мозговой коралл: купол с извилинами, в канавках светятся полипы. Два варианта 3x2
    public class BrainCoral_tile : CoralTile
    {
        protected override int Width => 3;
        protected override int Height => 2;
        protected override int CoralDrop => 2;
        protected override int StyleCount => 2;
        protected override Vector3 LightColor => new(0.1f, 0.42f, 0.46f);
        protected override Color MapColor => new(62, 140, 140);
        protected override int CoralDust => DustID.BlueTorch;
    }
}
