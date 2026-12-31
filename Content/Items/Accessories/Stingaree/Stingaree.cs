using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;

namespace SoADev.Content.Items.Accessories
{
    // Хвостокол: хвост ската на поясе. Сам бьёт жалом через голову тех, кто подошёл близко, и травит.
    // Выпадает из ската (Stingray). Когда и кого бить, позы хвоста — StingareePlayer, удар — StingareeSting,
    // рисунок — StingareeTailLayer. Иконка — Docs/art_sources/Stingaree.aseprite (экспорт --scale 2)
    public class Stingaree : ModItem
    {
        public override string Texture => "SoADev/Content/Items/Accessories/Stingaree/Stingaree";

        public override void SetDefaults()
        {
            Item.width = 30;
            Item.height = 42;
            Item.accessory = true;
            Item.damage = 30;
            Item.DamageType = DamageClass.Generic;
            Item.knockBack = 3f;
            Item.rare = ItemRarityID.Green;
            Item.value = Item.sellPrice(gold: 1, silver: 20);
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
            => player.GetModPlayer<StingareePlayer>().Equip(Item, hideVisual);

        // Косметический слот: хвост висит, но не бьёт
        public override void UpdateVanity(Player player) => player.GetModPlayer<StingareePlayer>().Adorn();

        public override void UpdateItemDye(Player player, int dye, bool hideVisual)
            => player.GetModPlayer<StingareePlayer>().Dye = dye;
    }
}
