using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.Projectiles
{
    // Сок синеглазки: одни и те же брызги у ягоды из рогатки (SlingBerry), грозди (BerryBunchLight) и сбора с лозы.
    // В воде капли вязнут и расплываются, на суше падают
    internal static class BerryJuice
    {
        public static readonly Color Pale = new(216, 250, 255), Body = new(92, 192, 242), Deep = new(58, 134, 210), Rind = new(31, 76, 156);
        public static readonly Vector3 Glow = new(0.16f, 0.42f, 0.46f);
        private static readonly Color BubbleColor = new(180, 228, 255);

        // Снаряду с ignoreWater игра wet не ставит никогда: спрашиваем воду сами
        public static bool Wet(Vector2 at) => Collision.WetCollision(at - new Vector2(4f), 8, 8);

        private static Color Any() => Main.rand.Next(5) switch { 0 => Pale, 1 or 2 => Body, 3 => Deep, _ => Rind };

        public static void Drop(Vector2 at, Vector2 velocity, float size = 2f, int life = 34)
        {
            bool wet = Wet(at);
            SoAParticles.SpawnDroplet(at, velocity, Any(), size, life, wet ? 0.03f : 0.26f, wet ? 0.9f : 0.985f);
        }

        // Шлепок: сок летит назад от преграды, way — куда летела ягода
        public static void Splash(Vector2 at, Vector2 way, int drops, float force)
        {
            if (Main.dedServ)
                return;
            Vector2 back = -way.SafeNormalize(Vector2.UnitY);
            for (int i = 0; i < drops; i++)
                Drop(at, back.RotatedByRandom(1.15f) * Main.rand.NextFloat(0.35f, 1f) * force, i % 4 == 0 ? 4f : 2f, Main.rand.Next(22, 40));
            SoAParticles.AddLight(at, Body, 0.6f, 9);
        }

        // Лопнула: кольцо брызг, рваный фронт и капли, которые ещё висят
        public static void Pop(Vector2 at, float radius, float strength, bool ring = true)
        {
            if (Main.dedServ)
                return;
            bool wet = Wet(at);
            float speed = radius * (wet ? 0.13f : 0.075f);
            int drops = (int)(16f * strength);
            float turn = Main.rand.NextFloat(MathHelper.TwoPi);
            for (int i = 0; i < drops; i++)
            {
                Vector2 way = (turn + MathHelper.TwoPi * (i + Main.rand.NextFloat(0.7f)) / drops).ToRotationVector2();
                Drop(at + way * 5f, way * Main.rand.NextFloat(0.4f, 1f) * speed, i % 3 == 0 ? 4f : 2f, Main.rand.Next(24, 46));
            }
            if (ring)
                SoAImpactFx.Arc(at, radius * 2f, Pale, Deep, 13);
            // Мякоть и клочья кожицы
            for (int i = 0; i < 5 * strength; i++)
                SoAParticles.SpawnDebris(at + Main.rand.NextVector2Circular(6f, 6f), Main.rand.NextVector2Circular(1f, 1f) * speed * 0.7f - Vector2.UnitY, i % 2 == 0 ? Rind : Deep, Main.rand.NextBool() ? 4f : 6f, 46);
            SoAParticles.AddLight(at, Body, 0.7f + 0.3f * strength, 14);
            for (int i = 0; i < 3 * strength; i++)
                SoAParticles.SpawnGlint(at + Main.rand.NextVector2Circular(radius, radius) * 0.6f, Pale, Main.rand.NextFloat(8f, 14f), Main.rand.Next(9, 16));
            if (!wet)
                return;
            for (int i = 0; i < 5 * strength; i++)
                SoAParticles.SpawnBubble(at, Main.rand.NextVector2Circular(3f, 3f), Main.rand.NextFloat(3f, 6f), BubbleColor, 50);
        }

        public static void PopSound(Vector2 at, float pitch, float volume)
        {
            SoundEngine.PlaySound(SoundID.NPCHit13 with { Pitch = pitch, Volume = volume, MaxInstances = 4 }, at);
            SoundEngine.PlaySound(SoundID.Item54 with { Pitch = pitch - 0.4f, Volume = volume, MaxInstances = 4 }, at);
        }
    }
}
