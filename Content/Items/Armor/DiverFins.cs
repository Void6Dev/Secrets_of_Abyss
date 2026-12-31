using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Utils;
using SoADev.Content.Items.Materials;

namespace SoADev.Content.Items.Armor
{
    // Комплект — см. DiverHelmet. Сами по себе работают как ванильные ласты
    [AutoloadEquip(EquipType.Legs)]
    public class DiverFins : ModItem
    {
        public override void SetStaticDefaults()
        {
            if (!Main.dedServ)
                ArmorIDs.Legs.Sets.HidesBottomSkin[Item.legSlot] = true;
        }

        public override void SetDefaults()
        {
            Item.width = 38;
            Item.height = 26;
            Item.value = Item.sellPrice(silver: 80);
            Item.rare = ItemRarityID.Green;
            Item.defense = 4;
        }

        public override void UpdateEquip(Player player) => player.accFlipper = true;

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddRecipeGroup(SoARecipeGroups.CopperBar, 10)
                .AddIngredient(ItemID.Flipper)
                .AddIngredient(ModContent.ItemType<Rubber>(), 3)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
