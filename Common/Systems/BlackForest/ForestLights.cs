using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Content.Projectiles;

namespace SoADev.Common.Systems.BlackForest
{
    // Чужой свет в Чёрном лесу глазами его обитателей: луч фонаря и всё брошенное, что горит. От него сворачивается Горгона
    // (GorgonStar), на него слетаются мотыльки (Mothfish). Считается по положению, а не по карте освещения: её на сервере нет
    public static class ForestLights
    {
        private const float ThrownReach = 130f;

        public static bool IsStick(int type)
            => type is ProjectileID.Glowstick or ProjectileID.StickyGlowstick or ProjectileID.BouncyGlowstick
                or ProjectileID.SpelunkerGlowstick or ProjectileID.FairyGlowstick || type == ModContent.ProjectileType<BerryBunchLight>();

        public static bool Shines(Projectile projectile)
            => IsStick(projectile.type) || projectile.type == ModContent.ProjectileType<SlingBerry>()
                || projectile.type is ProjectileID.Flare or ProjectileID.BlueFlare;

        // Ближайший брошенный свет
        public static Projectile Nearest(Vector2 at, float range)
        {
            Projectile best = null;
            foreach (Projectile projectile in Main.ActiveProjectiles)
            {
                float away = Vector2.Distance(projectile.Center, at);
                if (away >= range || !Shines(projectile))
                    continue;
                range = away;
                best = projectile;
            }
            return best;
        }

        // Светят ли сюда. except — чей фонарь не в счёт
        public static bool Reach(Vector2 at, int except = -1)
        {
            foreach (Player player in Main.ActivePlayers)
            {
                if (player.whoAmI != except && !player.dead && player.GetModPlayer<DivingSuitPlayer>().LampLights(at))
                    return true;
            }
            return Nearest(at, ThrownReach) is { } thrown && Collision.CanHitLine(thrown.Center, 1, 1, at, 1, 1);
        }
    }
}
