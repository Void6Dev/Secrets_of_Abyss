using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Projectiles.LobbingMortar;

namespace SoADev.Common.Graphics.Atmosphere
{
    public class DeepBeastLure : GlobalProjectile
    {
        private bool _told;

        public override bool InstancePerEntity => true;

        public override bool AppliesToEntity(Projectile entity, bool lateInstantiation) => lateInstantiation && (IsStick(entity) || IsBlast(entity));

        private static bool IsStick(Projectile projectile)
            => projectile.type is ProjectileID.Glowstick or ProjectileID.StickyGlowstick or ProjectileID.BouncyGlowstick
                or ProjectileID.SpelunkerGlowstick or ProjectileID.FairyGlowstick;

        private static bool IsBlast(Projectile projectile)
            => projectile.aiStyle == ProjAIStyleID.Explosive || ProjectileID.Sets.Explosive[projectile.type]
                || projectile.type == ModContent.ProjectileType<LimeShellProjectile>();

        private static bool InWater(Projectile projectile)
            => Collision.WetCollision(projectile.position, projectile.width, projectile.height);

        public override void PostAI(Projectile projectile)
        {
            if (Main.dedServ)
                return;
            // Взрывчатку, влетевшую в раскрытую пасть, глотает: взрывается сразу, фитиля не ждёт
            if (projectile.owner == Main.myPlayer && IsBlast(projectile) && DeepBeast.Gulps(projectile.Center))
            {
                projectile.Kill();
                return;
            }
            if (_told || !IsStick(projectile) || !InWater(projectile))
                return;
            _told = true;
            DeepBeast.Tempt(projectile.Center, projectile);
        }

        public override void OnKill(Projectile projectile, int timeLeft)
        {
            if (Main.dedServ || !IsBlast(projectile))
                return;
            if (projectile.owner == Main.myPlayer && DeepBeast.Gulps(projectile.Center))
                DeepBeast.Choke();
            else if (InWater(projectile))
                DeepBeast.Tempt(projectile.Center);
        }
    }
}
