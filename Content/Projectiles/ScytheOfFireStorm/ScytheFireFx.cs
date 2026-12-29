using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using SoADev.Common.Graphics;

namespace SoADev.Content.Projectiles
{
    // Огненный серп взмаха: вокруг какого плеча идёт, где сейчас кончик лезвия и какой хвост за ним
    public struct ScytheArc
    {
        public Vector2 Center;
        public float Angle;      // кончик от вертикали, по ходу удара
        public float Span;       // длина хвоста, рад
        public float Radius;     // до кончика лезвия, px
        public float Charge;
        public int Direction;
        public float Seed;
        public float Floor;      // земля под ногами в мире: огонь скользит по ней, а не горит в блоках
    }

    // Как коса сидит в руке — чтобы шейдер нашёл лезвие на экране
    public struct ScytheSprite
    {
        public Texture2D Texture;
        public Texture2D BladeMask;
        public Vector2 Grip;     // хват в мире
        public Vector2 Origin;   // хват на неотражённом спрайте, px
        public Vector2 BladeFrom;
        public Vector2 BladeTo;
        public float Rotation;
        public float Scale;
        public int Direction;
        public float Floor;
    }

    // Огонь Косы огненной бури (ScytheFire.fx). Серп взмаха рисует сама коса под собой, а когда она
    // дошла дугу и растаяла, серп остаётся здесь и догорает в воздухе
    public class ScytheFireFx : ModSystem
    {
        private const int MaxArcs = 8;
        private const int BurnTicks = 16;
        private const float SweepWidth = 38f;
        private const float SweepTongue = 28f;
        private const float WeakSweep = 0.45f;   // доля толщины и языков у взмаха без заряда

        private static readonly ScytheArc[] _arcs = new ScytheArc[MaxArcs];
        private static readonly int[] _age = new int[MaxArcs];
        private static int _count;

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.DrawDust += DrawAfterDust;
        }

        public override void Unload() => _count = 0;
        public override void OnWorldUnload() => _count = 0;

        public static void Linger(in ScytheArc arc)
        {
            if (Main.dedServ || _count >= MaxArcs)
                return;
            _arcs[_count] = arc;
            _age[_count++] = 0;
        }

        public override void PostUpdateDusts()
        {
            for (int i = _count - 1; i >= 0; i--)
            {
                if (++_age[i] < BurnTicks)
                    continue;
                _count--;
                _arcs[i] = _arcs[_count];
                _age[i] = _age[_count];
            }
        }

        private static void DrawAfterDust(On_Main.orig_DrawDust orig, Main self)
        {
            orig(self);
            DrawAll(Main.spriteBatch);
        }

