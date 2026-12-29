using Terraria;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Common.Systems.Fishing;

namespace SoADev.Content.Buffs
{
    // Зелье хватки (GripPotion): множители снасти в схватке с рыбой
    public class GripBuff : ModBuff
    {
        public static readonly FishingRodStats Bonus = new(LineStrength: 1.2f, ReelSpeed: 1f, Sensitivity: 1.15f);

        public override LocalizedText Description => base.Description.WithFormatArgs(
            FishingRodStats.Percent(Bonus.LineStrength),
            FishingRodStats.Percent(Bonus.Sensitivity));

        public override void Update(Player player, ref int buffIndex)
            => player.GetModPlayer<FishingFightPlayer>().GearBonus *= Bonus;
    }

    // Зелье глубокого вдоха (DeepBreathPotion): давление глубины тратит воздух вдвое медленнее
    public class DeepBreathBuff : ModBuff
    {
        public const float BreathRelief = 0.5f;

        public override LocalizedText Description => base.Description.WithFormatArgs((int)(BreathRelief * 100f));

        public override void Update(Player player, ref int buffIndex)
            => player.GetModPlayer<TidePressurePlayer>().BreathRelief += BreathRelief;
    }
}
