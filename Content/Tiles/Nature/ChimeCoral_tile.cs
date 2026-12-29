using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using SoADev.Common.Systems.Verses;

namespace SoADev.Content.Tiles.Nature
{
    // Коралл-колоколец у раковины в гнезде: ПКМ — его нота (EchoTrial). Стиль — номер ноты, слева направо в листе
    public class ChimeCoral_tile : ForestPropTile
    {
        public const int Width = 2, Height = 3;

        // Цвет каждой ноты: по нему напев запоминают глазами
        public static readonly Color[] Colors = [new(255, 120, 150), new(255, 205, 110), new(130, 235, 150), new(140, 175, 255)];

        private const float QuietLight = 0.14f, RingLight = 0.36f;     // цвет ноты должен читаться и в темноте

        protected override (int Width, int Height) Tiles => (Width, Height);
        protected override Vector3 LightColor => new(0.14f, 0.14f, 0.14f);
        protected override Color MapColor => new(210, 170, 190);

        private static int StyleOf(int i, int j) => Main.tile[i, j].TileFrameX / (Width * 18);

        protected override Vector3 LightAt(int i, int j)
        {
            int style = StyleOf(i, j) % Colors.Length;
            return Colors[style].ToVector3() * (QuietLight + RingLight * EchoTrial.Glow(style));
        }

        public override bool RightClick(int i, int j)
        {
            EchoTrial.Ring(StyleOf(i, j));
            return true;
        }

        public override void MouseOver(int i, int j)
        {
            Player player = Main.LocalPlayer;
            player.noThrow = 2;
            player.cursorItemIconEnabled = true;
            player.cursorItemIconID = ItemID.Bell;
        }
    }
}
