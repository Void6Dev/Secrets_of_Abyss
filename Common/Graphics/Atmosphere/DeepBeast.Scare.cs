using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Чудовище в сцене у алтаря (AltarScare): то же тело и та же голова, но ведёт их сцена, а не охота.
    // Кадр у него свой: середина экрана — всегда Anchor, куда бы ни уплыла камера
    public sealed partial class DeepBeast
    {
        private const float ScareEyePx = 150f, ScareEyeCorePx = 48f;

        private static RenderTarget2D _scareBody, _scareHead;
        private static bool _scareDrawn;

        internal static Phantom Scare;      // null — сцены нет

        // Охотится прямо сейчас: сцена ждёт, пока уйдёт, — в темноте от него не спрятаться
        internal static bool Hunting => _active && !Lulling && _stage is not (Stage.Sleep or Stage.Return);

        // Зовёт RenderBeforeFrame, состояние устройства вернёт он же
        private static void RenderScare(GraphicsDevice device, int width, int height)
        {
            _scareDrawn = false;
            if (Scare == null)
                return;
            Vector2 origin = _origin;
            _origin = Scare.Anchor - new Vector2(width, height) * (Pixel * 0.5f);
            Swap(Scare);
            try
            {
                BuildMesh();
                RenderMesh(device, ref _scareBody, width, height, front: false);
                RenderHead(device, ref _scareHead, width, height);
                HeadPose pose = PoseHead();
                Scare.Eye = pose.Joint + Turned(EyeSpot - NeckPivot, pose) * Pixel - _anchor;
                _scareDrawn = true;
            }
            finally
            {
                Swap(Scare);
                _origin = origin;
            }
        }

        // Батч слоя интерфейса открыт. zoom — во сколько раз приблизить вокруг середины кадра
        internal static void DrawScare(SpriteBatch sb, Vector2 middle, float zoom)
        {
            if (!_scareDrawn || Scare == null)
                return;
            sb.End();
            Effect effect = SetComposite(_scareBody, veil: 0f, headVis: 1f, near: 1f, HeadFloor);
            var murk = new Color(PhantomMurk);
            Vector2 half = _scareBody.Size() / 2f;
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);
            effect.CurrentTechnique.Passes["CompositePass"].Apply();
            sb.Draw(_scareBody, middle, null, murk, 0f, half, Pixel * zoom, SpriteEffects.None, 0f);
            effect.CurrentTechnique.Passes["HeadPass"].Apply();
            sb.Draw(_scareHead, middle, null, murk, 0f, half, Pixel * zoom, SpriteEffects.None, 0f);
            sb.End();

            sb.Begin();
            Texture2D glow = SoAVfx.SoftGlow;
            Color color = new Color(EyeRed) { A = 0 };
            Vector2 eye = middle + Scare.Eye * zoom;
            sb.Draw(glow, eye, null, color * 0.6f, 0f, glow.Size() / 2f, ScareEyePx * zoom / glow.Width, SpriteEffects.None, 0f);
            sb.Draw(glow, eye, null, color, 0f, glow.Size() / 2f, ScareEyeCorePx * zoom / glow.Width, SpriteEffects.None, 0f);
        }
    }
}
