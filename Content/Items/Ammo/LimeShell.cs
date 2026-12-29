using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Projectiles.LobbingMortar;

namespace SoADev.Content.Items.Ammo
{
    // Известковое ядро — свой тип патронов, им стреляет только Навесная мортира.
    // Крафт: ракушка + камень на верстаке, ещё сыплются из балянуса-пушкаря.
    // Вид — ракушка, спрессованная в шар: рёбра гребешка, розовый замок снизу.
    // Снаряд рисуется тем же спрайтом (LimeShellProjectile.png — копия)
    public class LimeShell : ModItem
    {
        private const int ShellsPerCraft = 25;
        private const int StonePerCraft = 10;

        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 99;
        }

        public override void SetDefaults()
        {
            Item.damage = 6;
            Item.DamageType = DamageClass.Ranged;
            Item.width = 16;
            Item.height = 16;
            Item.maxStack = 9999;
            Item.consumable = true;
            Item.knockBack = 0f;          // отбрасывание целиком от мортиры (5)
            Item.value = Item.sellPrice(copper: 5);
            Item.rare = ItemRarityID.White;
            Item.shoot = ModContent.ProjectileType<LimeShellProjectile>();
            Item.ammo = Type;
        }

        public override void AddRecipes()
        {
            CreateRecipe(ShellsPerCraft)
                .AddIngredient(ItemID.Seashell)
                .AddIngredient(ItemID.StoneBlock, StonePerCraft)
                .AddTile(TileID.WorkBenches)
                .Register();
        }
    }
}
