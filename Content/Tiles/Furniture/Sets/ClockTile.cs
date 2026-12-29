using Terraria;
using Terraria.GameContent.ObjectInteractions;
using Terraria.Localization;

namespace SoADev.Content.Tiles.Furniture.Sets
{
    // Напольные часы: ПКМ — время в чат, как у ванильных
    public class ClockTile(FurnitureSet set, FurnitureKind kind) : FurnitureTile(set, kind)
    {
        private const double NightStart = 54000.0, DayTicks = 86400.0;
        private const double DawnHour = 4.5;

        public override bool HasSmartInteract(int i, int j, SmartInteractScanSettings settings) => true;

        public override bool RightClick(int i, int j)
        {
            double hours = ((Main.dayTime ? 0.0 : NightStart) + Main.time) / DayTicks * 24.0 + DawnHour;
            int hour = (int)hours % 24, minute = (int)(hours % 1.0 * 60.0);
            string half = Language.GetTextValue(hour < 12 ? "GameUI.TimeAtMorning" : "GameUI.TimePastMorning");
            string time = $"{(hour + 11) % 12 + 1}:{minute:00} {half}";
            Main.NewText(Language.GetTextValue("Game.Time", time), 255, 240, 20);
            return true;
        }

        public override void MouseOver(int i, int j) => ShowCursorIcon(Drop);
    }
}
