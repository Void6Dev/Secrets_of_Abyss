using Microsoft.Xna.Framework;
using SoADev.Common.Graphics.Particles;
using Terraria;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Песок из-под клешней и ног: цвет всегда от грунта, на котором стоит краб
    internal static class GroundKick
    {
        public static Color Tone(Vector2 at) => new(King_crab.GetGroundTint(at - new Vector2(0f, 8f)));

        public static Color Shade(Vector2 at) => new(Tone(at).ToVector3() * 0.62f);

        // Песчинки: летят в сторону velocity, каждая со своим разбросом
        public static void Grains(Vector2 at, Vector2 velocity, int count, float spread = 8f)
        {
            Color pale = Color.Lerp(Tone(at), Color.White, 0.15f);
            for (int i = 0; i < count; i++)
            {
                SoAParticles.SpawnGrain(at + new Vector2(Main.rand.NextFloatDirection() * spread, -3f),
                    velocity * Main.rand.NextFloat(0.5f, 1.3f) + Main.rand.NextVector2Circular(0.8f, 0.6f), pale, Main.rand.Next(16, 30));
            }
        }

        public static void Clods(Vector2 at, Vector2 velocity, int count, float size = 5f)
        {
            Color sand = Tone(at);
            for (int i = 0; i < count; i++)
            {
                SoAParticles.SpawnClod(at + new Vector2(Main.rand.NextFloatDirection() * 12f, -4f),
                    velocity * Main.rand.NextFloat(0.5f, 1.2f) + new Vector2(Main.rand.NextFloatDirection() * 1.8f, -Main.rand.NextFloat(1.4f)),
                    new Color(sand.ToVector3() * Main.rand.NextFloat(0.65f, 0.95f)), Main.rand.NextFloat(size * 0.4f, size), Main.rand.Next(26, 48));
            }
        }

        public static void Puff(Vector2 at, Vector2 velocity, int life = 22) => SoAParticles.SpawnCloud(at, velocity, Tone(at), 2, 0.95f, life);
    }
}
