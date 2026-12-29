using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics
{
    // Лента воды или песка по произвольному пути (CrabSurge.fx, RibbonPass): след клешни, вода за
    // рывком. Непрозрачная, ступенями палитры и пикселем 2x2 по мировой сетке — в отличие от
    // светящейся SoATrail. Рисует сразу в GraphicsDevice: ложится под спрайты текущего батча
    public static class SoASurge
    {
        // Четыре ступени от тени к пене
        public readonly record struct Ramp(Vector3 Shade, Vector3 Body, Vector3 Light, Vector3 Foam)
        {
            // Прилив — ступени листа KingCrabWave.png
            public static readonly Ramp Tide = new(new(0.051f, 0.329f, 0.522f), new(0.220f, 0.620f, 0.780f),
                new(0.451f, 0.820f, 0.902f), new(1f, 1f, 1f));

            // Из пары «пена, кромка» ударного набора: тень уходит в холод и темнеет, а не сереет.
            // ground — грунт: цвета ближе друг к другу, белого нет
            public static Ramp From(Color core, Color rim, bool ground = false)
            {
                Vector3 c = core.ToVector3(), r = rim.ToVector3();
                if (!ground && r.Z > r.X && r.X < 0.5f)
                    return Tide;
                if (r.Z > r.X) // бледная пыль синего песка: воды в ней нет
                    ground = true;
                if (ground)
                    return new Ramp(r * new Vector3(0.42f, 0.42f, 0.58f), r * new Vector3(0.8f, 0.8f, 0.92f), Vector3.Lerp(r, c, 0.5f), c);
                return new Ramp(r * new Vector3(0.62f, 0.34f, 0.5f), r, Vector3.Lerp(r, c, 0.6f), Vector3.Lerp(c, Vector3.One, 0.6f));
            }
        }

        private const int Subdivisions = 4;
        private const int MaxPoints = 32;
        private static Asset<Effect> _effect;
        private static readonly VertexPositionColorTexture[] _vertices = new VertexPositionColorTexture[((MaxPoints - 1) * Subdivisions + 1) * 2];

        private static Effect Effect =>
            (_effect ??= ModContent.Request<Effect>("SoADev/Assets/Effects/CrabSurge", AssetRequestMode.ImmediateLoad)).Value;

        internal static void SetRamp(Effect effect, in Ramp ramp, Vector3 light)
        {
            effect.Parameters["uRamp0"].SetValue(ramp.Shade * light);
            effect.Parameters["uRamp1"].SetValue(ramp.Body * light);
            effect.Parameters["uRamp2"].SetValue(ramp.Light * light);
            effect.Parameters["uRamp3"].SetValue(ramp.Foam * light);
        }

        // lead и rear — ведущий и задний край ленты в мире, от головы к хвосту. fade 0..1 — рассыпание,
        // tear 0..1 — насколько хвост рвётся на пряди, bare — сколько px у головы закрыто тушей,
        // strands — вместо полотна отдельные струи
        public static void DrawRibbon(ReadOnlySpan<Vector2> lead, ReadOnlySpan<Vector2> rear, in Ramp ramp, Vector3 light,
            float seed, float fade, float tear, float bare = 0f, bool strands = false)
        {
            int points = Math.Min(Math.Min(lead.Length, rear.Length), MaxPoints);
            if (Main.dedServ || points < 2 || fade >= 1f)
                return;

            int v = 0;
            float length = 0f;
            Vector2 previous = (lead[0] + rear[0]) * 0.5f;
            for (int i = 0; i < points; i++)
            {
                int steps = i == points - 1 ? 1 : Subdivisions;
                for (int s = 0; s < steps; s++)
                {
                    float k = s / (float)Subdivisions;
                    Vector2 a = Spline(lead, points, i, k), b = Spline(rear, points, i, k);
                    Vector2 middle = (a + b) * 0.5f;
                    length += Vector2.Distance(middle, previous);
                    previous = middle;
                    Color width = new((byte)Math.Min(Vector2.Distance(a, b) * 0.5f, 255f), (byte)0, (byte)0, (byte)255);
                    _vertices[v++] = new VertexPositionColorTexture(new Vector3(a - Main.screenPosition, 0f), width, new Vector2(length, 0f));
                    _vertices[v++] = new VertexPositionColorTexture(new Vector3(b - Main.screenPosition, 0f), width, new Vector2(length, 1f));
                }
            }
            if (length < 8f)
                return;

            GraphicsDevice device = Main.graphics.GraphicsDevice;
            Effect effect = Effect;
            Matrix projection = Matrix.CreateOrthographicOffCenter(0, Main.screenWidth, Main.screenHeight, 0, -1, 1);
            effect.Parameters["uWorldViewProjection"].SetValue(SoAVfx.WorldTransform * projection);
            effect.Parameters["uTime"].SetValue(Main.GlobalTimeWrappedHourly);
            effect.Parameters["uOpacity"].SetValue(1f);
            effect.Parameters["uSizePx"].SetValue(new Vector2(length, 0f));
            effect.Parameters["uSeed"].SetValue(seed);
            effect.Parameters["uFade"].SetValue(fade);
            effect.Parameters["uTear"].SetValue(tear);
            effect.Parameters["uStrands"].SetValue(strands ? 1f : 0f);
            effect.Parameters["uBare"].SetValue(Math.Min(bare, length * 0.6f));
            effect.Parameters["uScreenTL"].SetValue(Main.screenPosition);
            SetRamp(effect, ramp, light);

            BlendState blend = device.BlendState;
            RasterizerState rasterizer = device.RasterizerState;
            device.BlendState = BlendState.AlphaBlend;
            device.RasterizerState = SoAVfx.ClipAwareRasterizer;
            effect.CurrentTechnique.Passes["RibbonPass"].Apply();
            SoAVfx.BindNoise();
            device.DrawUserPrimitives(PrimitiveType.TriangleStrip, _vertices, 0, v - 2);
            device.BlendState = blend;
            device.RasterizerState = rasterizer;
            device.Textures[1] = null;
            Main.pixelShader.CurrentTechnique.Passes[0].Apply();
        }

        private static Vector2 Spline(ReadOnlySpan<Vector2> p, int count, int i, float k)
            => k == 0f ? p[i] : Vector2.CatmullRom(p[Math.Max(i - 1, 0)], p[i], p[i + 1], p[Math.Min(i + 2, count - 1)], k);
    }
}
