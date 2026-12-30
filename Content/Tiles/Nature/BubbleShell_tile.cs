using Microsoft.Xna.Framework;
using Terraria;
using SoADev.Common.Systems.BlackForest;

namespace SoADev.Content.Tiles.Nature
{
    // Пузырница: раковина горлом вверх, из которой один за другим выходят большие пузыри воздуха (AirBubbles).
    // Лист: горло закрыто, раздулось, выпускает пузырь — кадр выбирает AnimateIndividualTile
    public class BubbleShell_tile : ForestPropTile
    {
        public const int Size = 2;
        private const int MouthFrames = 3;

        protected override (int Width, int Height) Tiles => (Size, Size);
        protected override Vector3 LightColor => new(0.06f, 0.14f, 0.17f);
        protected override Color MapColor => new(170, 225, 240);

        public override void NearbyEffects(int i, int j, bool closer)
        {
            if (!Main.dedServ && IsOrigin(Main.tile[i, j]))
                AirBubbles.Touch(new Point(i, j));
        }

        public override void AnimateIndividualTile(int type, int i, int j, ref int frameXOffset, ref int frameYOffset)
        {
            Tile tile = Main.tile[i, j];
            Point origin = new(i - tile.TileFrameX / 18, j - tile.TileFrameY / 18);
            float progress = AirBubbles.BlowProgress(origin);
            frameXOffset = progress <= 0f ? 0 : (progress < 0.5f ? 1 : MouthFrames - 1) * Size * 18;
        }
    }
}
