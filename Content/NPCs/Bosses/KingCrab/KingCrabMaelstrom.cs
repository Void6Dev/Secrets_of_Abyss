using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Config;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Graphics.Screen;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Задник борьбы за корону (CrabStormSky.fx): над морем крутится воронка туч, из неё опускаются смерчи,
    // за островами во весь горизонт растёт стена воды — она и есть таймер до большой волны.
    // Силу всего считает KingCrabStorm, зовёт KingCrabStormSky в своих глубинах. Батч спрайтов — задника (DrawBG)
    internal static class KingCrabMaelstrom
    {
        private const float HorizonDefault = 0.1f;      // без нашего моря: горизонт ниже середины кадра на эту долю высоты
        private const float UnderSeaPx = 6f;            // квад заходит под море задника, без щели
        private const float ShipFrom = 0.4f, ShipFull = 0.65f;  // с какой высоты стены в ней видна тень корабля
        private const float ShipHeight = 0.215f;        // над горизонтом, доля высоты кадра на полном подъёме

        private const float SkyTint = 0.5f;             // насколько цвет неба красит сцену: ночь синяя, закат теплее

        private const float ImpactDim = 0.3f;

        private static Asset<Effect> _effect;

        private static Effect Effect =>
            (_effect ??= ModContent.Request<Effect>("SoADev/Assets/Effects/CrabStormSky", AssetRequestMode.ImmediateLoad)).Value;

        public static void DrawSky(SpriteBatch sb)
        {
            // Море закрывает низ кадра не всегда: пока задник проявляется и без него небо идёт до низа
            float horizon = Horizon();
            float height = OceanBackdrop.Presence >= 1f ? horizon + UnderSeaPx : Main.screenHeight;
            Draw(sb, "SkyPass", horizon, height, KingCrabStorm.Vortex);
        }

        public static void DrawWall(SpriteBatch sb)
        {
            float horizon = Horizon();
            float rise = MathHelper.Clamp(KingCrabStorm.SwellHeight * 8f, 0f, 1f);
            Draw(sb, "WallPass", horizon, horizon + UnderSeaPx, rise * OceanBackdrop.Presence);
        }

        // DrawBG меняет screenWidth, screenHeight и screenPosition под свой масштаб, середина кадра остаётся
        private static float Horizon()
        {
            float half = Main.screenHeight / 2f;
            if (OceanBackdrop.Presence <= 0f)
                return half + Main.screenHeight * HorizonDefault;
            Vector2 camera = Main.screenPosition + new Vector2(Main.screenWidth / 2f, half);
            float zoom = Main.GameViewMatrix.Zoom.Y / Main.BackgroundViewMatrix.Zoom.Y;
            return MathF.Floor((half + OceanBackdrop.HorizonFromCenter(camera) * zoom) / 2f) * 2f;
        }

        private static void Draw(SpriteBatch sb, string pass, float horizon, float height, float opacity)
        {
            height = Math.Min(height, Main.screenHeight);
            if (height < 2f || opacity <= 0.002f)
                return;

            int width = Main.screenWidth + 2;   // screenWidth в DrawBG округлён вниз
            Matrix matrix = Main.CurrentFrameFlags.Hacks.CurrentBackgroundMatrixForCreditsRoll;
            float time = Main.GlobalTimeWrappedHourly;
            float swell = KingCrabStorm.SwellHeight;
            int shore = -KingCrabStorm.SeaDirection(Main.LocalPlayer.Center.X);
            Vector3 sky = Main.ColorOfTheSkies.ToVector3();
            float light = MathHelper.Clamp(0.35f + (sky.X * 0.3f + sky.Y * 0.59f + sky.Z * 0.11f) * 1.1f, 0.35f, 1.2f);

            // Кадр-силуэт: узор туч и гребней слился бы с королём
            float flash = KingCrabStorm.Flash;
            if (FinaleScreenFx.ImpactShown)
            {
                light *= ImpactDim;
                flash = 0f;
            }

            Effect effect = Effect;
            EffectParameterCollection p = effect.Parameters;
            p["uSize"].SetValue(new Vector2(width, height));
            p["uHorizon"].SetValue(horizon);
            p["uScreenH"].SetValue((float)Main.screenHeight);
            p["uTime"].SetValue(time);
            p["uOpacity"].SetValue(opacity);
            p["uScroll"].SetValue(Main.screenPosition.X + Main.screenWidth / 2f);
            p["uShore"].SetValue((float)shore);
            p["uSwell"].SetValue(swell);
            p["uSpouts"].SetValue(KingCrabStorm.Spouts);
            p["uFlash"].SetValue(new Vector2(flash, KingCrabStorm.FlashX - Main.screenPosition.X));
            p["uFlicker"].SetValue(FinaleScreenFx.ImpactShown ? 0f : SoAClientConfig.FlashScale);
            p["uLight"].SetValue(light * Vector3.Lerp(Vector3.One, sky / Math.Max(0.05f, Math.Max(sky.X, Math.Max(sky.Y, sky.Z))), SkyTint));
            // Корабль всплывает в стене и медленно ворочается
            Texture2D ship = OceanBackdrop.ShipTexture;
            p["uShip"].SetValue(new Vector4(
                Main.screenWidth * (0.5f - shore * 0.2f + 0.05f * MathF.Sin(time * 0.11f)),
                Main.screenHeight * ShipHeight * (0.35f + 0.65f * swell) + 10f * MathF.Sin(time * 0.5f),
                0.24f * MathF.Sin(time * 0.31f) - 0.12f,
                MathHelper.Clamp((swell - ShipFrom) / (ShipFull - ShipFrom), 0f, 1f)));
            p["uShipSize"].SetValue(ship.Size() * 2f);

            GraphicsDevice device = Main.graphics.GraphicsDevice;
            sb.End();
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, Main.Rasterizer, null, matrix);
            effect.CurrentTechnique.Passes[pass].Apply();
            SoAVfx.BindNoise();
            device.Textures[2] = ship;
            device.SamplerStates[2] = SamplerState.PointClamp;
            sb.Draw(SoAVfx.Quad, new Rectangle(0, 0, width, (int)height), Color.White);
            sb.End();
            device.Textures[1] = null;
            device.Textures[2] = null;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                DepthStencilState.None, Main.Rasterizer, null, matrix);
        }
    }
}
