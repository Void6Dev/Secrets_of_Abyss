using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoA.Common.Config;
using SoA.Common.Systems.JungleLake;

namespace SoA.Common.Graphics.Atmosphere
{
    // Задник болота у деревни: шесть слоёв густого леса с параллаксом поверх ванильного фона
    // джунглей — горизонт в дымке, роща кипарисов с бородами мха, стена джунглей под сплошным
    // пологом, дальние гиганты, ближние гиганты, прибрежные травы. Перед каждым слоем — полоса
    // тумана у его подножия. Дальние слои стоят на земле джунглей (полоса данных _Ground:
    // кочки, папоротник, корни от стволов, сырая почва с лужами — make_swamp_ground.py), ближние
    // гиганты и тростник — в озере: под ними тёмное зеркало с их отражением.
    // Слои — данные (тон, мох, блик), цвет даёт SwampBackdrop.fx по времени суток (SwampLook):
    // днём зелёный в дымке, на закате тёплый, ночью почти чёрный с лунной кромкой.
    // Рисуется перед стенами (до DoDraw_WallsAndBlacks): небо и фон уже лежат, а стены, блоки
    // и вода закроют всё, что ближе. Слои 0–3 — сгенерированы нейросеткой (pixelgen):
    // img2img поверх процедурных слоёв Docs/art_refs/swamp/make_swamp_backdrop.py
    // (~/Programs/pixelgen/tools/backdrop.py → to_layer.py, тот же формат данных); 2b — гиганты
    // обоих вариантов слоя 3, перетасованные и уменьшенные (tools/shuffle_raw.py); у подножия 2b
    // и 3 — подлесок из низа слоя 2, иначе между стволами виден плоский грунт слоя за ними.
    // Слой 4 — процедурный. Ветер: кроны, пряди мха и тростник качаются целыми объектами по
    // картам движения (Docs/art_refs/swamp/make_motion.py), порывы бегут по слоям туда, куда
    // дует ванильный ветер; дальний слой стоит, размах растёт к ближним. Превью —
    // preview_swamp.py (числа те же, математика — swamp_sim.py). Чистая косметика на клиенте
    public class SwampBackdrop : ModSystem
    {
        private readonly struct LayerInfo
        {
            public readonly string Texture;
            public readonly float Closeness;   // 0 — у горизонта (едет с камерой), 1 — привязан к миру
            public readonly int BottomTiles;   // подножие слоя относительно зеркала озера, тайлов (+ ниже)
            public readonly Vector3 Shadow;    // днём, до света и оттенка времени суток
            public readonly Vector3 Lit;
            public readonly Vector3 Moss;
            public readonly float FogAmount;   // воздушная перспектива
            public readonly float SwayArtPx;   // размах качания свободного конца (мох, лоза, тростник); 0 — слой стоит
            public readonly float MistDensity; // туман перед слоем; 0 — без него
            public readonly float MistBandPx;
            public readonly bool InWater;      // под слоем озеро; иначе — земля (_Ground)

            public LayerInfo(string texture, float closeness, int bottomTiles, Vector3 shadow, Vector3 lit, Vector3 moss,
                float fogAmount, float swayArtPx, float mistDensity, float mistBandPx, bool inWater)
            {
                Texture = texture;
                Closeness = closeness;
                BottomTiles = bottomTiles;
                Shadow = shadow;
                Lit = lit;
                Moss = moss;
                FogAmount = fogAmount;
                SwayArtPx = swayArtPx;
                MistDensity = mistDensity;
                MistBandPx = mistBandPx;
                InWater = inWater;
            }
        }

        private static readonly LayerInfo[] Layers =
        {
            new("SwampLayer_0", 0.10f, -7, new(0.34f, 0.43f, 0.38f), new(0.46f, 0.55f, 0.46f), new(0.56f, 0.61f, 0.53f), 0.55f, 0f, 0f, 0f, false),
            new("SwampLayer_1", 0.22f, -4, new(0.19f, 0.28f, 0.22f), new(0.36f, 0.48f, 0.31f), new(0.56f, 0.61f, 0.50f), 0.36f, 0.6f, 0.55f, 200f, false),
            new("SwampLayer_2", 0.38f, -1, new(0.09f, 0.16f, 0.11f), new(0.28f, 0.41f, 0.20f), new(0.49f, 0.54f, 0.43f), 0.18f, 1f, 0.46f, 180f, false),
            new("SwampLayer_2b", 0.47f, 0, new(0.06f, 0.115f, 0.08f), new(0.22f, 0.34f, 0.16f), new(0.43f, 0.47f, 0.37f), 0.12f, 1.3f, 0.40f, 165f, false),
            new("SwampLayer_3", 0.56f, 1, new(0.04f, 0.08f, 0.06f), new(0.17f, 0.27f, 0.12f), new(0.37f, 0.41f, 0.32f), 0.07f, 1.6f, 0.36f, 150f, true),
            new("SwampLayer_4", 0.74f, 3, new(0.015f, 0.035f, 0.025f), new(0.09f, 0.16f, 0.07f), new(0.25f, 0.30f, 0.20f), 0.02f, 2.4f, 0.30f, 110f, true),
        };

