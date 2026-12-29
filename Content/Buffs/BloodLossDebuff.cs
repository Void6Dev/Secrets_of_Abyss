using System;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;

namespace SoADev.Content.Buffs
{
    // «Обескровлен»: только показывает, сколько выпили пиявки и когда вернётся.
    // Само здоровье режет LeechDrainPlayer — он же каждый тик ставит и время дебаффа.
    // Иконка — ванильное «Кровотечение» как заглушка до своего арта
    public class BloodLossDebuff : ModBuff
    {
        public override string Texture => "Terraria/Images/Buff_" + BuffID.Bleeding;

        public override void SetStaticDefaults()
        {
            Main.debuff[Type] = true;
            Main.buffNoSave[Type] = true;
            BuffID.Sets.NurseCannotRemoveDebuff[Type] = true;
        }

        public override void ModifyBuffText(ref string buffName, ref string tip, ref int rare)
        {
            int drained = (int)Math.Ceiling(Main.LocalPlayer.GetModPlayer<LeechDrainPlayer>().Drained);
            tip = string.Format(tip, drained);
        }
    }
}
