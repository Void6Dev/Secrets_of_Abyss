using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;

namespace SoADev.Common.Systems
{
    // Приписки мода под описанием ванильных предметов: предмет → ключи строк в Misc
    public class VanillaTooltips : GlobalItem
    {
        // Ниже первой печати обычный воздух не годится (PlayerAir)
        private const string NoDeepAir = "NoDeepAir";
        // Части шлема ныряльщика: BuriedFindLoot и TideCrate
        private const string DiverPartSource = "DiverPartSource";

        private static readonly Dictionary<int, string[]> Notes = new()
        {
            [ItemID.GillsPotion] = [NoDeepAir],
            [ItemID.BreathingReed] = [NoDeepAir],
            [ItemID.DivingGear] = [NoDeepAir],
            [ItemID.JellyfishDivingGear] = [NoDeepAir],
            [ItemID.ArcticDivingGear] = [NoDeepAir],
            [ItemID.NeptunesShell] = [NoDeepAir],
            [ItemID.MoonShell] = [NoDeepAir],
            [ItemID.CelestialShell] = [NoDeepAir],
            [ItemID.HardySaddle] = [NoDeepAir],
            [ItemID.DivingHelmet] = [NoDeepAir, DiverPartSource],
            [ItemID.DepthMeter] = [DiverPartSource],
        };

        public override bool AppliesToEntity(Item entity, bool lateInstantiation) => Notes.ContainsKey(entity.type);

        public override void ModifyTooltips(Item item, List<TooltipLine> tooltips)
        {
            int after = tooltips.FindLastIndex(l => l.Mod == "Terraria" && l.Name.StartsWith("Tooltip"));
            int at = after < 0 ? tooltips.Count : after + 1;
            foreach (string key in Notes[item.type])
                tooltips.Insert(at++, new TooltipLine(Mod, key, Language.GetTextValue($"Mods.SoADev.Misc.{key}")));
        }
    }
}
