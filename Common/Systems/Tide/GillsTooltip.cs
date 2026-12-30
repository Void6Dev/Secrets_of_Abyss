using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;

namespace SoADev.Common.Systems
{
    // Жабры не дышат ниже первой печати (TidePressurePlayer) — об этом сказано на самом зелье
    public class GillsTooltip : GlobalItem
    {
        public override bool AppliesToEntity(Item entity, bool lateInstantiation) => entity.type == ItemID.GillsPotion;

        public override void ModifyTooltips(Item item, List<TooltipLine> tooltips)
        {
            var line = new TooltipLine(Mod, "GillsDepth", Language.GetTextValue("Mods.SoADev.Misc.GillsDepth"));
            int after = tooltips.FindLastIndex(l => l.Mod == "Terraria" && l.Name.StartsWith("Tooltip"));
            tooltips.Insert(after < 0 ? tooltips.Count : after + 1, line);
        }
    }
}
