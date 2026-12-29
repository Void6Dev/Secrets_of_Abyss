using Microsoft.Xna.Framework;
using Terraria.ID;

namespace SoADev.Content.Tiles.Nature
{
    // Морской веер: кружевная горгония на короткой ножке. Два варианта 3x3
    public class FanCoral_tile : CoralTile
    {
        protected override int Width => 3;
        protected override int Height => 3;
        protected override int CoralDrop => 3;
        protected override int StyleCount => 2;
        protected override Vector3 LightColor => new(0.48f, 0.22f, 0.14f);
        protected override Color MapColor => new(190, 70, 80);
        protected override int CoralDust => DustID.CoralTorch;
    }
}