        private const float MistBaseLift = 20f;         // полоса тумана садится чуть выше подножия слоя
        private const float MistReach = 2.4f;           // выше uBand * MistReach тумана уже нет
        private const float MistParallax = 0.9f;        // туман чуть дальше своего слоя
        private const float MistDriftPx = 3.6f;         // px в секунду
        private const int GroundSoilTop = 18;           // = SOIL_TOP в make_swamp_ground.py: строка полосы на подножии слоя, арт-пикс
        private static readonly Vector3 WaterTop = new(0.16f, 0.17f, 0.085f);   // чайная вода у кромки днём
        private static readonly Vector3 WaterDeep = new(0.035f, 0.045f, 0.025f);
        private const float WaterMirror = 0.75f;        // сила зеркала у кромки
        private const float WaterRiseArtPx = 4f;        // вода выше подножия слоя: корни гигантов уходят в неё
        private const float RainBreaksMirror = 0.6f;    // в ливень рябь гасит отражение на столько
        private const float ScreenMargin = 64f;
        private const float ArtPx = 2f;

        // Ветер: порывы бегут по слоям туда же, куда дует ванильный ветер (трава и деревья мира)
        private const float FarReachSway = 0.9f;        // слой качается меньше чем на арт-пиксель — короткий проход
        private const float GustShiftPx = 811f;         // у соседних слоёв порыв приходит не одновременно
        private const float WindForFullGusts = 0.6f;    // |windSpeedCurrent|: с такого ветра порывы в полную силу
        private const float CalmGusts = 0.45f;          // в безветрие порывы слабее во столько раз
        private const float RainGusts = 0.4f;           // в дождь — сильнее на столько
        private const float WindTurnPerTick = 1f / 120f; // ветер сменился — лес за ~2 с стихает и клонится в другую сторону

        private static float _windDir = 1f;

        private static Asset<Texture2D>[] _layers;
        private static Asset<Texture2D>[] _motion;      // карты движения слоёв: якорь объекта, род, гибкость
        private static Asset<Texture2D>[] _ground;      // земля под дальними слоями (null у слоёв в воде)
        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _noise;

        public override void Load()
        {
            if (Main.dedServ)
                return;

            _layers = new Asset<Texture2D>[Layers.Length];
            _motion = new Asset<Texture2D>[Layers.Length];
            _ground = new Asset<Texture2D>[Layers.Length];
            for (int i = 0; i < Layers.Length; i++)
            {
                string path = "SoA/Common/Backgrounds/Swamp/" + Layers[i].Texture;
                _layers[i] = ModContent.Request<Texture2D>(path);
                _motion[i] = ModContent.Request<Texture2D>(path + "_Motion");
                if (!Layers[i].InWater)
                    _ground[i] = ModContent.Request<Texture2D>(path + "_Ground");
            }
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/SwampBackdrop");
            _noise = ModContent.Request<Texture2D>("SoA/Assets/Textures/Swamp/SwampNoise");
            On_Main.DoDraw_WallsAndBlacks += DrawBeforeWalls;
        }

        // Знак ветра меняется скачком; лес поворачивается плавно, через затишье
        public override void PostUpdateEverything()
        {
            if (Main.dedServ || Main.windSpeedCurrent == 0f)
                return;
            float target = Math.Sign(Main.windSpeedCurrent);
            _windDir = _windDir < target ? Math.Min(_windDir + WindTurnPerTick, target) : Math.Max(_windDir - WindTurnPerTick, target);
        }

        // Сила порывов: ветер мира, ветреные и тихие минуты (два медленных колебания), дождь
        private static float GustPower(float time)
        {
            float spell = 0.6f + 0.4f * MathF.Sin(time * 0.043f + 1.1f) * MathF.Sin(time * 0.017f + 0.4f);
            float wind = MathHelper.Clamp(Math.Abs(Main.windSpeedCurrent) / WindForFullGusts, 0f, 1f);
            return spell * (CalmGusts + (1.25f - CalmGusts) * wind) * (1f + RainGusts * SwampAtmosphere.Rain) * Math.Abs(_windDir);
        }

