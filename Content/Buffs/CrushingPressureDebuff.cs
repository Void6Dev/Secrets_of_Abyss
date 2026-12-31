using Terraria;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Players;

namespace SoADev.Content.Buffs
{
    // Давление глубины. Вешается и снимается каждый тик из TidePressurePlayer: сам по себе ничего не делает,
    // это значок для игрока — здесь воздух уходит быстрее, а без костюма разорвёт
    public class CrushingPressureDebuff : ModBuff
    {
        public override void SetStaticDefaults()
        {
            SuitedText = this.GetLocalization("Suited");
            Main.debuff[Type] = true;
            Main.buffNoSave[Type] = true;
            Main.buffNoTimeDisplay[Type] = true;   // держится, пока игрок на глубине
        }

        public static LocalizedText SuitedText { get; private set; }

        // Костюм снимает угрозу — в подсказке остаётся один воздух
        public override void ModifyBuffText(ref string buffName, ref string tip, ref int rare)
        {
            var pressure = Main.LocalPlayer.GetModPlayer<TidePressurePlayer>();
            if (!pressure.Exposed)
                tip = SuitedText.Value;
            tip = string.Format(tip, pressure.AirHaste.ToString("0.0"));
        }
    }
}
