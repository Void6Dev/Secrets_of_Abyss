using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Graphics.Effects;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using SoADev.Common.Config;
using SoADev.Content.Buffs;

namespace SoADev.Common.Graphics
{
    // Опьянение Вивиды: мир плывёт (DrunkScreen.fx), интерфейс и курсор ровные.
    // Хмель приходит и уходит плавно, а раз в SwellPeriod накатывает: качает сильнее и двоится.
    // Чистая косметика своего клиента, силу игрок ставит в настройках (SoAClientConfig.DrunkScreen).
    //
    // Ваниль разгоняет прозрачность фильтра секунду после включения — поэтому шейдер её не читает,
    // а параметры ставятся каждый тик
    public class DrunkScreenFx : ModSystem
    {
        public const string FilterKey = "SoADev:DrunkScreen";

        private const float RiseStep = 1f / 180f;
        private const float SoberStep = 1f / 120f;
        private const float SwellPeriod = 9f;       // секунд между накатами
        private const float Gone = 0.004f;

        private static float _strength;
        private static float _phase;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            Filters.Scene[FilterKey] = new Filter(
                new ScreenShaderData(Mod.Assets.Request<Effect>("Assets/Effects/DrunkScreen", AssetRequestMode.ImmediateLoad), "DrunkPass"),
                EffectPriority.High);
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            Player player = Main.LocalPlayer;
            bool drunk = player.HasBuff<VividaBuff>() && !player.dead;
            _strength = MathHelper.Clamp(_strength + (drunk ? RiseStep : -SoberStep), 0f, 1f);
            _phase = _strength > 0f ? _phase + 1f / 60f : 0f;

            float strength = MathHelper.SmoothStep(0f, 1f, _strength) * SoAClientConfig.Instance.DrunkScreen / 100f;
            bool needed = strength > Gone;
            Filter filter = Filters.Scene[FilterKey];
            if (needed && !filter.IsActive())
                Filters.Scene.Activate(FilterKey);
            else if (!needed && filter.IsActive())
                Filters.Scene.Deactivate(FilterKey);
            if (!filter.IsInUse())
                return;

            float swell = Swell(_phase);
            ScreenShaderData shader = filter.GetShader().UseIntensity(needed ? strength * (0.7f + 0.3f * swell) : 0f);
            EffectParameterCollection parameters = shader.Shader.Parameters;
            parameters["uPhase"]?.SetValue(_phase);
            parameters["uSwell"]?.SetValue(swell);
        }

        // Большую часть времени почти ноль, на накате плавный горб до единицы
        private static float Swell(float phase)
        {
            float wave = 0.5f - 0.5f * MathF.Cos(phase * MathHelper.TwoPi / SwellPeriod);
            return wave * wave;
        }

        // Иначе фильтр переезжает включённым в следующий загруженный мир
        public override void OnWorldUnload()
        {
            _strength = _phase = 0f;
            if (!Main.dedServ && Filters.Scene[FilterKey]?.IsActive() == true)
                Filters.Scene.Deactivate(FilterKey);
        }
    }
}
