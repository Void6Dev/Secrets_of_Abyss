using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;

namespace SoADev.Content.Items.Accessories
{
    // Обручальное кольцо: кто-то потерял его в песке. Выкапывается металлоискателем, чаще в пустыне и
    // у оазиса (BuriedFindLoot). Механика — в WeddingRingPlayer
    public class WeddingRing : ModItem
    {
        public override void SetDefaults()
        {
            Item.width = 32;
            Item.height = 28;
            Item.accessory = true;
            Item.rare = ItemRarityID.Green;
            Item.value = Item.sellPrice(gold: 2);
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
            => player.GetModPlayer<WeddingRingPlayer>().Equip(Item, hideVisual);
    }
}
