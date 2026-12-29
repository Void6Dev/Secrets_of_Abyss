using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Common.Weapons
{
    // Общее для оружия, которое держит в руке снаряд (дубины, косы, сюрикен в замахе).
    // Руки ставит WeaponPose
    public static class HeldProjectiles
    {
        // Повороты рук задаются для взгляда вправо; при взгляде влево — зеркально
        public static float Mirror(float rightFacing, int direction) => direction == -1 ? -rightFacing : rightFacing;

        // Владелец держит снаряд: смотрит в его сторону, рисует его в руке (heldProj)
        // и не может сменить предмет, пока снаряд жив
        public static void Hold(Projectile projectile, Player owner, int direction)
        {
            owner.ChangeDir(direction);
            owner.heldProj = projectile.whoAmI;
            owner.itemTime = owner.itemAnimation = 2;
        }

        // Снаряд-держатель, который живёт, пока предмет выбран: найти свой и завести, если его ещё нет
        public static T FindHoldout<T>(Player player) where T : ModProjectile
        {
            int type = ModContent.ProjectileType<T>();
            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (p.type == type && p.owner == player.whoAmI && p.ModProjectile is T holdout)
                    return holdout;
            }
            return null;
        }

        public static void EnsureHoldout<T>(Player player) where T : ModProjectile
        {
            if (player.whoAmI == Main.myPlayer && FindHoldout<T>(player) == null)
                Projectile.NewProjectile(player.GetSource_ItemUse(player.HeldItem), player.MountedCenter,
                    new Vector2(player.direction, 0f), ModContent.ProjectileType<T>(), 0, 0f, player.whoAmI);
        }

        // Точка спрайта в мире. Спрайт нарисован стволом вправо и стоит точкой gripPixel в grip,
        // ствол по axis. При взгляде влево он отражён по вертикали (спина остаётся сверху),
        // поэтому смещение поперёк оси меняет знак
        public static Vector2 PointOnSprite(Vector2 grip, Vector2 axis, Vector2 gripPixel, Vector2 pixel, int direction)
        {
            Vector2 local = pixel - gripPixel;
            local.Y *= direction;
            return grip + local.RotatedBy(axis.ToRotation());
        }
    }
}
