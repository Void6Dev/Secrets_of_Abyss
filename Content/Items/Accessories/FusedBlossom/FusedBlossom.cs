using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Content.Items.Materials;

namespace SoA.Content.Items.Accessories
{
    // «Цветок слияния» — Небесная эмблема + Цветок-магнит + Душа слияния (верстак Тинкера).
    // Эмблема: +15% магического урона и магнит звёзд маны; Цветок-магнит: −8% маны и автозелья маны
    public class FusedBlossom : ModItem
    {
        public override string Texture => "SoA/Content/Items/Accessories/FusedBlossom/FusedBlossom";

        public override void SetDefaults()
        {
            Item.width = 38;
            Item.height = 38;
            Item.accessory = true;
            Item.rare = ItemRarityID.Lime;
            Item.value = Item.sellPrice(gold: 12);
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
        {
            player.GetDamage(DamageClass.Magic) += 0.15f;
            player.manaMagnet = true;
            player.manaFlower = true;
            player.manaCost -= 0.08f;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.CelestialEmblem)
                .AddIngredient(ItemID.MagnetFlower)
                .AddIngredient<FusionSoul>()
                .AddTile(TileID.TinkerersWorkbench)
                .Register();
        }
    }
}
