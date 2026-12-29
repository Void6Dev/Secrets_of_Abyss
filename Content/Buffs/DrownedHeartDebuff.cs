using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Buffs
{
    // «Не утонул»: герой держится на Тёплом осколке. Только показывает, сколько осталось, —
    // всё поведение в WarmShardPlayer
    public class DrownedHeartDebuff : ModBuff
    {
        public override void SetStaticDefaults()
        {
            Main.debuff[Type] = true;
            Main.buffNoSave[Type] = true;
            BuffID.Sets.NurseCannotRemoveDebuff[Type] = true;
        }
    }
}
