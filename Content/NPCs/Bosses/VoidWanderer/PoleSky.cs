using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics;

namespace SoADev.Content.NPCs.Bosses
{
    // Небо Полярной звезды (Assets/Effects/PoleSky.fx): вся ночь кружит вокруг полюса, и звёзды тянутся в дуги, как на
    // снимке с выдержкой. Внутри границы темнее и тише — там летят звёзды, которые бьют. Закрывает ванильное небо до стен
    // и блоков, как AscensionSky. Ход задаёт босс каждый тик (Show); нет вызова — гаснет само.
    public class PoleSky : ModSystem
    {
        private const int LostTicks = 2;
        private const float FadeOut = 1f / 50f;

        internal struct View
        {
            public Vector2 Center;
            public float Edge;
            public float Turn;          // поворот неба, радианы
            public float Trail;         // длина дуг, радианы
            public float Pulse;         // удар доли
            public float Still;         // ночь стоит, 0..1
            public float Hue, Heat;     // сдвиг цвета; накал 0..1
            public float Fade;
        }

        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _noise;
        private static View _now;
        private static int _since = 999;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/PoleSky");
            _noise = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/SwampNoise");
            On_Main.DoDraw_WallsAndBlacks += DrawBehindWalls;
        }

        public override void Unload()
        {
            _effect = null;
            _noise = null;
        }

        public override void ClearWorld()
        {
            _now = default;
            _since = 999;
        }

        internal static void Show(in View view)
        {
            _now = view;
            _since = 0;
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || ++_since <= LostTicks || _now.Fade <= 0f)
                return;
            _now.Fade = MathF.Max(0f, _now.Fade - FadeOut);
            _now.Pulse *= 0.9f;
        }

        private static void DrawBehindWalls(On_Main.orig_DoDraw_WallsAndBlacks orig, Main self)
        {
            if (_now.Fade > 0f && !Main.gameMenu && _effect is { IsLoaded: true } && _noise.IsLoaded)
            {
                SpriteBatch sb = Main.spriteBatch;
                sb.End();
                DrawSky(sb);
                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None,
                    Main.Rasterizer, null, Main.Transform);
            }
            orig(self);
        }

        // Батч закрыт и закрытым остаётся
        private static void DrawSky(SpriteBatch sb)
        {
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[1] = _noise.Value;
            device.SamplerStates[1] = SamplerState.LinearWrap;
            Vector2 size = new(Main.screenWidth, Main.screenHeight);
            EffectParameterCollection p = _effect.Value.Parameters;
            p["uSize"]?.SetValue(size);
            p["uTime"]?.SetValue(Main.GlobalTimeWrappedHourly);
            p["uPole"]?.SetValue(new Vector4(_now.Center - Main.screenPosition, _now.Edge, _now.Fade * _now.Fade * (3f - 2f * _now.Fade)));
            p["uTurn"]?.SetValue(new Vector4(MathHelper.WrapAngle(_now.Turn), _now.Trail, _now.Pulse, _now.Still));
            p["uMood"]?.SetValue(new Vector2(_now.Hue, _now.Heat));
            _effect.Value.CurrentTechnique.Passes["SkyPass"].Apply();
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, Vector2.Zero, null, Color.White, 0f, Vector2.Zero, size / quad.Size(), SpriteEffects.None, 0f);
            sb.End();
        }
    }
}
