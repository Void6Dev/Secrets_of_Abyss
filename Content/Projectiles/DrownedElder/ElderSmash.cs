using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Content.Projectiles.DrownedElderFight
{
    // Область удара старосты: невидимая, на пару тиков. ai[0], ai[1] — ширина и высота
    public class ElderSmash : ModProjectile
    {
        public override string Texture => "Terraria/Images/Projectile_0";

        public override void SetDefaults()
        {
            Projectile.width = 10;
            Projectile.height = 10;
            Projectile.hostile = true;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = 4;
            Projectile.hide = true;
        }

        public override void AI()
        {
            if (Projectile.width != (int)Projectile.ai[0])
                Projectile.Resize((int)Projectile.ai[0], (int)Projectile.ai[1]);
        }

        public override void ModifyHitPlayer(Player target, ref Player.HurtModifiers modifiers)
            => modifiers.HitDirectionOverride = target.Center.X >= Projectile.Center.X ? 1 : -1;
    }
}
