using Microsoft.Xna.Framework;
using Terraria.ID;

namespace SoADev.Content.Tiles.Nature
{
    // Трубчатый коралл: пучок розовых труб со светлыми ободками. Два варианта 2x3
    public class PipeCoral_tile : CoralTile
    {
        protected override int Width => 2;
        protected override int Height => 3;
        protected override int CoralDrop => 2;
        protected override int StyleCount => 2;
        protected override Vector3 LightColor => new(0.46f, 0.16f, 0.32f);
        protected override Color MapColor => new(190, 62, 140);
        protected override int CoralDust => DustID.PinkTorch;
    }
}
