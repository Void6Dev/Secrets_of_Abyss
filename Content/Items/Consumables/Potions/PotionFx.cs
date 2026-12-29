using Microsoft.Xna.Framework;
using Terraria;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.Items.Consumables.Potions
{
    // Всплески боевых зелий при глотке. Только картинка: на сервере частицы не рождаются
    public static class PotionFx
    {
        private const int SplashDrops = 22;
        private const int RisingSparks = 7;

        // Общее для всех: вспышка у рта, веер капель, искры вдоль тела. Капли непрозрачные: светящиеся на дневном небе белели
        public static void Splash(Player player, Vector2 mouth, Color shine, Color[] colors)
        {
            SoAParticles.SpawnGlow(mouth, Vector2.Zero, shine, 60f, 170f, 24);
            SoAParticles.SpawnGlow(mouth, Vector2.Zero, Color.White * 0.7f, 40f, 16f, 9);
            SoAParticles.AddLight(player.Center, shine, 1.3f, 26);

            for (int i = 0; i < SplashDrops; i++)
            {
                Vector2 velocity = new Vector2(player.direction * Main.rand.NextFloat(-1.6f, 3.4f), -Main.rand.NextFloat(1.4f, 5f) * player.gravDir);
                SoAParticles.SpawnBloodDrop(mouth, velocity + player.velocity * 0.5f, colors[i % colors.Length],
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(26, 44), 0.2f * player.gravDir);
            }

            for (int i = 0; i < RisingSparks; i++)
            {
                Vector2 at = player.Center + new Vector2(Main.rand.NextFloat(-16f, 16f), Main.rand.NextFloat(4f, 22f));
                SoAParticles.SpawnEmber(at, new Vector2(0f, -Main.rand.NextFloat(0.6f, 1.6f)), shine, Main.rand.NextBool() ? 4f : 2f, Main.rand.Next(30, 52));
            }
        }
    }
}
