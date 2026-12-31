using Terraria;
using Terraria.ModLoader;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Buffs
{
    // Бафф пары медуз Разрядника: держится, пока жива хоть одна пара.
    // Снял правым кликом — медузы уходят (SparkGapPair.CheckActive)
    public class SparkGapBuff : ModBuff
    {
        public override void SetStaticDefaults()
        {
            Main.buffNoSave[Type] = true;
            Main.buffNoTimeDisplay[Type] = true;
        }

        public override void Update(Player player, ref int buffIndex)
        {
            if (player.ownedProjectileCounts[ModContent.ProjectileType<SparkGapPair>()] > 0)
            {
                player.buffTime[buffIndex] = 18000;
                return;
            }
            player.DelBuff(buffIndex);
            buffIndex--;
        }
    }
}
