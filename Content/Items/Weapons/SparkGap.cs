using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Materials.MonsterDrops;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Weapons
{
    // Разрядник: посох призыва начала игры из тёмного люмена. Один взмах — одна пара медуз-теней
    // (SparkGapPair), она занимает одно место миньона
    public class SparkGap : ModItem
    {
        private const int LumensPerStaff = 12;
        private const int CoralPerStaff = 5;

        public override void SetStaticDefaults()
        {
            ItemID.Sets.GamepadWholeScreenUseRange[Type] = true;
            ItemID.Sets.LockOnIgnoresCollision[Type] = true;
        }

        public override void SetDefaults()
        {
            Item.damage = 10;
            Item.DamageType = DamageClass.Summon;
            Item.mana = 10;
            Item.knockBack = 1f;
            Item.width = 38;
            Item.height = 38;
            Item.useTime = Item.useAnimation = 32;
            Item.useStyle = ItemUseStyleID.Swing;
            Item.noMelee = true;
            Item.value = Item.sellPrice(silver: 60);
            Item.rare = ItemRarityID.Blue;
            Item.UseSound = SoundID.Item44;
            Item.buffType = ModContent.BuffType<SparkGapBuff>();
            Item.shoot = ModContent.ProjectileType<SparkGapPair>();
        }

        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position, Vector2 velocity, int type, int damage, float knockback)
        {
            player.AddBuff(Item.buffType, 2);
            Projectile pair = Projectile.NewProjectileDirect(source, Main.MouseWorld, Vector2.Zero, type, damage, knockback, player.whoAmI);
            pair.originalDamage = Item.damage;
            return false;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ModContent.ItemType<DarkLumen>(), LumensPerStaff)
                .AddIngredient(ItemID.Coral, CoralPerStaff)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
