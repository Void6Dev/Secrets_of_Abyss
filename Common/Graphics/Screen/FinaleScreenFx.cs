using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Graphics.Effects;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using SoA.Common.Config;

namespace SoA.Common.Graphics
{
    // Экранный фильтр кульминации босса (CrabFinaleScreen.fx). Слои независимы, каждый со своей силой:
    //   • Submerge  — игрок в воздушном куполе под толщей волны: мир за стенкой пузыря колышется;
    //   • Desaturate — обесцвечивание с той же яркостью (сцена смерти);
    //   • Warm      — тёплый свет, когда луч пробил тучи;
    //   • Impact    — кадр удара в две краски на несколько тиков, следом белая вспышка;
    //   • Flash     — белая вспышка.
    // Submerge/Desaturate/Warm — запрос на тик (звать каждый тик, пока нужно), Impact/Flash — разовые.
    // Чистая косметика клиента; игрок выключает её в настройках (SoAClientConfig.BossScreenEffects).
    //
    // Ваниль разгоняет прозрачность фильтра секунду после включения — поэтому шейдер её не читает,
    // а фильтр живёт, пока хоть один слой не погас, и все параметры ставятся каждый тик.
    public class FinaleScreenFx : ModSystem
    {
        public const string FilterKey = "SoA:CrabFinaleScreen";

        private const float SubmergeEase = 0.1f;
        private const float DesatEase = 0.04f;
        private const float WarmEase = 0.02f;
        private const float FlashDecay = 0.84f;
        private const float AfterImpactFlash = 0.8f; // тушь сменяется белым

        private static float _submerge, _submergeRequest;
        private static Vector2 _domeWorld;
        private static float _domeRadius;
        private static float _desat, _desatRequest;
        private static float _warm, _warmRequest;
        private static int _impactTicks;
        private static float _flash;

        private static bool Enabled => !Main.dedServ && SoAClientConfig.Instance.BossScreenEffects;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            Filters.Scene[FilterKey] = new Filter(
                new ScreenShaderData(Mod.Assets.Request<Effect>("Assets/Effects/CrabFinaleScreen", AssetRequestMode.ImmediateLoad),
                    "FinalePass"),
                EffectPriority.VeryHigh);
        }

        // Игрок в куполе под водой: dome — центр основания купола в мире, radius — его радиус
        public static void Submerge(Vector2 dome, float radius)
        {
            if (!Enabled)
                return;
            _submergeRequest = 1f;
            _domeWorld = dome;
            _domeRadius = radius;
        }

        public static void Desaturate(float amount) => _desatRequest = Math.Max(_desatRequest, amount);

        public static void Warm(float amount) => _warmRequest = Math.Max(_warmRequest, amount);

        // after — сила белой вспышки сразу за кадром (по умолчанию AfterImpactFlash)
        public static void Impact(int ticks = 3, float after = AfterImpactFlash)
        {
            if (!Enabled)
                return;
            _impactTicks = Math.Max(_impactTicks, ticks);
            _afterImpact = after;
        }

        private static float _afterImpact = AfterImpactFlash;

        public static void Flash(float amount)
        {
            if (Enabled)
                _flash = Math.Max(_flash, amount * SoAClientConfig.FlashScale);
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            bool enabled = Enabled;
            _submerge = MathHelper.Lerp(_submerge, enabled ? _submergeRequest : 0f, SubmergeEase);
            _desat = MathHelper.Lerp(_desat, enabled ? _desatRequest : 0f, DesatEase);
            _warm = MathHelper.Lerp(_warm, enabled ? _warmRequest : 0f, WarmEase);
            _submergeRequest = _desatRequest = _warmRequest = 0f;

            float impact = 0f;
            if (_impactTicks > 0)
            {
                impact = 1f;
                if (--_impactTicks == 0)
                    _flash = Math.Max(_flash, _afterImpact);
            }
            else
            {
                _flash *= FlashDecay;
            }
            if (!enabled)
            {
                _impactTicks = 0;
                _flash = 0f;
                impact = 0f;
            }

            bool needed = _submerge > 0.004f || _desat > 0.004f || _warm > 0.004f || _flash > 0.004f || impact > 0f;
            Filter filter = Filters.Scene[FilterKey];
            if (needed && !filter.IsActive())
                Filters.Scene.Activate(FilterKey);
            else if (!needed && filter.IsActive())
                Filters.Scene.Deactivate(FilterKey);
            if (!filter.IsInUse())
                return;

            // Центр купола — в мировых px от левого верхнего угла видимой области (как uv * uScreenResolution)
            Vector2 half = new Vector2(Main.screenWidth, Main.screenHeight) * 0.5f;
            Vector2 viewTopLeft = Main.screenPosition + half * (Vector2.One - Vector2.One / Main.GameViewMatrix.Zoom);
            Vector2 dome = _domeWorld - viewTopLeft;

            EffectParameterCollection parameters = filter.GetShader().Shader.Parameters;
            parameters["uDome"]?.SetValue(new Vector4(dome, _domeRadius, needed ? _submerge : 0f));
            parameters["uDesat"]?.SetValue(needed ? _desat : 0f);
            parameters["uWarm"]?.SetValue(needed ? _warm : 0f);
            parameters["uImpact"]?.SetValue(impact);
            parameters["uFlash"]?.SetValue(needed ? Math.Min(_flash, 1f) : 0f);
        }

        // Иначе фильтр переезжает включённым в следующий загруженный мир
        public override void OnWorldUnload()
        {
            _submerge = _submergeRequest = _desat = _desatRequest = _warm = _warmRequest = _flash = 0f;
            _impactTicks = 0;
            if (!Main.dedServ && Filters.Scene[FilterKey]?.IsActive() == true)
                Filters.Scene.Deactivate(FilterKey);
        }
    }
}
