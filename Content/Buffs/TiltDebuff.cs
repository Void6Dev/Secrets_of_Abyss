using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Buffs
{
    // Проигрыш Перчатки азарта: перчатка сама дёргает героя за руку (GamblingGlovePlayer.UpdateTilt)
    public class TiltDebuff : ModBuff
    {
        public override void SetStaticDefaults()
        {
            Main.buffNoSave[Type] = true;
            Main.debuff[Type] = true;
            BuffID.Sets.NurseCannotRemoveDebuff[Type] = true;
        }
    }
}
