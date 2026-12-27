using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoA.Common.Config;
using SoA.Common.Systems;
using SoA.Common.Systems.JungleLake;

namespace SoA.Common.Graphics.Atmosphere
{
    // Задник болота у деревни: шесть слоёв густого леса с параллаксом поверх ванильного фона
    // джунглей — горизонт в дымке, дальний джунглевый лес с бородами мха, стена джунглей под сплошным
    // пологом, дальние гиганты, ближние гиганты, прибрежные травы. Перед каждым слоем — полоса
    // тумана у его подножия. Дальние слои стоят на земле джунглей (полоса данных _Ground:
    // кочки, папоротник, корни от стволов, сырая почва с лужами — make_swamp_ground.py), ближние
    // гиганты и тростник — в озере: под ними тёмное зеркало с их отражением.
    // Слои — данные (тон, мох, блик), цвет даёт SwampBackdrop.fx по времени суток (SwampLook):
    // днём зелёный в дымке, на закате тёплый, ночью почти чёрный с лунной кромкой.
    // Рисуется перед стенами (до DoDraw_WallsAndBlacks): небо и фон уже лежат, а стены, блоки
    // и вода (у озера — заливка толщей, SwampWater.DrawLakeMurk) закроют всё, что ближе. Слои 0–3 — сгенерированы нейросеткой (pixelgen):
    // img2img поверх процедурных слоёв Docs/art_refs/swamp/make_swamp_backdrop.py
    // (~/Programs/pixelgen/tools/backdrop.py → to_layer.py, тот же формат данных); 2b — гиганты
    // обоих вариантов слоя 3, перетасованные и уменьшенные (tools/shuffle_raw.py); у подножия 2b
    // и 3 — подлесок из низа слоя 2, иначе между стволами виден плоский грунт слоя за ними.
    // Слои 0 (горизонт джунглей), 1 (дальний джунглевый лес: капоки, пальмы, сухостой), 2 (стена
    // джунглей под пологом, лианы) и 3 (гиганты в озере: мангры, фикус-душитель, капок, пальмы)
    // с 2026-11-13 рисуются в Docs/art_sources/SwampHorizon, SwampForest, SwampJungleWall и
    // SwampGiants (.aseprite),
    // их _Color выгружает build_swamp_layers.sh. Слой 4 — процедурный.
    // Данные слоёв 0–3 с 2026-12-27 считает Docs/art_refs/swamp/relief.py из тех же _Color (только читает):
    // солнце слева сверху, кроны бросают тень на стволы, стволы круглые, без зерна; 2b рисует giants.py
    // рядом: три витых гиганта (прежний рисунок — SwampLayer_2b_Color, в игру больше не идёт). Кора — свой цвет (Wood).
    // Позади гигантов 2b и 3 — задник-подлесок в настоящих цветах
    // (SwampUndergrowth, см. DrawUndergrowth). Слои неподвижны: движутся только туман и рябь воды.
    // Превью — preview_swamp.py (числа те же, математика — swamp_sim.py). Чистая косметика на клиенте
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
            public readonly Vector3 Wood;      // кора на свету: у коры и листвы разный цвет, тень общая
            public readonly float FogAmount;   // воздушная перспектива
            public readonly float MistDensity; // туман перед слоем; 0 — без него
            public readonly float MistBandPx;
            public readonly bool InWater;      // под слоем озеро; иначе — земля (_Ground)

