using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Dusts
{
    // Песчинка Tidesand — синий песок Ничьего берега. Ведёт себя как ванильный песок (летит,
    // падает, гаснет), но своего цвета: раньше удары Короля-краба по синему грунту
    // выбивали жёлтый ванильный песок. Под светом мира
    public class TidesandGrain : ModDust
    {
        public override void SetStaticDefaults() => UpdateType = DustID.Sand;

        public override Color? GetAlpha(Dust dust, Color lightColor) => lightColor;
    }
}
