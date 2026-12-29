using Microsoft.Xna.Framework;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Dusts;

namespace SoADev.Content.Water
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

        // Брызги вязкие и тёмные: тяжёлые капли, а не ванильная водяная пыль
        public override int GetSplashDust() => ModContent.DustType<SwampSplash>();

        public override int GetDropletGore() => GoreID.WaterDrip;

        public override Color BiomeHairColor() => new(62, 138, 98);

        // Как свет гаснет в воде за тайл. По умолчанию синий проходит лучше всех, и дно чайного
        // озера было синим; здесь вода съедает синий — свет под ней оливковый
        public override void LightColorMultiplier(ref float r, ref float g, ref float b)
        {
            r = 0.95f;
            g = 0.98f;
            b = 0.85f;
        }
    }

    public class SwampWaterfallStyle : ModWaterfallStyle
    {
    }
}