            public LayerInfo(string texture, float closeness, int bottomTiles, Vector3 shadow, Vector3 lit, Vector3 moss, Vector3 wood,
                float fogAmount, float mistDensity, float mistBandPx, bool inWater)
            {
                Texture = texture;
                Closeness = closeness;
                BottomTiles = bottomTiles;
                Shadow = shadow;
                Lit = lit;
                Moss = moss;
                Wood = wood;
                FogAmount = fogAmount;
                MistDensity = mistDensity;
                MistBandPx = mistBandPx;
                InWater = inWater;
            }
        }

        private static readonly LayerInfo[] Layers =
        {
            new("SwampLayer_0", 0.10f, -7, new(0.33f, 0.43f, 0.40f), new(0.52f, 0.62f, 0.48f), new(0.56f, 0.61f, 0.53f), new(0.50f, 0.54f, 0.44f), 0.55f, 0f, 0f, false),
            new("SwampLayer_1", 0.22f, -4, new(0.14f, 0.25f, 0.23f), new(0.43f, 0.56f, 0.33f), new(0.58f, 0.63f, 0.50f), new(0.48f, 0.45f, 0.34f), 0.34f, 0.55f, 200f, false),
            new("SwampLayer_2", 0.38f, -1, new(0.05f, 0.12f, 0.10f), new(0.34f, 0.48f, 0.20f), new(0.50f, 0.55f, 0.42f), new(0.40f, 0.34f, 0.22f), 0.17f, 0.46f, 180f, false),
            new("SwampLayer_2b", 0.47f, 0, new(0.04f, 0.09f, 0.075f), new(0.29f, 0.42f, 0.17f), new(0.43f, 0.48f, 0.36f), new(0.33f, 0.27f, 0.17f), 0.12f, 0.40f, 165f, false),
            new("SwampLayer_3", 0.56f, 1, new(0.018f, 0.052f, 0.048f), new(0.28f, 0.41f, 0.12f), new(0.40f, 0.44f, 0.33f), new(0.35f, 0.27f, 0.155f), 0.06f, 0.36f, 150f, true),
            new("SwampLayer_4", 0.74f, 3, new(0.012f, 0.034f, 0.03f), new(0.11f, 0.19f, 0.075f), new(0.25f, 0.30f, 0.20f), new(0.11f, 0.10f, 0.055f), 0.02f, 0.30f, 110f, true),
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

        // Подлесок (SwampUndergrowth, Docs/art_sources/SwampUndergrowth.aseprite →
        // Docs/art_refs/swamp/build_undergrowth.sh): болото в глубину — дальний берег в дымке,
        // пни, коряга, вода между кочками и стена папоротников спереди. Это отдельный задник
        // позади двух слоёв чистых деревьев — гигантов 2b и 3: рисуется после стены джунглей
        // (слой 2), до тумана и стволов 2b, и заменяет 2b голую землю. Едет со слоем 2b. Ниже
        // картинки повторяются её нижние ряды (каждый повтор сдвинут вбок, шов нарисован под
        // этот сдвиг) и темнеют вглубь — вместо плоской заливки, когда камера высоко над озером
        private const int UndergrowthLayer = 3;          // слой 2b: задник — сразу позади него
        private const int UndergrowthFootRow = 156;      // арт-ряд картинки, где стоят подножия гигантов
        private const int UndergrowthBandRows = 30;      // столько нижних арт-рядов повторяются вниз
        private const int UndergrowthBandShift = 233;    // сдвиг каждого повтора вправо, арт-пикселей
        private const float UndergrowthTone = 0.85f;     // картинка светлее слоёв-данных: днём столько света
        private const float UndergrowthFog = 0.08f;      // своя дымка уже нарисована — туман слоя слабее
        private const float UndergrowthDeepLen = 420f;   // px ниже картинки, где тень зарослей полная
        private const float UndergrowthDeepMul = 0.45f;
        // Туман 2b ложится до подлеска: у картинки своя дымка, вдаль гуще, и второй слой тумана
        // поверх резал её надвое — сверху от подножия мутно, снизу чётко. Подножия гигантов тонут
        // в тонкой полосе дымки поверх стволов, последний (сплошной) ряд слоя над подлеском не
        // рисуется — срез корней не читается линией
        private const float FootMistLift = 6f;           // px над низом слоя
        private const float FootMistBand = 26f;          // px вверх и вниз от подножия
        private const float FootMistDensity = 0.42f;

        private static readonly RasterizerState ClipRasterizer = new() { CullMode = CullMode.None, ScissorTestEnable = true };

        private static Asset<Texture2D>[] _layers;
        private static Asset<Texture2D>[] _ground;      // земля под дальними слоями (null у слоёв в воде)
        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _noise;
        private static Asset<Texture2D> _undergrowth;

        public override void Load()
        {
            if (Main.dedServ)
                return;

            _layers = new Asset<Texture2D>[Layers.Length];
            _ground = new Asset<Texture2D>[Layers.Length];
            for (int i = 0; i < Layers.Length; i++)
            {
                string path = "SoA/Common/Backgrounds/Swamp/" + Layers[i].Texture;
                _layers[i] = ModContent.Request<Texture2D>(path);
                if (!Layers[i].InWater)
                    _ground[i] = ModContent.Request<Texture2D>(path + "_Ground");
            }
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/SwampBackdrop");
            _noise = ModContent.Request<Texture2D>("SoA/Assets/Textures/Vfx/SwampNoise");
            _undergrowth = ModContent.Request<Texture2D>("SoA/Common/Backgrounds/Swamp/SwampUndergrowth");
            On_Main.DoDraw_WallsAndBlacks += DrawBeforeWalls;
        }

        public override void Unload()
        {
            _layers = null;
            _ground = null;
            _effect = null;
            _noise = null;
            _undergrowth = null;
        }

        private static void DrawBeforeWalls(On_Main.orig_DoDraw_WallsAndBlacks orig, Main self)
        {
            // «Фон: выкл.» в настройках видео прячет и наш лес, как ванильные задники
            if (Main.BackgroundEnabled && SwampAtmosphere.IsActive && JungleLakeWorldData.Exists && SoAClientConfig.Instance.SwampBackdrop && Ready())
                DrawLayers(Main.spriteBatch);
            // Толща озера закрывает задник: сквозь мутную воду видно то, что в ней, а не лес
            SwampWater.DrawLakeMurk(Main.spriteBatch);
            orig(self);
        }

        private static bool Ready()
        {
            if (_layers == null || !_effect.IsLoaded || !_noise.IsLoaded || !_undergrowth.IsLoaded)
                return false;
            for (int i = 0; i < _layers.Length; i++)
            {
                if (!_layers[i].IsLoaded || _ground[i]?.IsLoaded == false)
                    return false;
            }
            return true;
        }

        private static void DrawLayers(SpriteBatch sb)
        {
            Effect effect = _effect.Value;
            EffectParameterCollection p = effect.Parameters;
            EffectPass layerPass = effect.CurrentTechnique.Passes["LayerPass"];
            EffectPass mistPass = effect.CurrentTechnique.Passes["MistPass"];
            EffectPass waterPass = effect.CurrentTechnique.Passes["WaterPass"];
            EffectPass colorPass = effect.CurrentTechnique.Passes["ColorPass"];

            SwampLook look = SwampAtmosphere.Look;
            float presence = SwampAtmosphere.Presence;
            float time = Main.GlobalTimeWrappedHourly;
            float rainMist = 1f + 0.4f * SwampAtmosphere.Rain;
            Color opacity = Color.White * presence;

            GraphicsDevice device = Main.graphics.GraphicsDevice;
            if (!TryClipAboveCaves(device, out Rectangle clip))
                return;

            Rectangle previousScissor = device.ScissorRectangle;
            sb.End();
            device.ScissorRectangle = clip;
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointWrap,
                DepthStencilState.None, ClipRasterizer, null, Main.Transform);
            device.Textures[1] = _noise.Value;
            device.SamplerStates[1] = SamplerState.LinearWrap;

            p["uFog"]?.SetValue(look.Fog);
            p["uRim"]?.SetValue(look.Rim);
            p["uTime"]?.SetValue(time);
            Vector3 waterLight = look.Light * look.Tint;
            p["uWaterTop"]?.SetValue(WaterTop * waterLight);
            p["uWaterDeep"]?.SetValue(WaterDeep * waterLight);
            p["uMirror"]?.SetValue(WaterMirror * (1f - RainBreaksMirror * SwampAtmosphere.Rain));

            Vector2 half = new(Main.screenWidth / 2f, Main.screenHeight / 2f);
            Vector2 camera = Main.screenPosition + half;
            float waterY = JungleLakeWorldData.WaterTopY * 16f;
            // Слои в воде стоят на настоящем уровне озера (он бывает на тайл ниже WaterTopY)
            float lakeY = SwampWaterSurface.LevelPx > 0f ? SwampWaterSurface.LevelPx : waterY + 16f;

            // Вода ближнего слоя непрозрачна до низа кадра: всё, что позади неё, режем по её кромке —
            // туман и дальние слои ложились под неё полными экранами впустую
            Rectangle behindWater = clip;
            if (presence >= 1f && Main.LocalPlayer.gravDir > 0f)
            {
                float level = LayerBottom(Layers[^1], half, camera, waterY, lakeY) - WaterRiseArtPx * ArtPx;
                int edge = (int)MathF.Ceiling(Vector2.Transform(new Vector2(0f, level), Main.Transform).Y) + 2;
                behindWater.Height = Math.Clamp(edge - clip.Y, 0, clip.Height);
                device.ScissorRectangle = behindWater;
            }

            for (int i = 0; i < Layers.Length; i++)
            {
                LayerInfo layer = Layers[i];
                Texture2D texture = _layers[i].Value;

                float bottom = LayerBottom(layer, half, camera, waterY, lakeY);
                float top = bottom - texture.Height;
                float startX = Snap(-PositiveMod(camera.X * layer.Closeness, texture.Width));

                if (layer.MistDensity > 0f)
                    DrawMist(sb, p, mistPass, layer, bottom - MistBaseLift, layer.MistBandPx, layer.MistDensity,
                        0f, camera, time, rainMist, opacity);

                // Подлесок-задник — позади гигантов
                bool undergrowth = i == UndergrowthLayer;
                if (undergrowth)
                    DrawUndergrowth(sb, p, colorPass, _undergrowth.Value, layer, bottom, camera, look, opacity);

                if (top > Main.screenHeight + ScreenMargin)
                    continue;

                float fogAmount = MathHelper.Clamp(layer.FogAmount * (1f + 0.3f * SwampAtmosphere.Rain), 0f, 1f);
                p["uShadow"]?.SetValue(layer.Shadow * look.Light * look.Tint);
                p["uLit"]?.SetValue(layer.Lit * look.Light * look.Tint);
                p["uMoss"]?.SetValue(layer.Moss * look.Light * look.Tint);
                p["uWood"]?.SetValue(layer.Wood * look.Light * look.Tint);
                p["uFogAmount"]?.SetValue(fogAmount);
                p["uTexSize"]?.SetValue(texture.Size());
                layerPass.Apply();
                var source = new Rectangle(0, 0, texture.Width, texture.Height - (undergrowth ? (int)ArtPx : 0));
                for (float x = startX; x < Main.screenWidth; x += texture.Width)
                    sb.Draw(texture, new Vector2(x, top), source, opacity);

                if (undergrowth)
                    DrawMist(sb, p, mistPass, layer, bottom - FootMistLift, FootMistBand, FootMistDensity,
                        FootMistBand, camera, time, rainMist, opacity);

                // Пол гигантов 2b — подлесок позади них: своя земля закрыла бы его
                if (bottom >= Main.screenHeight + ScreenMargin || undergrowth)
                    continue;

                // Ниже слоя до низа кадра: под слоем не просвечивает небо
                if (i == Layers.Length - 1)
                    device.ScissorRectangle = clip;
                if (layer.InWater)
                    DrawWater(sb, p, waterPass, device, texture, layer, bottom, startX, camera, opacity);
                else
                    DrawGround(sb, layerPass, _ground[i].Value, bottom, startX, opacity);
            }

            sb.End();
            device.ScissorRectangle = previousScissor;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
        }

        // Ниже поверхности мира фон — пещерный: ванильный чёрный слой (Main.DrawBlack) кончается на
        // worldSurface + 1, и задник, дойдя досюда, встал бы вместо тьмы полосой во весь кадр.
        // Режем ножницами в пикселях цели: через Main.Transform (зум, перевёрнутая гравитация)
        // Округляем внутрь: при дробном зуме чернота не закрывает неполный пиксель на границе,
        // и задник светил бы из-под неё тонкой линией сквозь породу. Под срезом — пещерный фон
        internal static bool TryClipAboveCaves(GraphicsDevice device, out Rectangle clip)
        {
            float edge = (int)(Main.worldSurface + 1) * 16f - Main.screenPosition.Y;
            float a = Vector2.Transform(new Vector2(0f, -ScreenMargin * 16f), Main.Transform).Y;
            float b = Vector2.Transform(new Vector2(0f, edge), Main.Transform).Y;
            int top = (int)MathF.Ceiling(Math.Min(a, b));
            int bottom = (int)MathF.Floor(Math.Max(a, b));
            Rectangle viewport = device.Viewport.Bounds;
            clip = Rectangle.Intersect(new Rectangle(viewport.X, top, viewport.Width, bottom - top), viewport);
            return edge > 0f && clip.Height > 0;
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

        // Параллакс: слой сдвигается на долю Closeness от движения камеры. Слои в воде — только
        // вбок: по высоте их вода прибита к зеркалу озера, иначе с камерой над озером она вставала
        // над настоящей водой вторым слоем. Координаты кратны арт-пикселю — пиксели слоя не дрожат
        private static float LayerBottom(in LayerInfo layer, Vector2 half, Vector2 camera, float waterY, float lakeY)
        {
            float anchorY = (layer.InWater ? lakeY : waterY) + layer.BottomTiles * 16f;
            return Snap(half.Y + (anchorY - camera.Y) * (layer.InWater ? 1f : layer.Closeness));
        }

        // Подлесок: картинка стоит рядом UndergrowthFootRow на подножии слоя и едет с ним; ниже неё
        // до низа кадра повторяются её нижние ряды, каждый повтор сдвинут вправо
        private static void DrawUndergrowth(SpriteBatch sb, EffectParameterCollection p, EffectPass pass, Texture2D texture,
            in LayerInfo layer, float bottom, Vector2 camera, in SwampLook look, Color opacity)
        {
            float top = bottom - UndergrowthFootRow * ArtPx;
            if (top > Main.screenHeight + ScreenMargin)
                return;

            float imageBottom = top + texture.Height;
            float startX = Snap(-PositiveMod(camera.X * layer.Closeness, texture.Width));
            p["uColorMul"]?.SetValue(UndergrowthTone * look.Light * look.Tint);
            p["uFogAmount"]?.SetValue(MathHelper.Clamp(UndergrowthFog * (1f + 0.3f * SwampAtmosphere.Rain), 0f, 1f));
            p["uDeepLen"]?.SetValue(UndergrowthDeepLen);
            p["uDeepMul"]?.SetValue(UndergrowthDeepMul);
            p["uDepthA"]?.SetValue(top - imageBottom);
            p["uDepthB"]?.SetValue((float)texture.Height);
            pass.Apply();
            for (float x = startX; x < Main.screenWidth; x += texture.Width)
                sb.Draw(texture, new Vector2(x, top), opacity);

            int bandHeight = (int)(UndergrowthBandRows * ArtPx);
            var band = new Rectangle(0, texture.Height - bandHeight, texture.Width, bandHeight);
            for (int k = 1; ; k++)
            {
                float y = imageBottom + (k - 1) * bandHeight;
                if (y >= Main.screenHeight + ScreenMargin)
                    break;
                // Глубина пикселя: его y кадра минус низ картинки (uv.y — по всей текстуре)
                p["uDepthA"]?.SetValue(y - band.Y - imageBottom);
                pass.Apply();
                float x0 = startX + PositiveMod(k * UndergrowthBandShift * ArtPx, texture.Width) - texture.Width;
                for (float x = x0; x < Main.screenWidth; x += texture.Width)
                    sb.Draw(texture, new Vector2(x, y), band, opacity);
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

        // Полоса тумана перед слоем: густая у подножия, вверх редеет клочьями. below > 0 — и вниз
        // от подножия редеет на такой длине, иначе сплошная до низа кадра
        private static void DrawMist(SpriteBatch sb, EffectParameterCollection p, EffectPass pass, in LayerInfo layer,
            float baseY, float bandPx, float density, float below, Vector2 camera, float time, float rainMist, Color opacity)
        {
            float rectTop = Math.Max(-ScreenMargin, baseY - bandPx * MistReach);
            float rectBottom = below > 0f ? Math.Min(Main.screenHeight + ScreenMargin, baseY + below * MistReach)
                : Main.screenHeight + ScreenMargin;
            if (rectTop >= rectBottom)
                return;

            var rect = new Vector4(-ScreenMargin, rectTop, Main.screenWidth + ScreenMargin * 2f, rectBottom - rectTop);
            float parallax = layer.Closeness * MistParallax;
            p["uRect"]?.SetValue(rect);
            p["uScroll"]?.SetValue(new Vector2(camera.X * parallax + time * MistDriftPx, camera.Y * parallax));
            p["uBaseY"]?.SetValue(baseY);
            p["uBand"]?.SetValue(bandPx);
            p["uBelow"]?.SetValue(below);
            p["uDensity"]?.SetValue(MathHelper.Clamp(density * rainMist, 0f, 1f));
            pass.Apply();
            sb.Draw(SoAVfx.Quad, new Rectangle((int)rect.X, (int)rect.Y, (int)rect.Z, (int)rect.W), opacity);
        }

        private static float Snap(float value) => MathF.Floor(value / ArtPx) * ArtPx;

        private static float PositiveMod(float value, float modulus) => (value % modulus + modulus) % modulus;
    }
}
