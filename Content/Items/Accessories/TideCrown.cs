using System.Collections.Generic;
using Terraria;
using Terraria.ModLoader;
using SoA.Common.Players;

namespace SoA.Content.Items.Accessories
{
    // Корона прилива — предмет Expert из мешка Короля-краба (Т14): рывок вверх на струе воды.
    // Вся механика — в TideCrownPlayer. Спрайт — сгенерированная заглушка (pixelgen), арт рисует пользователь
    public class TideCrown : ModItem
    {
        private const string KeyToken = "%KEY%";

        public override void SetDefaults()
        {
            Item.width = 32;
            Item.height = 28;
            Item.accessory = true;
            Item.expert = true;
            Item.value = Item.sellPrice(gold: 2);
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
        {
            TideCrownPlayer crown = player.GetModPlayer<TideCrownPlayer>();
            crown.hasTideCrown = true;
            crown.crownItem = Item;
        }

        // В подсказке — клавиша, которая назначена сейчас, а не та, что по умолчанию
        public override void ModifyTooltips(List<TooltipLine> tooltips)
        {
            List<string> keys = TideCrownSystem.DashKey?.GetAssignedKeys();
            string key = keys is { Count: > 0 } ? keys[0] : "-";
            foreach (TooltipLine line in tooltips)
            {
                if (line.Text.Contains(KeyToken))
                    line.Text = line.Text.Replace(KeyToken, key);
            }
        }
    }
}
