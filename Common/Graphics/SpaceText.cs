using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using ReLogic.Graphics;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics
{
    // Космический текст: буквы переливаются, внутри мерцают звёзды (Assets/Effects/SpaceText.fx).
    // Так написано название Карманной пустоты в подсказке
    public class SpaceText : ModSystem
    {
        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _noise;

        private static readonly Vector2[] Around = { new(-1f, 0f), new(1f, 0f), new(0f, -1f), new(0f, 1f) };

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/SpaceText");
            _noise = Mod.Assets.Request<Texture2D>("Assets/Textures/Vfx/SwampNoise");
        }

        public override void Unload()
        {
            _effect = null;
            _noise = null;
        }

        // Строка подсказки вместо обычной. false — шейдер ещё не загружен, пусть рисует игра
        public static bool DrawLine(DrawableTooltipLine line)
        {
            if (_effect is not { IsLoaded: true } || _noise is not { IsLoaded: true })
                return false;

            SpriteBatch sb = Main.spriteBatch;
            sb.End();
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None,
                RasterizerState.CullNone, null, Main.UIScaleMatrix);
            Draw(sb, line.Font, line.Text, new Vector2(line.X, line.Y), line.Rotation, line.Origin, line.BaseScale, line.Spread);
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, null, null, null, null, null, Main.UIScaleMatrix);
            return true;
        }

        // Внутри Begin с Immediate и Main.UIScaleMatrix
        private static void Draw(SpriteBatch sb, DynamicSpriteFont font, string text, Vector2 position, float rotation,
            Vector2 origin, Vector2 scale, float spread)
        {
            GraphicsDevice device = sb.GraphicsDevice;
            Viewport view = device.Viewport;
            device.Textures[1] = _noise.Value;
            device.SamplerStates[1] = SamplerState.LinearWrap;

            Effect effect = _effect.Value;
            effect.Parameters["uMatrix"].SetValue(Main.UIScaleMatrix
                * Matrix.CreateOrthographicOffCenter(0f, view.Width, view.Height, 0f, 0f, 1f));
            effect.Parameters["uOrigin"].SetValue(position);
            effect.Parameters["uTime"].SetValue(Main.GlobalTimeWrappedHourly);

            EffectPassCollection passes = effect.CurrentTechnique.Passes;
            passes["RimPass"].Apply();
            foreach (Vector2 side in Around)
                sb.DrawString(font, text, position + side * spread, Color.White, rotation, origin, scale, SpriteEffects.None, 0f);
            passes["FillPass"].Apply();
            sb.DrawString(font, text, position, Color.White, rotation, origin, scale, SpriteEffects.None, 0f);
        }
    }
}
