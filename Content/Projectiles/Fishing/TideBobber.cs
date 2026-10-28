using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoA.Content.Projectiles.Fishing
{
    // Поплавок удочки прилива: сам светит под водой, иначе в тёмной воде биома его не видно.
    // Спрайт 16x28 (8x14 арт-пикселей): ванилла рисует поплавок так, что строка 15 лежит
    // на линии воды — сверху светящийся кончик и синий корпус, под водой дерево и грузик.
    // AIType не ставим: на время ванильного ИИ tML подменяет type на AIType, и код
    // поплавка, сверяя type с shoot удочки, убивал поплавок сразу после заброса.
    // aiStyle 61 из CloneDefaults и так гоняет ванильный ИИ поплавка с родным type
    public class TideBobber : ModProjectile
    {
        public override void SetDefaults()
        {
            Projectile.CloneDefaults(ProjectileID.BobberWooden);
        }

        public override void AI()
        {
            if (!Main.dedServ)
                Lighting.AddLight(Projectile.Center, 0.2f, 0.5f, 0.6f);
        }
    }
}
