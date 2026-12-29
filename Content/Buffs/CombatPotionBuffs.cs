using Terraria;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Players;

namespace SoADev.Content.Buffs
{
    // Рыбий жир: пока висит, FishOilPlayer лечит порциями
    public class FishOilBuff : ModBuff
    {
        public override void SetStaticDefaults()
        {
            Main.buffNoSave[Type] = true;
        }
    }

    // Пиявочная настойка: вампиризм, числа и расчёт — в LeechTincturePlayer
    public class LeechTinctureBuff : ModBuff
    {
        public override LocalizedText Description => base.Description.WithFormatArgs(
            (int)(LeechTincturePlayer.StealFraction * 100f), LeechTincturePlayer.MaxPerSecond);
    }

    // Вивида: опьянение. Статы — в VividaPlayer, плывущий экран — в DrunkScreenFx
    public class VividaBuff : ModBuff
    {
        public override LocalizedText Description => base.Description.WithFormatArgs(VividaPlayer.DamagePercent,
            VividaPlayer.CritChance, VividaPlayer.MovePercent, VividaPlayer.MeleeSpeedPercent, VividaPlayer.Luck, VividaPlayer.DefenseLoss);

        public override void Update(Player player, ref int buffIndex) => player.GetModPlayer<VividaPlayer>().ApplyBonuses();
    }
}
