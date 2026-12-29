using Terraria;
using Terraria.ModLoader;

namespace SoADev.Content.Buffs
{
    // «В сетях»: игрока накрыла сеть Утонувшего жителя. Всё поведение — в NettedPlayer:
    // еле идёт, не прыгает (в воде не всплывает), рвётся рывками влево-вправо
    public class NettedDebuff : ModBuff
    {
        public override void SetStaticDefaults()
        {
            Main.debuff[Type] = true;
            Main.buffNoSave[Type] = true;
            Main.buffNoTimeDisplay[Type] = false;
        }
    }
}
