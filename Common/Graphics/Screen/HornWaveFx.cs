using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Graphics.Effects;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics
{
    // Экранная волна рога раковины паладина (HornWave.fx): воздух преломляется фронтами,
    // которые расходятся конусом от раструба. Центр едет за раструбом, пока герой трубит.
    // Косметика на клиенте, под настройкой экранных эффектов (как волна рёва короля)
    public class HornWaveFx : ModSystem
    {
        public const string FilterKey = "SoADev:HornWave";
        private const float MaxDistance = 1800f;   // дальше от камеры — не включаем

        private static Func<(Vector2 bell, Vector2 axis)?> _follow;
        private static Vector2 _bell;
        private static Vector2 _axis;
        private static float _timer;
        private static float _duration;
        private static float _strength;
        private static int _fronts;
        private static float _spacing;
        private static float _spreadCos;
        private static float _maxRadius;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            Filters.Scene[FilterKey] = new Filter(
                new ScreenShaderData(Mod.Assets.Request<Effect>("Assets/Effects/HornWave", AssetRequestMode.ImmediateLoad), "HornPass"),
                EffectPriority.High);
        }

        public override void Unload() => _follow = null;

        // follow — где сейчас раструб (null — волна остаётся в последней точке)
        public static void Trigger(Vector2 bell, Vector2 axis, float durationTicks, float strength, int fronts,
            float spacing, float spreadRadians, float maxRadius, Func<(Vector2 bell, Vector2 axis)?> follow = null)
        {
            if (Main.dedServ || !Config.SoAClientConfig.ScreenFx || Main.LocalPlayer.Distance(bell) > MaxDistance)
                return;
            _bell = bell;
            _axis = axis;
            _duration = durationTicks;
            _timer = 0f;
            _strength = strength;
            _fronts = Math.Clamp(fronts, 1, 6);
            _spacing = spacing;
            _spreadCos = MathF.Cos(spreadRadians);
            _maxRadius = maxRadius;
            _follow = follow;
            if (!Filters.Scene[FilterKey].IsActive())
                Filters.Scene.Activate(FilterKey);
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || !Filters.Scene[FilterKey].IsActive())
                return;
            if (++_timer >= _duration)
            {
                Filters.Scene.Deactivate(FilterKey);
                _follow = null;
                return;
            }
            if (_follow?.Invoke() is (Vector2 bell, Vector2 axis))
            {
                _bell = bell;
                _axis = axis;
            }

            // Шейдер считает в мировых координатах (ваниль сама передаёт видимую область с учётом зума)
            ScreenShaderData shader = Filters.Scene[FilterKey].GetShader()
                .UseTargetPosition(_bell)
                .UseDirection(_axis)
                .UseProgress(_timer / _duration)
                .UseIntensity(_strength)
                .UseOpacity(1f);
            EffectParameterCollection p = shader.Shader.Parameters;
            p["uFronts"]?.SetValue((float)_fronts);
            p["uSpacing"]?.SetValue(_spacing);
            p["uSpreadCos"]?.SetValue(_spreadCos);
            p["uMaxRadius"]?.SetValue(_maxRadius);
        }
    }
}
