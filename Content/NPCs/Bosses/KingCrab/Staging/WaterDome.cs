using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Graphics.Shaders;
using SoADev.Common.Graphics;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Водяной купол (CrabWaterDome.fx): щит короля в борьбе за корону и купол игрока (PlayerDome)
    internal struct WaterDome
    {
        public const float HitSeconds = 0.42f; // столько живёт рябь от удара

        public Vector2 Center;     // середина шара, мир
        public Vector2 Axes;       // полуоси оболочки
        public Vector2 Quad;       // с запасом на волны, наклон и пену
        public float Ground;       // y песка в мире; NaN — купол в воздухе, виден целиком
        public float Flow, Lean, Hurt, Flash, Burst, Swell, Light;
        public float Grow;         // 0..1 вода поднимается из песка
        public bool Front;         // слой поверх игроков, а не сам купол
        public Vector4 Break;      // xyz — точка прорыва на шаре
        public Vector4[] Hits;     // xyz — точка удара на шаре, w — возраст, с (< 0 — нет); ровно 4

        // Точка на передней стороне шара: q — в долях полуосей от центра
        public static Vector4 PointOn(Vector2 q, float age = 0f)
        {
            if (q.Length() > 0.92f)
                q *= 0.92f / q.Length();
            return new Vector4(q, MathF.Sqrt(1f - q.LengthSquared()), age);
        }

        // Рисовать в Immediate + AlphaBlend + PointClamp (SoAVfx.BeginPixelImmediate)
        public readonly void Draw()
        {
            Vector2 topLeft = ((Center - Quad / 2f) / 2f).Floor() * 2f;
            float ground = Ground - topLeft.Y;
            MiscShaderData shader = GameShaders.Misc["SoADev:CrabWaterDome"];
            shader.UseOpacity(1f);
            EffectParameterCollection p = shader.Shader.Parameters;
            p["uTime"]?.SetValue(Main.GameUpdateCount % 36000 / 60f);
            p["uSizePx"]?.SetValue(Quad);
            p["uAxes"]?.SetValue(Axes);
            p["uGround"]?.SetValue(float.IsNaN(ground) || ground > Center.Y - topLeft.Y + Axes.Y ? 9999f : ground);
            p["uFlow"]?.SetValue(Flow);
            p["uLean"]?.SetValue(Lean);
            p["uHurt"]?.SetValue(Hurt);
            p["uFlash"]?.SetValue(Flash);
            p["uGrow"]?.SetValue(Grow);
            p["uBurst"]?.SetValue(Burst);
            p["uFront"]?.SetValue(Front ? 1f : 0f);
            p["uSwell"]?.SetValue(Swell);
            p["uLight"]?.SetValue(Light);
            p["uBreak"]?.SetValue(Break);
            p["uHits"]?.SetValue(Hits);
            DrawQuad(shader, topLeft, Quad);
        }

        // Квад по мировой сетке 2 px; время и шум — общие
        internal static void DrawQuad(MiscShaderData shader, Vector2 topLeft, Vector2 size)
        {
            shader.Shader.Parameters["uAge"]?.SetValue(Main.GameUpdateCount % 36000 / 60f);
            shader.Apply();
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[4] = SoAVfx.Noise;
            device.SamplerStates[4] = SamplerState.LinearWrap;
            topLeft = (topLeft / 2f).Floor() * 2f;
            Texture2D tex = SoAVfx.Quad;
            Main.EntitySpriteDraw(tex, topLeft - Main.screenPosition, null, Color.White, 0f, Vector2.Zero, size / tex.Size(), SpriteEffects.None, 0);
            device.Textures[4] = null;
        }
    }
}
