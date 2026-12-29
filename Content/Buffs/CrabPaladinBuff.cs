using Terraria;
using Terraria.ModLoader;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Buffs
{
    // Бафф миньона краба-паладина: держится, пока жив хоть один паладин.
    // Снял бафф правым кликом — паладины уходят (CrabPaladinMinion.CheckActive)
    public class CrabPaladinBuff : ModBuff
    {
        public override void SetStaticDefaults()
        {
            Main.buffNoSave[Type] = true;
            Main.buffNoTimeDisplay[Type] = true;
        }

        public override void Update(Player player, ref int buffIndex)
        {
            if (player.ownedProjectileCounts[ModContent.ProjectileType<CrabPaladinMinion>()] > 0)
            {
                player.buffTime[buffIndex] = 18000;
                return;
            }
            player.DelBuff(buffIndex);
            buffIndex--;
        }
    }
}
