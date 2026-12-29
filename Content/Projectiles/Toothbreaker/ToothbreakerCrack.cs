using Terraria;
using Terraria.ModLoader;
using SoADev.Content.Buffs;

namespace SoADev.Content.Projectiles
{
    // Окно добивания Зубодробилки. Полный удар оглушает цель, и пока она оглушена — чем угодно,
    // хоть Королевским копьём, — быстрые удары молотом бьют критом и выбивают клыки.
    // Боссы оглушаются всего на полсекунды, поэтому им окно держится отдельным сроком.
    // Срок только у ударившего клиента: добивание считает тот же клиент, что и попадание
    public class ToothbreakerCrack : GlobalNPC
    {
        public const int StunTicks = 150;
        public const int BossWindowTicks = 120;

        public override bool InstancePerEntity => true;

        private uint _bossWindowUntil;

        public static void Crack(NPC npc)
        {
            if (TideStunDebuff.Apply(npc, StunTicks) && TideStunDebuff.BossLike(npc))
                npc.GetGlobalNPC<ToothbreakerCrack>()._bossWindowUntil = Main.GameUpdateCount + BossWindowTicks;
        }

        public static bool Cracked(NPC npc)
            => npc.HasBuff<TideStunDebuff>() || Main.GameUpdateCount < npc.GetGlobalNPC<ToothbreakerCrack>()._bossWindowUntil;
    }
}
