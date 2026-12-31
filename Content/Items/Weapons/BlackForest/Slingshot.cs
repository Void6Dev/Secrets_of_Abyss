using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Weapons;
using SoADev.Content.Items.Materials;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Weapons
{
    // Рогатка: стреляет синеглазкой. Плод прилипает и светится, где застрял, а третий на одном враге лопает всех (SlingBerry).
    // Бьёт беззвучно: змей её не слышит (DeepBeast.ListenTo, Clatter). В руках её рисует и отпускает резину SlingshotHoldout
    public class Slingshot : ModItem
    {
        private const int BerriesPerSling = 5, RubberPerSling = 3, WoodPerSling = 12;

        public override string Texture => "SoADev/Content/Items/Weapons/BlackForest/Slingshot";

        public override void SetDefaults()
        {
            Item.DefaultToRangedWeapon(ModContent.ProjectileType<SlingBerry>(), ModContent.ItemType<BlueEyedBerry>(), 22, 13f, true);
            Item.width = 54;
            Item.height = 50;
            Item.damage = 34;
            Item.knockBack = 4f;
            Item.UseSound = null;                   // щёлкает резина, а не начало натяжения
            Item.noUseGraphic = true;
            Item.rare = ItemRarityID.Orange;
            Item.value = Item.sellPrice(gold: 2);
        }

        public override void HoldItem(Player player) => HeldProjectiles.EnsureHoldout<SlingshotHoldout>(player);

        // Ягода ждёт в кожанке, пока рука не оттянет резину
        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position, Vector2 velocity, int type, int damage, float knockback)
        {
            if (HeldProjectiles.FindHoldout<SlingshotHoldout>(player) is not { } sling)
                return true;
            sling.Charge(source, type, damage, knockback, velocity.Length());
            return false;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ModContent.ItemType<BlueEyedBerry>(), BerriesPerSling)
                .AddIngredient(ModContent.ItemType<Rubber>(), RubberPerSling)
                .AddRecipeGroup(RecipeGroupID.Wood, WoodPerSling)
                .AddTile(TileID.WorkBenches)
                .Register();
        }
    }
}
