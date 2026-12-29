using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Projectiles.MotherTongue;

namespace SoADev.Content.Items.Weapons
{
    // Ручной колокол, внутри вместо языка — живой язык. ЛКМ — звон: из-под земли у курсора вырастает клыкастая
    // чаша (MotherTongueMaw). Зажатая ПКМ высасывает кровь из всех вокруг и понемногу лечит (MotherTongueHoldout, MotherTonguePlayer)
    [LegacyName("HandBell")]
    public class MotherTongue : ModItem
    {
        public override void SetDefaults()
        {
            Item.width = 30;
            Item.height = 40;
            Item.damage = 26;
            Item.DamageType = DamageClass.Magic;
            Item.mana = 12;
            Item.knockBack = 4f;
            Item.useTime = Item.useAnimation = 36;
            Item.useStyle = ItemUseStyleID.Shoot;
            Item.autoReuse = true;
            Item.noMelee = true;
            Item.noUseGraphic = true;                   // колокол рисует MotherTongueHoldout
            Item.shoot = ModContent.ProjectileType<MotherTongueMaw>();
            Item.shootSpeed = 1f;
            Item.rare = ItemRarityID.Blue;
            Item.value = Item.sellPrice(gold: 1);
        }

        public override void HoldItem(Player player)
        {
            int type = ModContent.ProjectileType<MotherTongueHoldout>();
            if (player.whoAmI == Main.myPlayer && player.ownedProjectileCounts[type] == 0)
                Projectile.NewProjectile(player.GetSource_ItemUse(Item), player.MountedCenter, Vector2.Zero, type, 1, 0f, player.whoAmI);
        }

        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source,
            Vector2 position, Vector2 velocity, int type, int damage, float knockback)
        {
            Vector2 ground = MotherTongueMaw.Place(player, Main.MouseWorld, out int prey, out bool grounded);
            Projectile.NewProjectile(source, ground, Vector2.Zero, type, damage, knockback, player.whoAmI, prey, grounded ? 1f : 0f);
            return false;
        }
    }
}
