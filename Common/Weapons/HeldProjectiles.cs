using Terraria;

namespace SoA.Common.Weapons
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
    }
}
