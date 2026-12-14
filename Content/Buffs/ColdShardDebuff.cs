using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoA.Content.Buffs
{
    // Осколок остыл: перезарядка WarmShardPlayer. Сохраняется с персонажем, чтобы её не сбрасывал
    // перезаход; смерть снимает её, как и любой дебафф
    public class ColdShardDebuff : ModBuff
    {
        public override void SetStaticDefaults()
        {
            Main.debuff[Type] = true;
            BuffID.Sets.NurseCannotRemoveDebuff[Type] = true;
        }
    }
}
