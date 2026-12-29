using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Content.Items.Accessories;
using SoADev.Content.Items.Ammo;
using SoADev.Content.Items.Armor;
using SoADev.Content.Items.Consumables;

namespace SoADev.Common.Systems
{
    // Приписка «Idea item» под предметами, которые попросили игроки (Docs/Feature items.txt).
    // Новый такой предмет — ещё одна строка в IsIdea
    public class IdeaItemTooltip : GlobalItem
    {
        private static readonly Color IdeaColor = new(255, 214, 120);

        private static bool IsIdea(Item item) => item.ModItem
            is FlinxHood
            or MermaidsWreath
            or AbyssArrow
            or OnyxDye;

        public override bool AppliesToEntity(Item entity, bool lateInstantiation)
            => lateInstantiation && IsIdea(entity);

        public override void ModifyTooltips(Item item, List<TooltipLine> tooltips)
        {
            var line = new TooltipLine(Mod, "IdeaItem", Language.GetTextValue("Mods.SoADev.Misc.IdeaItem")) { OverrideColor = IdeaColor };

            // Цена в магазине остаётся последней
            int price = tooltips.FindIndex(l => l.Mod == "Terraria" && l.Name is ("Price" or "SpecialPrice"));
            tooltips.Insert(price < 0 ? tooltips.Count : price, line);
        }
    }
}
