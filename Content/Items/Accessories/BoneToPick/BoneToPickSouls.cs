using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Accessories
{
    // Души, что вылетают из лежащей Кости в горле: пиксельный огонёк-пламя 5x9 арт-пикселей —
    // круглое донце с белой серединой, сиреневая кайма, кверху язычок, который колышется,
    // дрожит по высоте и отстаёт от хода. Вылетают пачками в разные стороны, тормозят, всплывают, мерцают и гаснут.
    // Всё по сетке арт-пикселей мира (2x2), как след глаз. Чистая косметика на клиенте
    public class BoneToPickSouls : ModSystem
    {
        private const int ArtPixel = 2;
        // Полуширина огонька по рядам снизу вверх, арт-пиксели: круглое донце → язычок
        private static readonly int[] FlameRows = { 1, 2, 2, 2, 1, 1, 0, 0, 0 };
        private const int MaxSouls = 64;
        private const int FadeTicks = 22;

        private static readonly Color Core = new(248, 244, 255);
        private static readonly Color Light = new(224, 206, 255);
        private static readonly Color Rim = new(196, 156, 255);
        private static readonly Color[] TailRamp = { new(196, 156, 255), new(150, 84, 230) };
        private static readonly Rectangle PixelSource = new(0, 0, 1, 1);

        private class Soul
        {
            public Vector2 Position;
            public Vector2 Velocity;
            public int Age;
            public int Life;
            public float Phase;     // фаза виляния
        }

        private static readonly List<Soul> Souls = new();

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.DrawDust += DrawAfterDust;
        }

        public override void Unload() => Souls.Clear();

        public override void OnWorldUnload() => Souls.Clear();

        // Пачка душ из точки: веером в разные стороны, чаще вверх
        public static void Burst(Vector2 at, int count)
        {
            if (Main.dedServ)
                return;
            float start = Main.rand.NextFloat(MathHelper.TwoPi);
            for (int i = 0; i < count && Souls.Count < MaxSouls; i++)
            {
                float angle = start + MathHelper.TwoPi * i / count + Main.rand.NextFloat(-0.5f, 0.5f);
                Vector2 dir = angle.ToRotationVector2();
                if (dir.Y > 0.3f)
                    dir.Y *= 0.4f;  // вниз — только чуть-чуть: из-под черепа земля
                Souls.Add(new Soul
                {
                    Position = at,
                    Velocity = dir.SafeNormalize(Vector2.UnitY) * Main.rand.NextFloat(2f, 3f),
                    Life = Main.rand.Next(60, 95),
                    Phase = Main.rand.NextFloat(MathHelper.TwoPi),
                });
            }
        }

        public override void PostUpdateDusts()
        {
            for (int i = Souls.Count - 1; i >= 0; i--)
            {
                Soul s = Souls[i];
                if (++s.Age >= s.Life)
                {
                    Souls.RemoveAt(i);
                    continue;
                }
                // Рывок наружу гаснет, дальше душа всплывает и виляет поперёк хода
                s.Velocity *= 0.955f;
                s.Velocity.Y -= 0.035f;
                Vector2 side = new(-s.Velocity.Y, s.Velocity.X);
                side = side.SafeNormalize(Vector2.UnitX);
                s.Position += s.Velocity + side * MathF.Sin(s.Age * 0.22f + s.Phase) * 0.55f;

                Lighting.AddLight(s.Position, new Vector3(0.32f, 0.2f, 0.5f) * Fade(s));
            }
        }

        private static float Fade(Soul s)
        {
            float tail = Math.Min(1f, (s.Life - s.Age) / (float)FadeTicks);
            float head = Math.Min(1f, s.Age / 4f);
            return tail * head;
        }

        private static void DrawAfterDust(On_Main.orig_DrawDust orig, Main self)
        {
            orig(self);
            if (Souls.Count == 0)
                return;
            SpriteBatch sb = Main.spriteBatch;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullCounterClockwise, null, Main.GameViewMatrix.TransformationMatrix);
            foreach (Soul s in Souls)
                DrawSoul(sb, s);
            sb.End();
        }

        private static void DrawSoul(SpriteBatch sb, Soul s)
        {
            float fade = Fade(s);
            // Мерцание: под конец жизни душа то пропадает, то вспыхивает
            if (s.Life - s.Age < FadeTicks && (s.Age / 2) % 3 == 0)
                fade *= 0.45f;
            float alpha = fade * 0.92f;

            // Огонёк-пламя: снизу круглое донце с белой серединой, кверху сужается в язычок.
            // Язычок колышется и отстаёт от хода, его высота дрожит. Ряды снизу вверх
            Point b = ToCell(s.Position);
            int height = FlameRows.Length - ((s.Age / 4 + (int)(s.Phase * 3f)) % 3 == 0 ? 1 : 0);
            for (int row = 0; row < height; row++)
            {
                int half = FlameRows[row];
                float lean = -s.Velocity.X * row * 0.22f
                    + MathF.Sin(s.Age * 0.3f + s.Phase + row * 0.6f) * row * 0.2f;
                int shift = (int)MathF.Round(lean);
                for (int x = -half; x <= half; x++)
                {
                    int edge = half - Math.Abs(x);               // 0 — кромка
                    Color c = row >= height - 2 ? TailRamp[1]  // кончик язычка темнее
                        : edge == 0 ? Rim
                        : row <= 2 && x == 0 ? Core
                        : Light;
                    Pixel(sb, new Point(b.X + x + shift, b.Y - row), c * alpha);
                }
            }
        }

        private static Point ToCell(Vector2 world)
            => new((int)MathF.Floor(world.X / ArtPixel), (int)MathF.Floor(world.Y / ArtPixel));

        private static void Pixel(SpriteBatch sb, Point cell, Color color)
        {
            Vector2 pos = new Vector2(cell.X, cell.Y) * ArtPixel - Main.screenPosition;
            sb.Draw(TextureAssets.MagicPixel.Value, pos, PixelSource, color, 0f, Vector2.Zero, new Vector2(ArtPixel), SpriteEffects.None, 0f);
        }
    }
}
