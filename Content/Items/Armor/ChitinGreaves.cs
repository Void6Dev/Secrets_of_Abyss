using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Content.Items.Materials.MonsterDrops;
using SoA.Content.Items.Placeables;

namespace SoA.Content.Items.Armor
{
    // Комплект — см. ChitinHelmet
    [AutoloadEquip(EquipType.Legs)]
    public class ChitinGreaves : ModItem
    {
        // Поножи уже ванильных штанов: без этого между пластинами видна кожа
        public override void SetStaticDefaults()
        {
            if (!Main.dedServ)
                ArmorIDs.Legs.Sets.HidesBottomSkin[Item.legSlot] = true;
        }

        public override void SetDefaults()
        {
            Item.width = 26;
            Item.height = 22;
            Item.value = Item.sellPrice(gold: 1, silver: 50);
            Item.rare = ItemRarityID.Green;
            Item.defense = 6;
        }

        public override void UpdateEquip(Player player) => player.moveSpeed += 0.08f;

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ModContent.ItemType<RoyalChitin>(), 7)
                .AddIngredient(ModContent.ItemType<Tidesand>(), 15)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
