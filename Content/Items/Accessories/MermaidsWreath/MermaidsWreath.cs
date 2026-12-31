using Terraria;
using Terraria.ModLoader;
using Terraria.ID;
using SoADev.Common.Players;

namespace SoADev.Content.Items.Accessories
{
    // Венок Русалки: везде, кроме глубины под первой печатью, под водой дышится без конца,
    // вокруг носителя — мягкий свет. Плавать не учит. Логика — в MermaidsWreathPlayer
    public class MermaidsWreath : ModItem
    {
        // Спрайт лежит рядом с кодом в папке контента, а не по пути пространства имён
        public override string Texture => "SoADev/Content/Items/Accessories/MermaidsWreath/MermaidsWreath";

        public override void SetDefaults()
        {
            Item.width = 28;
            Item.height = 28;
            Item.accessory = true;
            Item.value = Item.sellPrice(silver: 80);
            Item.rare = ItemRarityID.Blue;
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
        {
            player.GetModPlayer<MermaidsWreathPlayer>().Equip(Item, hideVisual);
        }

        public override void AddRecipes()
        {
            Recipe recipe = CreateRecipe();
            recipe.AddIngredient(ItemID.Sapphire, 8);
            recipe.AddIngredient(ItemID.Seashell, 10);
            recipe.AddIngredient(ItemID.Coral, 3);
            recipe.AddTile(TileID.Anvils);
            recipe.Register();
        }
    }
}
