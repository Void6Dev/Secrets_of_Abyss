using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Graphics.Effects;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using SoADev.Common.Config;
using SoADev.Common.Graphics.Atmosphere;

namespace SoADev.Common.Graphics
{
    // Экранный фильтр охоты чудовища (DeepBeastScreen.fx): краски уходят, зерно, с краёв ползёт
    // темнота и вздрагивает в такт сердцу. Всё берёт из DeepBeast, своих состояний нет.
    // Только картинка у клиента; выключается вместе с остальными экранными эффектами
    public class DeepBeastScreenFx : ModSystem
    {
        public const string FilterKey = "SoADev:DeepBeastScreen";
        private const int GrainTicks = 5;

        private static float _crawl;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            Filters.Scene[FilterKey] = new Filter(
                new ScreenShaderData(Mod.Assets.Request<Effect>("Assets/Effects/DeepBeastScreen", AssetRequestMode.ImmediateLoad),
                    "BeastPass"),
                EffectPriority.High);
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            float dread = SoAClientConfig.ScreenFx ? MathHelper.SmoothStep(0f, 1f, DeepBeast.Dread) : 0f;
            bool needed = dread > 0.004f;
            Filter filter = Filters.Scene[FilterKey];
            if (needed && !filter.IsActive())
                Filters.Scene.Activate(FilterKey);
            else if (!needed && filter.IsActive())
                Filters.Scene.Deactivate(FilterKey);
            if (!filter.IsInUse())
                return;

            // Чем ближе оно, тем беспокойнее темнота по краям
            _crawl = (_crawl + (0.4f + 1.4f * DeepBeast.Danger) / 60f) % 1000f;
            EffectParameterCollection parameters = filter.GetShader().Shader.Parameters;
            parameters["uDread"]?.SetValue(dread);
            parameters["uDanger"]?.SetValue(dread * DeepBeast.Danger);
            parameters["uPulse"]?.SetValue(dread * DeepBeast.HeartPulse);
            parameters["uAlarm"]?.SetValue(dread * DeepBeast.Alarm);
            parameters["uSeed"]?.SetValue((float)(Main.GameUpdateCount / GrainTicks % 61));
            parameters["uCrawl"]?.SetValue(_crawl);
        }

        // Иначе фильтр переезжает включённым в следующий загруженный мир
        public override void OnWorldUnload()
        {
            if (!Main.dedServ && Filters.Scene[FilterKey]?.IsActive() == true)
                Filters.Scene.Deactivate(FilterKey);
        }
    }
}
