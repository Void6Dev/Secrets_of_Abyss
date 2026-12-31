using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Weapons;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Weapons
{
    // Обманный пузырь: удочка Обманки (Fibber). Вешает у курсора ложный пузырь, к нему тянет врагов, и первого же он кусает
    // (FalseBubbleTrap). Держатся три, четвёртый снимает самый старый. Работает только в воде.
    // В руке его рисует и бросает FalseBubbleRod
    public class FalseBubble : ModItem
    {
        private const int MostTraps = 3;
        private const float PlaceRange = 480f;

        public override string Texture => "SoADev/Content/Items/Weapons/BlackForest/FalseBubble";

        public override void SetDefaults()
        {
            Item.width = 46;
            Item.height = 44;
            Item.damage = 120;
            Item.DamageType = DamageClass.Generic;
            Item.knockBack = 7f;
            Item.useStyle = ItemUseStyleID.Shoot;
            Item.useTime = Item.useAnimation = 32;
            Item.autoReuse = true;
            Item.UseSound = null;                   // звучит бросок, а не начало замаха
            Item.noMelee = true;
            Item.noUseGraphic = true;
            Item.shoot = ModContent.ProjectileType<FalseBubbleTrap>();
            Item.rare = ItemRarityID.Orange;
            Item.value = Item.sellPrice(gold: 3);
        }

        private static Vector2 PlaceFor(Player player)
        {
            Vector2 to = Main.MouseWorld - player.Center;
            return player.Center + (to.Length() > PlaceRange ? to.SafeNormalize(Vector2.Zero) * PlaceRange : to);
        }

        public override bool CanUseItem(Player player)
        {
            if (player.whoAmI != Main.myPlayer)
                return true;
            Vector2 at = PlaceFor(player);
            return Collision.WetCollision(at - new Vector2(12f), 24, 24) && !Collision.SolidCollision(at - new Vector2(12f), 24, 24)
                && Collision.CanHitLine(player.Center, 1, 1, at, 1, 1);
        }

        public override void HoldItem(Player player) => HeldProjectiles.EnsureHoldout<FalseBubbleRod>(player);

        // Пузырь висит на усе, пока рука не бросит. Место выбрано сейчас: его проверил CanUseItem
        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position, Vector2 velocity, int type, int damage, float knockback)
        {
            Vector2 at = PlaceFor(player);
            if (HeldProjectiles.FindHoldout<FalseBubbleRod>(player) is { } rod)
                rod.Charge(source, at, damage, knockback);
            else
                Place(source, player, at, damage, knockback);
            return false;
        }

        internal static void Place(IEntitySource source, Player player, Vector2 at, int damage, float knockback)
        {
            int type = ModContent.ProjectileType<FalseBubbleTrap>();
            Projectile oldest = null;
            int count = 0;
            foreach (Projectile trap in Main.ActiveProjectiles)
            {
                if (trap.owner != player.whoAmI || trap.type != type)
                    continue;
                count++;
                if (oldest == null || trap.timeLeft < oldest.timeLeft)
                    oldest = trap;
            }
            if (count >= MostTraps)
                oldest.Kill();
            Projectile.NewProjectile(source, at, Vector2.Zero, type, damage, knockback, player.whoAmI);
            DeepBeast.Tempt(at);
        }
    }
}
