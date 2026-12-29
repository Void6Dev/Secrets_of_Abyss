using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Buffs
{
    // Перезарядка Перчатки азарта: ставить нечего. Таймер виден в панели баффов, как у HornWinded
    public class EmptyPocketsDebuff : ModBuff
    {
        public override void SetStaticDefaults()
        {
            Main.buffNoSave[Type] = true;
            Main.debuff[Type] = true;
            BuffID.Sets.NurseCannotRemoveDebuff[Type] = true;
        }
    }
}
