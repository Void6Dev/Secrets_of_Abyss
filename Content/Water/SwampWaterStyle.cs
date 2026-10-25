using Microsoft.Xna.Framework;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoA.Content.Water
{
    // Болотная вода озера у деревни: мутная зелень вместо бирюзы джунглей. Озеро стоит на
    // границе джунглей и леса, и без своего стиля вода меняла цвет, как только середина
    // озера попадала в лес. Текстуры — ванильная вода джунглей, перекрашенная
    // (SwampWaterStyle.png — поверхность, _Block — заливка, _Slope — склоны).
    // Включает его у озера SwampWater (подменой Main.CalculateWaterStyle)
    public class SwampWaterStyle : ModWaterStyle
    {
        public override int ChooseWaterfallStyle()
            => ModContent.GetInstance<SwampWaterfallStyle>().Slot;

        public override int GetSplashDust() => DustID.Water;

        public override int GetDropletGore() => GoreID.WaterDrip;

        public override Color BiomeHairColor() => new(62, 138, 98);
    }

    public class SwampWaterfallStyle : ModWaterfallStyle
    {
    }
}
