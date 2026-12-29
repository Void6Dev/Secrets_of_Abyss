using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Ammo;
using SoADev.Content.Projectiles.LobbingMortar;

namespace SoADev.Content.Items.Weapons
{
    // Навесная мортира: выстрел вверх и немного в сторону курсора — чем дальше курсор по X,
    // тем сильнее наклон (до MaxTilt). Ядро летит дугой, теряя скорость, и взрывается о блок
    // или врага (LimeShellProjectile): прямое попадание — полный урон (90), взрыв по области — 35.
    // Урон оружия + ядра = урону прямого попадания.
    // В руках мортиру рисует и водит LobbingMortarHoldout (отдача, дым, заряжание).
    // Выпадает из балянуса-пушкаря.
    [LegacyName("LobMortar")]
    public class LobbingMortar : ModItem
    {
        public const float LaunchSpeed = 11f;
        private const float MaxTilt = 0.6f;       // ~34° от вертикали
        private const float TiltRange = 400f;     // на таком расстоянии курсора по X наклон предельный
        private const int ShotTicks = 84;         // 1 выстрел / 1.4 с

        public override void SetDefaults()
        {
            Item.damage = 84;                     // + 6 ядра = 90, прямое попадание; взрыв — 35
            Item.DamageType = DamageClass.Ranged;
            Item.crit = 0;                        // базовые 4%
            Item.width = 44;
            Item.height = 24;
            Item.useTime = ShotTicks;
            Item.useAnimation = ShotTicks;
            Item.useStyle = ItemUseStyleID.Shoot;
            Item.noMelee = true;
            Item.noUseGraphic = true;             // мортиру рисует LobbingMortarHoldout
            Item.knockBack = 5f;
            Item.value = Item.sellPrice(gold: 1);
            Item.rare = ItemRarityID.Green;
            Item.UseSound = SoundID.Item61 with { Pitch = -0.35f };
            Item.autoReuse = true;
            Item.shoot = ProjectileID.PurificationPowder; // заменяется снарядом патрона
            Item.shootSpeed = LaunchSpeed;
            Item.useAmmo = ModContent.ItemType<LimeShell>();
        }

        // Ось ствола: вверх, с наклоном к цели пропорционально расстоянию по X
        public static Vector2 BarrelAxis(Player player, Vector2 target)
        {
            float tilt = MathHelper.Clamp((target.X - player.MountedCenter.X) / TiltRange, -1f, 1f) * MaxTilt;
            return (-Vector2.UnitY).RotatedBy(tilt);
        }

        // Мортира в руках — снаряд-держатель: появляется, как только мортира выбрана
        public override void HoldItem(Player player)
        {
            if (player.whoAmI == Main.myPlayer && FindHoldout(player) == null)
                Projectile.NewProjectile(player.GetSource_ItemUse(Item), player.MountedCenter, -Vector2.UnitY,
                    ModContent.ProjectileType<LobbingMortarHoldout>(), 0, 0f, player.whoAmI);
        }

        private static LobbingMortarHoldout FindHoldout(Player player)
        {
            int type = ModContent.ProjectileType<LobbingMortarHoldout>();
            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (p.type == type && p.owner == player.whoAmI && p.ModProjectile is LobbingMortarHoldout holdout)
                    return holdout;
            }
            return null;
        }

        // Ядро вылетает из жерла мортиры в руках; жерло в блоке — из центра героя
        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position, Vector2 velocity,
            int type, int damage, float knockback)
        {
            Vector2 axis = BarrelAxis(player, Main.MouseWorld);
            Vector2 from = player.MountedCenter;
            LobbingMortarHoldout holdout = FindHoldout(player);
            if (holdout != null && Collision.CanHitLine(from, 1, 1, holdout.Muzzle, 1, 1))
                from = holdout.Muzzle;
            Projectile.NewProjectile(source, from, axis * LaunchSpeed, type, damage, knockback, player.whoAmI);
            return false;
        }
    }
}
