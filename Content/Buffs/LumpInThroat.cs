using System;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Players;

namespace SoADev.Content.Buffs
{
    // «Ком в горле» от Кости в горле: висит, пока в горле застрял урон или держится бонус к урону (таймер — сколько ему осталось). Сам ничего не делает —
    // механика в BoneToPickPlayer; подсказка показывает, сколько застряло и какой сейчас бонус
    public class LumpInThroat : ModBuff
    {
        public override void SetStaticDefaults()
        {
            Main.debuff[Type] = true;
            Main.buffNoSave[Type] = true;
            Terraria.ID.BuffID.Sets.NurseCannotRemoveDebuff[Type] = true;
        }

        public override void ModifyBuffText(ref string buffName, ref string tip, ref int rare)
        {
            var bone = Main.LocalPlayer.GetModPlayer<BoneToPickPlayer>();
            tip = Description.Format((int)Math.Ceiling(bone.Lump), (int)Math.Round(bone.DamageBonus * 100f));
        }
    }
}
