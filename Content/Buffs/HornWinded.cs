using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Buffs
{
    // Перезарядка «Боевого рога» раковины паладина: пока висит, ПКМ раковины не работает.
    // Как ванильные «Хаос» жезла раздора или «Слабость от зелий» — таймер виден в панели баффов.
    // Конец перезарядки показывает CrabPaladinPlayer (вспышка и звук)
    public class HornWinded : ModBuff
    {
        public override void SetStaticDefaults()
        {
            Main.debuff[Type] = true;
            Main.buffNoSave[Type] = true;
            BuffID.Sets.NurseCannotRemoveDebuff[Type] = true;
        }
    }
}
