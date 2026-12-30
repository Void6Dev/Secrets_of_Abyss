using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Projectiles
{
    // Поплавок пелагиевой удочки. Устроен как TideBobber: спрайт 16x28, строка 15 — линия воды,
    // AIType не ставим (иначе поплавок умирает сразу после заброса), светит сам.
    // Спрайт — перекрашенный TideBobber, заглушка до собственного арта
    public class PelagiumBobber : ModProjectile
    {
        public override void SetDefaults()
        {
            Projectile.CloneDefaults(ProjectileID.BobberWooden);
        }

        // Не AI: в схватке ход поплавка забирает FishingFight, и AI не зовётся
        public override void PostAI()
        {
            if (!Main.dedServ)
                Lighting.AddLight(Projectile.Center, 0.35f, 0.45f, 0.55f);
        }
    }
}