        public override void Unload()
        {
            _layers = null;
            _motion = null;
            _ground = null;
            _effect = null;
            _noise = null;
        }

        private static void DrawBeforeWalls(On_Main.orig_DoDraw_WallsAndBlacks orig, Main self)
        {
            if (SwampAtmosphere.IsActive && JungleLakeWorldData.Exists && SoAClientConfig.Instance.SwampBackdrop && Ready())
                DrawLayers(Main.spriteBatch);
            orig(self);
        }

        private static bool Ready()
        {
            if (_layers == null || !_effect.IsLoaded || !_noise.IsLoaded)
                return false;
            for (int i = 0; i < _layers.Length; i++)
            {
                if (!_layers[i].IsLoaded || !_motion[i].IsLoaded || _ground[i]?.IsLoaded == false)
                    return false;
            }
            return true;
        }

        private static void DrawLayers(SpriteBatch sb)
        {
            Effect effect = _effect.Value;
            EffectParameterCollection p = effect.Parameters;
            EffectPass layerPass = effect.CurrentTechnique.Passes["LayerPass"];
            EffectPass farPass = effect.CurrentTechnique.Passes["LayerPassFar"];
            EffectPass stillPass = effect.CurrentTechnique.Passes["StillPass"];
            EffectPass mistPass = effect.CurrentTechnique.Passes["MistPass"];
            EffectPass waterPass = effect.CurrentTechnique.Passes["WaterPass"];

            SwampLook look = SwampAtmosphere.Look;
            float presence = SwampAtmosphere.Presence;
            float time = Main.GlobalTimeWrappedHourly;
            float rainMist = 1f + 0.4f * SwampAtmosphere.Rain;
            Color opacity = Color.White * presence;

            sb.End();
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointWrap,
                DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[1] = _noise.Value;
            device.SamplerStates[1] = SamplerState.LinearWrap;

            p["uFog"]?.SetValue(look.Fog);
            p["uRim"]?.SetValue(look.Rim);
            p["uTime"]?.SetValue(time);
            p["uGustPower"]?.SetValue(GustPower(time));
            p["uWindDir"]?.SetValue(_windDir);
            Vector3 waterLight = look.Light * look.Tint;
            p["uWaterTop"]?.SetValue(WaterTop * waterLight);
            p["uWaterDeep"]?.SetValue(WaterDeep * waterLight);
            p["uMirror"]?.SetValue(WaterMirror * (1f - RainBreaksMirror * SwampAtmosphere.Rain));

            Vector2 half = new(Main.screenWidth / 2f, Main.screenHeight / 2f);
            Vector2 camera = Main.screenPosition + half;
            float waterY = JungleLakeWorldData.WaterTopY * 16f;

            for (int i = 0; i < Layers.Length; i++)
            {
                LayerInfo layer = Layers[i];
                Texture2D texture = _layers[i].Value;

                // Параллакс: слой сдвигается на долю Closeness от движения камеры.
                // Координаты кратны арт-пикселю — пиксели слоя не дрожат
                float anchorY = waterY + layer.BottomTiles * 16f;
                float bottom = Snap(half.Y + (anchorY - camera.Y) * layer.Closeness);
                float top = bottom - texture.Height;
                float startX = Snap(-PositiveMod(camera.X * layer.Closeness, texture.Width));

                if (layer.MistDensity > 0f)
                    DrawMist(sb, p, mistPass, layer, bottom, camera, time, rainMist, opacity);

                if (top > Main.screenHeight + ScreenMargin)
                    continue;

                float fogAmount = MathHelper.Clamp(layer.FogAmount * (1f + 0.3f * SwampAtmosphere.Rain), 0f, 1f);
                p["uShadow"]?.SetValue(layer.Shadow * look.Light * look.Tint);
                p["uLit"]?.SetValue(layer.Lit * look.Light * look.Tint);
                p["uMoss"]?.SetValue(layer.Moss * look.Light * look.Tint);
                p["uFogAmount"]?.SetValue(fogAmount);
                p["uTexSize"]?.SetValue(texture.Size());
                p["uSway"]?.SetValue(layer.SwayArtPx);
                p["uGustShift"]?.SetValue(i * GustShiftPx);
                device.Textures[2] = _motion[i].Value;
                device.SamplerStates[2] = SamplerState.PointWrap;
                EffectPass pass = layer.SwayArtPx <= 0f ? stillPass : layer.SwayArtPx < FarReachSway ? farPass : layerPass;
                // Порыв бежит по самому слою: каждой плитке — её место в слое
                float firstTile = MathF.Floor(camera.X * layer.Closeness / texture.Width) * texture.Width;
                for (int tile = 0; startX + tile * texture.Width < Main.screenWidth; tile++)
                {
                    p["uTileX"]?.SetValue(firstTile + tile * texture.Width);
                    pass.Apply();
                    sb.Draw(texture, new Vector2(startX + tile * texture.Width, top), opacity);
                }

                if (bottom >= Main.screenHeight + ScreenMargin)
                    continue;

                // Ниже слоя до низа кадра: под слоем не просвечивает небо
                if (layer.InWater)
                    DrawWater(sb, p, waterPass, device, texture, layer, bottom, startX, camera, opacity);
                else
                    DrawGround(sb, stillPass, _ground[i].Value, bottom, startX, opacity);
            }

            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
        }

