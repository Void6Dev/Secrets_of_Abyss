using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Graphics.Effects;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using SoA.Common.Config;
using SoA.Common.Utils;

namespace SoA.Content.Items.Accessories
{
    // Экран, пока время стоит: волна остановки гасит мир, волна возврата красит обратно — золотом при удаче,
    // багрянцем при проигрыше. Картинка — GloveTimeStop.fx. Тикает из UpdateUI: он идёт и на паузе.
    // Выключается настройкой экранных эффектов; тогда колесо рисует под собой простое затемнение
    public class GloveTimeFx : ModSystem
    {
        public const int NoOutcome = -1;

        private const string FilterKey = "SoA:GloveTimeStop";
        private const int StopTicks = 34;
        private const int ResumeTicks = 40;
        private const float FlashDecay = 0.86f;

        private static bool _stopped;
        private static int _stopClock;
        private static int _resumeClock = -1;
        private static float _flash;
        private static Vector3 _edge;

        private static readonly Vector3 Gold = new(1f, 0.78f, 0.30f);
        private static readonly Vector3 Crimson = new(0.95f, 0.12f, 0.20f);
        private static readonly Vector3 Ash = new(0.62f, 0.58f, 0.70f);

        public override void Load()
        {
            if (Main.dedServ)
                return;
            Filters.Scene[FilterKey] = new Filter(
                new ScreenShaderData(Mod.Assets.Request<Effect>("Assets/Effects/GloveTimeStop", AssetRequestMode.ImmediateLoad), "TimePass"),
                EffectPriority.VeryHigh);
        }

        public static void Stop()
        {
            _stopped = true;
            _stopClock = 0;
            _resumeClock = -1;
        }

        public static void Resume(int distance)
        {
            if (!_stopped || _resumeClock >= 0)
                return;
            _resumeClock = 0;
            float luck = GamblingGlovePlayer.LuckAt(distance);
            _edge = luck > 0f ? Gold : distance >= 5 ? Crimson : Ash;
            _flash = distance == 0 ? 0.55f : distance >= 5 ? 0.3f : 0.08f;
            _flash *= SoAClientConfig.FlashScale;
        }

        internal static void Update()
        {
            if (Main.dedServ || Main.gameMenu)
                return;

            if (_stopped)
                _stopClock++;
            if (_resumeClock >= 0 && ++_resumeClock > ResumeTicks)
                Reset();
            _flash *= FlashDecay;

            Filter filter = Filters.Scene[FilterKey];
            bool needed = _stopped && SoAClientConfig.ScreenFx;
            if (needed && !filter.IsActive())
                Filters.Scene.Activate(FilterKey);
            else if (!needed && filter.IsActive())
                Filters.Scene.Deactivate(FilterKey);
            if (!filter.IsInUse())
                return;

            Vector2 half = new Vector2(Main.screenWidth, Main.screenHeight) * 0.5f;
            Vector2 view = half / Main.GameViewMatrix.Zoom;
            GamblingGlovePlayer glove = Main.LocalPlayer.GetModPlayer<GamblingGlovePlayer>();
            Vector2 center = GloveRouletteDraw.WheelCenter(Main.LocalPlayer) - (half - view);
            float reach = view.Length() * 2f + 120f;   // волна уходит за угол экрана с запасом
            float stop = reach * SoAEasing.QuadIn(MathHelper.Clamp(_stopClock / (float)StopTicks, 0f, 1f));
            float resume = _resumeClock < 0 ? 0f : reach * SoAEasing.QuadIn(_resumeClock / (float)ResumeTicks);

            EffectParameterCollection parameters = filter.GetShader().Shader.Parameters;
            parameters["uCenter"]?.SetValue(center);
            parameters["uStop"]?.SetValue(needed ? stop : 0f);
            parameters["uResume"]?.SetValue(needed ? resume : 0f);
            parameters["uHole"]?.SetValue(Math.Max(1f, (GloveRoulette.HubRadius + 6f) * glove.Roulette.Scale));
            parameters["uEdge"]?.SetValue(_edge);
            parameters["uFlash"]?.SetValue(needed ? _flash : 0f);
        }

        internal static void Reset()
        {
            _stopped = false;
            _resumeClock = -1;
            _stopClock = 0;
            _flash = 0f;
        }
    }
}
