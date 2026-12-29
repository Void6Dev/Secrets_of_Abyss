using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Common.Systems.BlackForest
{
    // Из-под края целого колокола сочатся пузыри: по ним издали видно, что внутри есть воздух
    public class BellBubbles : ModSystem
    {
        private const int BubbleOneIn = 7;
        private const float SeenPx = 90f * 16f;
        private static readonly Color BubbleColor = new(150, 190, 205);

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || Main.gamePaused)
                return;
            foreach (Rectangle bell in BlackForestSystem.Bells)
            {
                bool left = Main.rand.NextBool();
                var rim = new Vector2((left ? bell.Left - 1 : bell.Right + 1) * 16f, bell.Bottom * 16f);
                if (!Main.rand.NextBool(BubbleOneIn) || !Main.LocalPlayer.WithinRange(rim, SeenPx) || !HoldsAir(bell))
                    continue;
                SoAParticles.SpawnBubble(rim + new Vector2(Main.rand.NextFloat(-6f, 6f), Main.rand.NextFloat(0f, 6f)),
                    new Vector2(left ? -0.4f : 0.4f, -Main.rand.NextFloat(0.5f, 1.2f)), Main.rand.NextFloat(3f, 6f), BubbleColor, 170);
            }
        }

        private static bool HoldsAir(Rectangle bell)
        {
            Tile tile = Framing.GetTileSafely(bell.Center.X, bell.Top);
            return !tile.HasTile && tile.LiquidAmount == 0;
        }
    }
}
