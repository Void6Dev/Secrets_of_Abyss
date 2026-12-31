using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Content.Items.Materials.MonsterDrops;

namespace SoADev.Content.Items.Accessories
{
    // Ожерелье из древних зубов: зуб мегалодона и два ихтиофанга на шнуре, улучшенное ожерелье из акульих зубов.
    // Удары оставляют во враге зубы: когда и какие — AncientToothNecklacePlayer, сам зуб — снаряд AncientTooth.
    // Иконка — Docs/art_sources/AncientToothNecklace.aseprite (экспорт --scale 2)
    [AutoloadEquip(EquipType.Neck)]
    public class AncientToothNecklace : ModItem
    {
        private const int ArmorPenetration = 10;       // у ожерелья из акульих зубов 5

        public override void SetDefaults()
        {
            Item.width = 42;
            Item.height = 44;
            Item.accessory = true;
            Item.rare = ItemRarityID.Orange;
            Item.value = Item.sellPrice(gold: 3);
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
        {
            player.GetArmorPenetration(DamageClass.Generic) += ArmorPenetration;
            player.GetModPlayer<AncientToothNecklacePlayer>().Equip(Item, hideVisual);
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.SharkToothNecklace)
                .AddIngredient<Ichthyofang>(10)
                .AddIngredient(ItemID.FossilOre, 15)
                .AddTile(TileID.TinkerersWorkbench)
                .Register();
        }
    }
}
