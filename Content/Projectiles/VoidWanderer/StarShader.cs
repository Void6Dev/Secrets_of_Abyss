using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.CloakArena;

namespace SoADev.Content.Projectiles.VoidWandererFight
{
    // Assets/Effects/StarDeath.fx: свет, корона, луна, чёрная дыра, туманность. Begin — батч закрыт до вызова; End открывает мир снова
    internal class StarShader : ModSystem
    {
        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _noise;

        internal static bool Ready => _effect is { IsLoaded: true } && _noise is { IsLoaded: true };
        internal static EffectParameterCollection Parameters => _effect.Value.Parameters;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/StarDeath");
            _noise = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/SwampNoise");
        }

        public override void Unload()
        {
            _effect = null;
            _noise = null;
        }

        // Видимая часть мира с запасом, px, по сетке арт-пикселя
        internal static Rectangle View
        {
            get
            {
                Vector2 size = new Vector2(Main.screenWidth, Main.screenHeight) / Main.GameViewMatrix.Zoom;
                Vector2 corner = Main.screenPosition + (new Vector2(Main.screenWidth, Main.screenHeight) - size) / 2f;
                return new Rectangle((int)corner.X / 2 * 2 - 8, (int)corner.Y / 2 * 2 - 8, (int)size.X / 2 * 2 + 20, (int)size.Y / 2 * 2 + 20);
            }
        }

        internal static EffectPass Begin(SpriteBatch sb, string pass, BlendState blend, Vector2 at, float time, float fade)
        {
            sb.Begin(SpriteSortMode.Immediate, blend, SamplerState.PointClamp, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[2] = _noise.Value;
            device.SamplerStates[2] = SamplerState.LinearWrap;
            Parameters["uAt"]?.SetValue(at);
            Parameters["uTime"]?.SetValue(time);
            Parameters["uFade"]?.SetValue(fade);
            return _effect.Value.CurrentTechnique.Passes[pass];
        }

        internal static void Draw(SpriteBatch sb, EffectPass pass, Rectangle world)
        {
            Parameters["uArea"]?.SetValue(new Vector4(world.X, world.Y, world.Width, world.Height));
            pass.Apply();
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, world.TopLeft() - Main.screenPosition, null, Color.White, 0f, Vector2.Zero, new Vector2(world.Width / (float)quad.Width, world.Height / (float)quad.Height), SpriteEffects.None, 0f);
        }

        // Круглое вокруг точки: radius — то, что шейдер считает за единицу, reach — во сколько раз квад шире. За экраном не рисуем
        internal static void DrawRound(SpriteBatch sb, string name, BlendState blend, Vector2 at, float radius, float reach, float time, float fade, Action<EffectParameterCollection> more = null)
        {
            int half = (int)(radius * reach / 2f) * 2 + 4;
            Rectangle world = Rectangle.Intersect(new Rectangle((int)at.X / 2 * 2 - half, (int)at.Y / 2 * 2 - half, half * 2, half * 2), View);
            if (fade <= 0f || radius < 1f || world.Width <= 0 || world.Height <= 0)
                return;
            EffectPass pass = Begin(sb, name, blend, at, time, fade);
            Parameters["uRadius"]?.SetValue(radius);
            more?.Invoke(Parameters);
            Draw(sb, pass, world);
            sb.End();
        }

        internal static void End(SpriteBatch sb)
        {
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
        }
    }

    // Туманность на месте погибшего солнца: раскрывается за пару секунд, потом тихо светится за ареной, пока та стоит.
    // У каждого клиента своя, на бой не влияет
    internal class StarRemnant : ModSystem
    {
        private const float FullRadius = 900f;
        private const int GrowTicks = 260, DimTicks = 420;
        private const float Rest = 0.30f;           // сколько яркости остаётся насовсем: на её фоне ещё драться

        private static Vector2 _at;
        private static int _age = -1;

        internal static void Begin(Vector2 at)
        {
            _at = at;
            _age = 0;
        }

        public override void ClearWorld() => _age = -1;

        public override void PostUpdateEverything()
        {
            if (_age < 0)
                return;
            _age = CloakArenaSystem.Standing ? _age + 1 : -1;
        }

        // Батч закрыт и закрытым остаётся
        internal static void Draw(SpriteBatch sb)
        {
            if (_age < 0 || !StarShader.Ready || CloakArenaSystem.Data == null)
                return;
            float grow = MathHelper.Clamp(_age / (float)GrowTicks, 0f, 1f), open = 1f - MathF.Pow(1f - grow, 3.2f);
            float fade = MathHelper.Lerp(1f, Rest, MathHelper.Clamp((_age - GrowTicks * 0.5f) / DimTicks, 0f, 1f)) * MathHelper.Clamp(_age / 8f, 0f, 1f);
            StarShader.DrawRound(sb, "RemnantPass", SoAVfx.GlowBlend, _at, MathHelper.Lerp(120f, FullRadius, open), 1.35f, _age / 60f, fade, p =>
            {
                p["uGrow"]?.SetValue(grow);
                CloakArenaView.BindMask(p, "uCave");
            });
        }
    }
}