        // Земля: полоса лежит строкой GroundSoilTop на подножии — кочки и папоротник поверх корней
        // стволов, — её последняя строка (голая почва) тянется до низа кадра
        private static void DrawGround(SpriteBatch sb, EffectPass pass, Texture2D ground, float bottom, float startX, Color opacity)
        {
            float top = bottom - GroundSoilTop * ArtPx;
            float fillTop = top + ground.Height;
            int fillHeight = (int)(Main.screenHeight + ScreenMargin - fillTop);
            pass.Apply();
            for (float x = startX; x < Main.screenWidth; x += ground.Width)
            {
                sb.Draw(ground, new Vector2(x, top), opacity);
                if (fillHeight > 0)
                    sb.Draw(ground, new Rectangle((int)x, (int)fillTop, ground.Width, fillHeight), new Rectangle(0, ground.Height - 1, ground.Width, 1), opacity);
            }
        }

        // Озеро под ближним слоем: тёмное зеркало, в нём сам слой (данные — в сэмплер 3)
        private static void DrawWater(SpriteBatch sb, EffectParameterCollection p, EffectPass pass, GraphicsDevice device,
            Texture2D texture, in LayerInfo layer, float bottom, float startX, Vector2 camera, Color opacity)
        {
            float level = bottom - WaterRiseArtPx * ArtPx;
            var rect = new Vector4(-ScreenMargin, level, Main.screenWidth + ScreenMargin * 2f, Main.screenHeight + ScreenMargin - level);
            p["uRect"]?.SetValue(rect);
            p["uScroll"]?.SetValue(new Vector2(camera.X * layer.Closeness, 0f));
            p["uBaseY"]?.SetValue(level);
            p["uLayerStartX"]?.SetValue(startX);
            p["uWaterRise"]?.SetValue(WaterRiseArtPx * ArtPx);
            device.Textures[3] = texture;
            device.SamplerStates[3] = SamplerState.PointWrap;
            pass.Apply();
            sb.Draw(SoAVfx.Quad, new Rectangle((int)rect.X, (int)rect.Y, (int)rect.Z, (int)rect.W), opacity);
        }

        // Полоса тумана перед слоем: густая у подножия, вверх редеет клочьями
        private static void DrawMist(SpriteBatch sb, EffectParameterCollection p, EffectPass pass, in LayerInfo layer,
            float layerBottom, Vector2 camera, float time, float rainMist, Color opacity)
        {
            float baseY = layerBottom - MistBaseLift;
            float rectTop = Math.Max(-ScreenMargin, baseY - layer.MistBandPx * MistReach);
            float rectBottom = Main.screenHeight + ScreenMargin;
            if (rectTop >= rectBottom)
                return;

            var rect = new Vector4(-ScreenMargin, rectTop, Main.screenWidth + ScreenMargin * 2f, rectBottom - rectTop);
            float parallax = layer.Closeness * MistParallax;
            p["uRect"]?.SetValue(rect);
            p["uScroll"]?.SetValue(new Vector2(camera.X * parallax + time * MistDriftPx, camera.Y * parallax));
            p["uBaseY"]?.SetValue(baseY);
            p["uBand"]?.SetValue(layer.MistBandPx);
            p["uDensity"]?.SetValue(MathHelper.Clamp(layer.MistDensity * rainMist, 0f, 1f));
            pass.Apply();
            sb.Draw(SoAVfx.Quad, new Rectangle((int)rect.X, (int)rect.Y, (int)rect.Z, (int)rect.W), opacity);
        }

        private static float Snap(float value) => MathF.Floor(value / ArtPx) * ArtPx;

        private static float PositiveMod(float value, float modulus) => (value % modulus + modulus) % modulus;
    }
}
