using Terraria;
using Terraria.ModLoader;

namespace SoADev.Content.Buffs
{
    // Удача после Перчатки азарта: держится, пока на руках тузы. Что они дают — по их цвету
    // (GloveHand), сами тузы ходят вокруг героя (GloveCardsLayer)
    public class HotHandBuff : ModBuff
    {
        public override void SetStaticDefaults()
        {
            Main.buffNoSave[Type] = true;
        }
    }
}
