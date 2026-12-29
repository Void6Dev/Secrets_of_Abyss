using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Config;
using SoADev.Common.Players;

namespace SoADev.Common.Systems.Fishing
{
    // Серия чистых выловов — подписью под любой удочкой
    public class FishingStreakTooltip : GlobalItem
    {
        private static readonly Color StreakColor = new(130, 200, 235);

        public override bool AppliesToEntity(Item entity, bool lateInstantiation)
            => lateInstantiation && FishingRodStats.IsRod(entity);

        public override void ModifyTooltips(Item item, List<TooltipLine> tooltips)
        {
            if (!SoAClientConfig.Instance.FishingFights || Main.gameMenu)
                return;

            var fisher = Main.LocalPlayer.GetModPlayer<FishingFightPlayer>();
            string text = Language.GetTextValue("Mods.SoADev.Fishing.StreakTooltip", fisher.Streak, fisher.BestStreak);
            tooltips.Add(new TooltipLine(Mod, "FishingStreak", text) { OverrideColor = StreakColor });
        }
    }
}
