using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Materials.MonsterDrops;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Ammo
{
    public class AbyssArrow : ModItem
    {
        private const int ArrowsPerFang = 50;

        public override void SetStaticDefaults() => Item.ResearchUnlockCount = 99;

        public override void SetDefaults()
        {
            Item.damage = 11;
            Item.DamageType = DamageClass.Ranged;
            Item.width = 14;
            Item.height = 38;
            Item.maxStack = 9999;
            Item.consumable = true;
            Item.knockBack = 2.5f;
            Item.value = Item.sellPrice(copper: 8);
            Item.rare = ItemRarityID.Orange;
            Item.shoot = ModContent.ProjectileType<AbyssArrowProjectile>();
            Item.shootSpeed = 4.5f;
            Item.ammo = AmmoID.Arrow;
        }

        public override void AddRecipes()
        {
            CreateRecipe(ArrowsPerFang)
                .AddIngredient(ItemID.WoodenArrow, ArrowsPerFang)
                .AddIngredient(ModContent.ItemType<Ichthyofang>())
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
