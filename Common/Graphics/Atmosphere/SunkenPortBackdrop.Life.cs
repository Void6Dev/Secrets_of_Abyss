using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Кто живёт в заднике порта: косяки рыб перед городом, медузы и пузыри из песка среднего плана.
    // Состояния нет: место каждого — функция времени и номера, поэтому хранить и слать по сети нечего
    public partial class SunkenPortBackdrop
    {
        private const int FishFrames = 3, JellyFrames = 8, JellyKinds = 2;

        private const int Shoals = 3, FishInShoal = 22;
        private const float ShoalSpeed = 7f, ShoalLength = 74f, ShoalHeight = 20f, FishFlapSpeed = 7f;

        private const int Jellies = 4;
        private const float JellyPulse = 5.2f, JellyDrift = 1.6f, JellyBob = 16f, JellyLight = 0.94f;
        private const int JellyHeart = 19;              // середина купола от верха кадра
        private static readonly Color CornflowerHalo = new(34, 58, 116, 0);    // у васильковой; у бирюзовой — как у акцентов

        private const int BubbleStep = 270;             // родник в песке через столько арт-пикселей
        private const int BubblesInStream = 7;
        private const float BubbleRise = 190f, BubbleSpeed = 0.13f;
        private static readonly Rectangle[] BubbleSizes = { new(0, 0, 3, 3), new(3, 0, 5, 5), new(8, 0, 7, 7) };

        private static Asset<Texture2D> _fish, _jelly, _bubbles;

        private static void LoadLife()
        {
            _fish = ModContent.Request<Texture2D>(PathOf("Fish"));
            _jelly = ModContent.Request<Texture2D>(PathOf("Jelly"));
            _bubbles = ModContent.Request<Texture2D>(PathOf("Bubbles"));
        }

        private static void UnloadLife() => _fish = _jelly = _bubbles = null;

        private static bool LifeLoaded() => _fish.IsLoaded && _jelly.IsLoaded && _bubbles.IsLoaded;

        // Косяк тянется каплей: впереди плотнее. Соседние косяки плывут в разные стороны
        private static void DrawShoals(SpriteBatch sb, int horizon, in Stage stage)
        {
            Texture2D fish = _fish.Value;
            int frameHeight = fish.Height / FishFrames;
            float time = Main.GlobalTimeWrappedHourly, span = stage.Width + ShoalLength * 4f;
            for (int shoal = 0; shoal < Shoals; shoal++)
            {
                float seed = Hash(shoal + 401);
                int dir = (shoal & 1) == 0 ? 1 : -1;
                float headX = PositiveMod(stage.ZeroX(Layers[Far].Closeness) + (shoal + seed) * span / Shoals + dir * time * ShoalSpeed * (0.8f + 0.5f * seed), span) - ShoalLength * 2f;
                float headY = horizon - 62f - 78f * Hash(shoal + 431) + 9f * MathF.Sin(time * 0.21f + seed * 9f);
                for (int i = 0; i < FishInShoal; i++)
                {
                    float back = Hash(shoal * 97 + i * 3 + 1), side = Hash(shoal * 97 + i * 3 + 2) * 2f - 1f, own = Hash(shoal * 97 + i * 3 + 3) * MathF.Tau;
                    float bend = back * ShoalLength;
                    float x = headX - dir * (bend + 3f * MathF.Sin(time * 0.9f + own));
                    float y = headY + side * ShoalHeight * MathF.Sqrt(MathF.Sin(MathF.PI * (0.12f + 0.80f * back))) + 6f * MathF.Sin(time * 0.6f - bend * 0.045f) + 1.5f * MathF.Sin(time * 1.7f + own);
                    int frame = (int)PositiveMod(MathF.Floor(time * FishFlapSpeed + own), FishFrames);
                    sb.Draw(fish, new Vector2(MathF.Floor(x), MathF.Floor(y)), new Rectangle(0, frame * frameHeight, fish.Width, frameHeight), stage.Sky,
                        0f, Vector2.Zero, 1f, dir > 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 0f);
                }
            }
        }

        // Медуза светится сама. Купол сжался — толчок вверх, раскрылся — оседает
        private static void DrawJellies(SpriteBatch sb, int horizon, in Stage stage)
        {
            Texture2D jelly = _jelly.Value;
            int width = jelly.Width / JellyKinds, height = jelly.Height / JellyFrames;
            float time = Main.GlobalTimeWrappedHourly, span = stage.Width + width * 6f;
            for (int i = 0; i < Jellies; i++)
            {
                int kind = i % JellyKinds;
                float seed = Hash(i + 811), clock = time * JellyPulse * (0.8f + 0.4f * seed) + seed * JellyFrames;
                float x = PositiveMod(stage.ZeroX((Layers[Mid].Closeness + Layers[Near].Closeness) / 2f) + (i + 0.7f * seed) * span / Jellies + time * JellyDrift, span) - width * 3f;
                float y = horizon - 150f + 118f * Hash(i + 829) + JellyBob * MathF.Sin(time * 0.17f + seed * 11f) + 2.5f * MathF.Sin(clock / JellyFrames * MathF.Tau);
                var place = new Vector2(MathF.Floor(x), MathF.Floor(y));
                var frame = new Rectangle(kind * width, (int)PositiveMod(MathF.Floor(clock), JellyFrames) * height, width, height);
                DrawHalo(sb, _halo.Value, (int)place.X + width / 2, (int)place.Y + JellyHeart, kind == 0 ? CornflowerHalo : AccentHalo, 0.55f);
                sb.Draw(jelly, place, frame, Color.White * JellyLight);
            }
        }

        // Родники пузырей работают по очереди: струя идёт, потом песок молчит
        private static void DrawBubbles(SpriteBatch sb, int zeroX, int groundTop, in Stage stage)
        {
            Texture2D bubbles = _bubbles.Value;
            float time = Main.GlobalTimeWrappedHourly;
            int first = (int)MathF.Floor(-zeroX / (float)BubbleStep) - 1, last = (int)MathF.Ceiling((stage.Width - zeroX) / (float)BubbleStep) + 1;
            for (int spring = first; spring <= last; spring++)
            {
                float seed = Hash(spring + 1601);
                int offset = (int)((spring + 0.8f * seed) * BubbleStep), x = zeroX + offset;
                int y = groundTop + GroundTop(Mid, offset, _grounds[Mid].Value.Width) + 3;
                for (int i = 0; i < BubblesInStream; i++)
                {
                    double life = time * BubbleSpeed * (0.8 + 0.4 * seed) + (i + Hash(spring * 13 + i)) / BubblesInStream;
                    float age = (float)(life - Math.Floor(life));
                    // Молчит ли родник, решается, когда пузырь родился: в пути он не пропадает
                    if (MathF.Sin((float)Math.Floor(life) * 2.4f + seed * 20f) < -0.1f)
                        continue;
                    Rectangle size = BubbleSizes[Math.Min((int)(age * 2f + Hash(i + spring * 7) * 1.6f), BubbleSizes.Length - 1)];
                    float sway = (1f + 5f * age) * MathF.Sin(time * 1.6f + i * 1.9f + seed * 7f);
                    float fade = Math.Min(1f, (1f - age) * 4f) * Math.Min(1f, age * 12f);
                    sb.Draw(bubbles, new Vector2((int)(x + sway), (int)(y - BubbleRise * age)), size, stage.Sky * (0.8f * fade));
                }
            }
        }

        // Дробь 0..1 от номера
        private static float Hash(int n)
        {
            uint h = (uint)n * 2654435761u;
            h ^= h >> 15;
            h *= 2246822519u;
            return ((h ^ h >> 13) & 0xFFFF) / 65535f;
        }
    }
}
