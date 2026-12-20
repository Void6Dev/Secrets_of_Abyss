using Terraria;
using Terraria.ModLoader;

namespace SoA.Content.Buffs
{
    // Удача после Перчатки азарта: шанс и сила крита. Насколько — по расстоянию ставки
    // (GamblingGlovePlayer.LuckAt), его показывают тузы вокруг героя (GloveCardsLayer)
    public class HotHandBuff : ModBuff
    {
        public override void SetStaticDefaults()
        {
            Main.buffNoSave[Type] = true;
        }
    }
}
