using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Accessories
{
    // Резиновая перчатка гарпунщика: ток угря и теневой медузы через неё не проходит.
    // Исходник иконки — Docs/art_sources/RubberGlove.aseprite (экспорт --scale 2)
    [AutoloadEquip(EquipType.HandsOn, EquipType.HandsOff)]
    public class RubberGlove : ModItem
    {
        public override void SetDefaults()
        {
            Item.width = 30;
            Item.height = 38;
            Item.accessory = true;
            Item.rare = ItemRarityID.Green;
            Item.value = Item.sellPrice(gold: 1);
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
            => player.buffImmune[BuffID.Electrified] = true;
    }
}
