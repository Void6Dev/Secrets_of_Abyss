using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Graphics.Effects;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using SoADev.Common.Config;
using SoADev.Common.Players;

namespace SoADev.Common.Graphics.Screen
{
    // Экран своего героя, пока он утопленник (WarmShardPlayer): вода встаёт до верха экрана, толща темнеет
    // и смыкается. Картинка — DrownedScreen.fx, здесь только плавность и параметры.
    // Выключается настройкой экранных эффектов: тогда остаётся то, что видно на самом герое
    public class DrownedScreenFx : ModSystem
    {
        private const string FilterKey = "SoADev:DrownedScreen";
        private const float RisePerTick = 1f / 24f;
        private const float FallPerTick = 1f / 16f;      // всплыл — вода уходит рывком
        private const float DeathFallPerTick = 1f / 80f; // утонул — темнота редеет медленно
        private const float HeartDecay = 0.9f;

        private static float _level, _depth, _sink, _heart;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            Filters.Scene[FilterKey] = new Filter(
                new ScreenShaderData(Mod.Assets.Request<Effect>("Assets/Effects/DrownedScreen", AssetRequestMode.ImmediateLoad),
                    "DrownedPass"),
                EffectPriority.VeryHigh);
        }

        public static void Beat() => _heart = 1f;

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            Player player = Main.LocalPlayer;
            var shard = player.GetModPlayer<WarmShardPlayer>();
            // Утонул совсем — вода уходит, иначе чернота стояла бы до возрождения
            bool on = shard.Drowned && !player.dead && SoAClientConfig.ScreenFx;
            _level = MathHelper.Clamp(_level + (on ? RisePerTick : player.dead ? -DeathFallPerTick : -FallPerTick), 0f, 1f);
            _heart *= HeartDecay;
            if (on)
            {
                _depth = shard.Depth;
                _sink = shard.Sink;
            }
            else
            {
                // Вода уходит уже светлой, а после смерти темнота рассеивается вместе с ней
                _depth = MathHelper.Lerp(_depth, 0f, player.dead ? 0.02f : 0.12f);
                _sink = MathHelper.Lerp(_sink, 0f, 0.04f);
            }

            Filter filter = Filters.Scene[FilterKey];
            bool needed = _level > 0f;
            if (needed && !filter.IsActive())
                Filters.Scene.Activate(FilterKey);
            else if (!needed && filter.IsActive())
                Filters.Scene.Deactivate(FilterKey);
            if (!filter.IsInUse())
                return;

            // Как в FinaleScreenFx: мировые px от левого верхнего угла видимой области
            Vector2 half = new Vector2(Main.screenWidth, Main.screenHeight) * 0.5f;
            Vector2 origin = Main.screenPosition + half * (Vector2.One - Vector2.One / Main.GameViewMatrix.Zoom);
            // Перевёрнутую гравитацию не учитываем: ваниль даёт фильтру уже выпрямленный кадр (FilterManager.EndCapture)
            Vector2 hero = player.Center - origin;
            float viewHeight = Main.screenHeight / Main.GameViewMatrix.Zoom.Y;

            EffectParameterCollection parameters = filter.GetShader().Shader.Parameters;
            parameters["uHero"]?.SetValue(hero);
            parameters["uKillers"]?.SetValue(WarmShardMarks.ScreenLights(origin, false, viewHeight));
            // Остаток, а не сама координата: синусам в шейдере не хватает точности на больших числах
            parameters["uOrigin"]?.SetValue(new Vector2(MathF.Floor(origin.X) % 8400f, MathF.Floor(origin.Y) % 8400f));
            parameters["uLevel"]?.SetValue(MathHelper.SmoothStep(0f, 1f, _level));
            parameters["uDepth"]?.SetValue(_depth);
            parameters["uSink"]?.SetValue(_sink);
            parameters["uHeart"]?.SetValue(_heart);
            parameters["uClock"]?.SetValue(Main.GameUpdateCount % 36000 / 60f);
        }

        public override void OnWorldUnload()
        {
            _level = _depth = _sink = _heart = 0f;
            if (!Main.dedServ && Filters.Scene[FilterKey]?.IsActive() == true)
                Filters.Scene.Deactivate(FilterKey);
        }
    }
}
