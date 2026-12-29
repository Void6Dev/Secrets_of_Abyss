using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Weapons;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Weapons
{
    // Пиратский мушкетон: Pellets дробин широким веером, но недалеко — дальше RangePx дробь гаснет.
    // Отдача толкает героя от выстрела: вниз под ноги — подбрасывает. В воздухе в полную силу она бьёт один
    // раз до касания земли, дальше слабее, иначе на мушкетоне можно было бы летать.
    // Выкапывается металлоискателем, чаще на пляже (BuriedFindLoot). В руках его рисует и водит
    // PirateBlunderbussHoldout
    public class PirateBlunderbuss : ModItem
    {
        private const int Pellets = 6;
        private const float Spread = 0.3f;              // рад в обе стороны от прицела
        private const float RangePx = 22f * 16f;
        private const int ShotTicks = 56;
        private const float KickX = 5f, KickUp = 9f, KickDown = 3f;
        private const float SpentKick = 0.3f;
        private const float MaxPushX = 9f;

        public override void SetDefaults()
        {
            Item.DefaultToRangedWeapon(ProjectileID.PurificationPowder, AmmoID.Bullet, ShotTicks, 8f, hasAutoReuse: true);
            Item.width = 58;
            Item.height = 20;
            Item.damage = 12;
            Item.knockBack = 6f;
            Item.noUseGraphic = true;                   // мушкетон рисует PirateBlunderbussHoldout
            Item.UseSound = SoundID.Item36 with { Pitch = -0.35f };
            Item.rare = ItemRarityID.Green;
            Item.value = Item.sellPrice(gold: 2);
        }

        public override void HoldItem(Player player) => HeldProjectiles.EnsureHoldout<PirateBlunderbussHoldout>(player);

        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position, Vector2 velocity,
            int type, int damage, float knockback)
        {
            Vector2 aim = velocity.SafeNormalize(Vector2.UnitX * player.direction);
            PirateBlunderbussHoldout holdout = HeldProjectiles.FindHoldout<PirateBlunderbussHoldout>(player);
            if (holdout != null)
            {
                Vector2 muzzle = holdout.MuzzleToward(aim);
                if (Collision.CanHitLine(player.MountedCenter, 0, 0, muzzle, 0, 0))
                    position = muzzle;
            }
            for (int i = 0; i < Pellets; i++)
            {
                // Веер ровный, с дрожью внутри своей доли: дробь не слипается в одну пулю
                float lane = (i + Main.rand.NextFloat()) / Pellets * 2f - 1f;
                Vector2 pellet = velocity.RotatedBy(lane * Spread) * Main.rand.NextFloat(0.85f, 1.1f);
                Projectile shot = Projectile.NewProjectileDirect(source, position, pellet, type, damage, knockback, player.whoAmI);
                shot.timeLeft = Math.Min(shot.timeLeft, Math.Max(2, (int)(RangePx / pellet.Length())));
            }
            Kick(player, aim, holdout);
            return false;
        }

        private static void Kick(Player player, Vector2 aim, PirateBlunderbussHoldout holdout)
        {
            if (player.mount.Active || player.grappling[0] >= 0)
                return;
            bool airborne = player.velocity.Y != 0f;
            float power = 1f;
            if (airborne && holdout != null)
            {
                if (holdout.AirKickSpent)
                    power = SpentKick;
                holdout.AirKickSpent = true;
            }
            player.velocity.X = MathHelper.Clamp(player.velocity.X - aim.X * KickX * power, -MaxPushX, MaxPushX);
            float up = aim.Y * player.gravDir;
            if (up <= 0f)
            {
                if (airborne)
                    player.velocity.Y -= aim.Y * KickDown * power;
                return;
            }
            float lift = -up * KickUp * player.gravDir;
            // Полная отдача гасит падение, слабая только тормозит его
            if (power < 1f)
                player.velocity.Y += lift * power;
            else if (lift * player.gravDir < player.velocity.Y * player.gravDir)
                player.velocity.Y = lift;
            player.fallStart = (int)(player.position.Y / 16f);
        }
    }
}