        private static void DrawAll(SpriteBatch sb)
        {
            if (_count == 0)
                return;
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                Main.Rasterizer, null, Main.GameViewMatrix.TransformationMatrix);
            for (int i = 0; i < _count; i++)
                DrawArc(sb, _arcs[i], _age[i] / (float)BurnTicks);
            sb.End();
        }

        // ---------- отрисовка: звать в Immediate + AlphaBlend с точечным сэмплером ----------

        public static void DrawArc(SpriteBatch sb, in ScytheArc arc, float burn)
        {
            float power = MathHelper.Lerp(WeakSweep, 1f, arc.Charge);
            float tongue = SweepTongue * power;
            MiscShaderData shader = Prepare("SoADev:ScytheSweep", arc.Center, arc.Radius + tongue + 20f, arc.Seed,
                out Vector2 corner, out Vector2 size);
            EffectParameterCollection p = shader.Shader.Parameters;
            p["uA"]?.SetValue(new Vector4(arc.Angle, arc.Span, burn, arc.Charge));
            p["uFloor"]?.SetValue(arc.Floor - arc.Center.Y);
            p["uB"]?.SetValue(new Vector4(arc.Radius, SweepWidth * power, tongue, arc.Direction));
            DrawQuad(sb, shader, corner, size);
        }

        // Летящий серп. rotation — по полёту
        public static void DrawCrescent(SpriteBatch sb, Vector2 center, float rotation, float radius, float thickness,
            float tail, float burn, float seed)
        {
            MiscShaderData shader = Prepare("SoADev:ScytheCrescent", center, radius * 1.5f + tail, seed,
                out Vector2 corner, out Vector2 size);
            EffectParameterCollection p = shader.Shader.Parameters;
            p["uRot"]?.SetValue(new Vector2(MathF.Cos(-rotation), MathF.Sin(-rotation)));
            p["uA"]?.SetValue(new Vector4(radius, thickness, tail, burn));
            DrawQuad(sb, shader, corner, size);
        }

        // Языки из лезвия, их сносит по wind на reach px. heat — докуда дошёл жар, 0..1
        public static void DrawBladeFlames(SpriteBatch sb, in ScytheSprite sprite, Vector2 wind, float reach, float heat, float seed)
        {
            if (sprite.Scale < 0.1f)
                return;
            float radius = Vector2.Distance(sprite.Origin, sprite.BladeTo) * sprite.Scale + reach + 24f;
            MiscShaderData shader = Prepare("SoADev:ScytheBlade", sprite.Grip, radius, seed, out Vector2 corner, out Vector2 size);
            SetSprite(shader, sprite);
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(wind.X, wind.Y, reach, heat));
            shader.Shader.Parameters["uFloor"]?.SetValue(sprite.Floor - sprite.Grip.Y);
            shader.Apply();
            SoAVfx.BindNoise();
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[2] = sprite.BladeMask;
            device.SamplerStates[2] = SamplerState.PointClamp;
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, corner - Main.screenPosition, null, Color.White, 0f, Vector2.Zero, size / quad.Size(), SpriteEffects.None, 0f);
        }

        // Накал поверх спрайта: только пиксели лезвия, рисунок сохраняется
        public static void DrawBladeHeat(SpriteBatch sb, in ScytheSprite sprite, Color light, float heat, float flash)
        {
            MiscShaderData shader = GameShaders.Misc["SoADev:ScytheHeat"];
            shader.UseOpacity(1f);
            SetSprite(shader, sprite);
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(heat, flash, 0f, 0f));
            shader.Apply();
            Vector2 origin = sprite.Direction == -1
                ? new Vector2(sprite.Texture.Width - sprite.Origin.X, sprite.Origin.Y)
                : sprite.Origin;
            sb.Draw(sprite.Texture, sprite.Grip - Main.screenPosition, null, light, sprite.Rotation, origin, sprite.Scale,
                sprite.Direction == -1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
        }

        private static void SetSprite(MiscShaderData shader, in ScytheSprite sprite)
        {
            EffectParameterCollection p = shader.Shader.Parameters;
            p["uRot"]?.SetValue(new Vector2(MathF.Cos(-sprite.Rotation), MathF.Sin(-sprite.Rotation)));
            p["uScale"]?.SetValue(Math.Max(sprite.Scale, 0.01f));
            p["uFlip"]?.SetValue((float)sprite.Direction);
            p["uOrigin"]?.SetValue(sprite.Origin);
            p["uTexSize"]?.SetValue(sprite.Texture.Size());
            p["uEdge"]?.SetValue(new Vector4(sprite.BladeFrom, sprite.BladeTo.X, sprite.BladeTo.Y));
        }

        // Квад вокруг center на сетке арт-пикселей
        private static MiscShaderData Prepare(string key, Vector2 center, float radius, float seed, out Vector2 corner, out Vector2 size)
        {
            corner = ((center - new Vector2(radius)) / 2f).Floor() * 2f;
            size = new Vector2(MathF.Ceiling(radius) * 2f + 4f);
            MiscShaderData shader = GameShaders.Misc[key];
            shader.UseOpacity(1f);
            EffectParameterCollection p = shader.Shader.Parameters;
            p["uSizePx"]?.SetValue(size);
            p["uPivot"]?.SetValue(center - corner);
            p["uSeed"]?.SetValue(seed);
            return shader;
        }

        private static void DrawQuad(SpriteBatch sb, MiscShaderData shader, Vector2 corner, Vector2 size)
        {
            shader.Apply();
            SoAVfx.BindNoise();
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, corner - Main.screenPosition, null, Color.White, 0f, Vector2.Zero, size / quad.Size(), SpriteEffects.None, 0f);
        }
    }
}
