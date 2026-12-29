using Microsoft.Xna.Framework;
using Terraria;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.Tiles.Nature
{
    // Пузырница: ракушка, из которой столбом идут пузыри. Встал в столб — воздух возвращается
    // (BubbleShellPlayer). Стоят по дну Чёрного леса через каждые несколько десятков тайлов: без них зал
    // не пройти, и дорога по нему сама складывается от одной к другой
    public class BubbleShell_tile : ForestPropTile
    {
        public const int Size = 2;
        private const int BubbleOneIn = 5;
        private static readonly Color BubbleColor = new(190, 235, 255);

        protected override (int Width, int Height) Tiles => (Size, Size);
        protected override Vector3 LightColor => new(0.06f, 0.14f, 0.17f);
        protected override Color MapColor => new(170, 225, 240);

        public override void EmitParticles(int i, int j, Tile tile, short tileFrameX, short tileFrameY, Color tileLight, bool visible)
        {
            if (!visible || !IsOrigin(tile) || !Main.rand.NextBool(BubbleOneIn))
                return;
            Vector2 mouth = new Vector2(i + Size * 0.5f, j + 0.6f) * 16f + new Vector2(Main.rand.NextFloat(-7f, 7f), 0f);
            SoAParticles.SpawnBubble(mouth, new Vector2(Main.rand.NextFloat(-0.3f, 0.3f), -Main.rand.NextFloat(0.8f, 1.8f)),
                Main.rand.NextFloat(3f, 8f), BubbleColor, 150);
        }
    }
}
