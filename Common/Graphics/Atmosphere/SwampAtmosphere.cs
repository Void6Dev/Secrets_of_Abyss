using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Graphics.Effects;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using SoA.Common.Config;
using SoA.Common.Systems.JungleLake;

namespace SoA.Common.Graphics.Atmosphere
{
    // Вид болота в данный час: туман, свет на заднике, грейд и лучи. Значения — для полудня,
    // заката и ночи, между ними смешиваются по высоте солнца (SwampAtmosphere.Look)
    public struct SwampLook
    {
        public Vector3 Fog;         // туман: дымка, полосы на заднике, растворение дальних слоёв
        public Vector3 Rim;         // блик по кромке листвы на заднике
        public float Light;         // яркость слоёв задника
        public Vector3 Tint;        // оттенок света на слоях
        public Vector3 Lift;        // куда грейд уводит тени
        public Vector3 Grade;       // множитель цвета грейда
        public Vector3 RayColor;
        public float Rays;          // сила лучей сквозь полог

        public static SwampLook Lerp(in SwampLook a, in SwampLook b, float t) => new()
        {
            Fog = Vector3.Lerp(a.Fog, b.Fog, t),
            Rim = Vector3.Lerp(a.Rim, b.Rim, t),
            Light = MathHelper.Lerp(a.Light, b.Light, t),
            Tint = Vector3.Lerp(a.Tint, b.Tint, t),
            Lift = Vector3.Lerp(a.Lift, b.Lift, t),
            Grade = Vector3.Lerp(a.Grade, b.Grade, t),
            RayColor = Vector3.Lerp(a.RayColor, b.RayColor, t),
            Rays = MathHelper.Lerp(a.Rays, b.Rays, t),
        };
    }

    // Болото у деревни на сваях: насколько игрок «внутри» него и какой сейчас вид. Сама ничего
    // не рисует — это читают дымка (SwampHazeFx), задник (SwampBackdrop) и живность (SwampAmbience).
    // Подобрано на офлайн-превью Docs/art_refs/swamp/preview_swamp.py — числа там те же.
    // Только под открытым небом (SwampSurface): в пещере у озера болота нет. Только клиент
    public class SwampAtmosphere : ModSystem
    {
        private static readonly SwampLook Noon = new()
        {
            Fog = new(0.60f, 0.70f, 0.58f), Rim = new(0.22f, 0.23f, 0.10f), Light = 1f, Tint = Vector3.One,
            Lift = new(0.05f, 0.10f, 0.07f), Grade = new(0.86f, 1.04f, 0.80f),
            RayColor = new(1f, 0.95f, 0.72f), Rays = 0.55f,
        };

        private static readonly SwampLook Dusk = new()
        {
            Fog = new(0.66f, 0.56f, 0.42f), Rim = new(0.45f, 0.22f, 0.07f), Light = 0.78f, Tint = new(1.15f, 0.9f, 0.7f),
            Lift = new(0.08f, 0.07f, 0.06f), Grade = new(1f, 0.95f, 0.78f),
            RayColor = new(1f, 0.68f, 0.38f), Rays = 0.45f,
        };

        private static readonly SwampLook Night = new()
        {
            Fog = new(0.07f, 0.115f, 0.12f), Rim = new(0.06f, 0.09f, 0.13f), Light = 0.17f, Tint = new(0.55f, 0.85f, 1f),
            Lift = new(0.012f, 0.03f, 0.03f), Grade = new(0.8f, 1f, 1f),
            RayColor = new(0.6f, 0.7f, 1f), Rays = 0f,
        };

        private const int VillageMarginTiles = 60;     // от краёв озера — полная сила
        private const float FadeTiles = 50f;           // дальше гаснет за столько тайлов
        private const int SkyLimitTiles = 140;         // выше озера на столько тайлов — уже небо
        private const float SkyFadeTiles = 40f;
        private const float BuriedFadeStart = 1f;      // голова под землёй на столько тайлов — начинает гаснуть
        private const float BuriedFadeEnd = 6f;
        private const float PresenceStep = 0.015f;     // вход/выход ~ секунда
        private const float TwilightNightShare = 0.1f; // доля ночи в начале и в конце, где ещё сумерки

        // 0..1: игрок в болоте (под открытым небом у деревни)
        public static float Presence { get; private set; }

        // 0..1: насколько день (0 — ночь)
        public static float Daylight { get; private set; } = 1f;

        // 0..1: дождь
        public static float Rain { get; private set; }

        public static SwampLook Look { get; private set; } = Noon;

        // Ползунок «Атмосфера болота» в конфиге
        public static float Strength => SoAClientConfig.Instance.SwampAtmosphere / 100f;

        public static bool IsActive => Presence > 0.001f;

        public override void OnWorldUnload()
        {
            Presence = 0f;
            SwampSurface.Reset();
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            Player player = Main.LocalPlayer;
            float target = player.active && JungleLakeWorldData.Exists ? PresenceAt(player) : 0f;
            Presence = target > Presence ? Math.Min(Presence + PresenceStep, target) : Math.Max(Presence - PresenceStep, target);

            UpdateLook();
        }

        private static float PresenceAt(Player player)
        {
            Point tile = (player.Center - new Vector2(0f, 12f * player.gravDir)).ToTileCoordinates();
            int left = JungleLakeWorldData.LeftX, right = JungleLakeWorldData.RightX;
            float outside = tile.X < left ? left - tile.X : tile.X > right ? tile.X - right : 0f;
            float horizontal = 1f - MathHelper.Clamp((outside - VillageMarginTiles) / FadeTiles, 0f, 1f);
            float sky = 1f - MathHelper.Clamp((JungleLakeWorldData.WaterTopY - SkyLimitTiles - tile.Y) / SkyFadeTiles, 0f, 1f);
            if (horizontal * sky <= 0f)
                return 0f;

            // Голова под землёй или под водой — болота не видно
            float buried = tile.Y - SwampSurface.At(tile.X);
            float open = 1f - MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((buried - BuriedFadeStart) / (BuriedFadeEnd - BuriedFadeStart), 0f, 1f));
            return horizontal * sky * open;
        }

        // Высота солнца: полдень — Noon, у горизонта — Dusk, ночь — Night. В начале и конце ночи
        // ещё догорают сумерки
        private static void UpdateLook()
        {
            float progress = (float)(Main.time / (Main.dayTime ? Main.dayLength : Main.nightLength));
            float duskness;
            float daylight;
            if (Main.dayTime)
            {
                float sun = (float)Math.Sin(progress * Math.PI);
                daylight = MathHelper.Lerp(0.35f, 1f, MathHelper.SmoothStep(0f, 1f, Math.Min(sun / 0.45f, 1f)));
                duskness = 1f - MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((sun - 0.05f) / 0.3f, 0f, 1f));
            }
            else
            {
                float edge = Math.Min(progress, 1f - progress) / TwilightNightShare;
                daylight = 0.35f * (1f - MathHelper.SmoothStep(0f, 1f, Math.Min(edge, 1f)));
                duskness = 1f;
            }

            Rain = MathHelper.Clamp(Main.cloudAlpha, 0f, 1f);
            Daylight = daylight;
            SwampLook sunLook = SwampLook.Lerp(Noon, Dusk, duskness);
            Look = SwampLook.Lerp(Night, sunLook, daylight);
        }
    }

    // Где кончается открытое небо: в каждой колонке — первая настоящая земля или зеркало воды
    // сверху. Тонкое (крыша, помост, пол хижины на сваях, ветка) не считается: под ним тот же
    // воздух болота. Висящее высоко над озером (летающий остров, крона живого махагона из
    // листвы-блоков) тоже: под ним снова воздух, а не пещера. Колонки кэшируются и
    // пересчитываются раз в RefreshTicks — рельеф меняется редко
    public static class SwampSurface
    {
        private const int ScanUpTiles = 220;           // от зеркала озера вверх начинаем искать
        private const int ScanDepthTiles = 480;
        private const int RefreshTicks = 90;
        private const int MinWater = 64;               // столько жидкости в тайле — уже зеркало
        private const int FloatAboveLakeTiles = 12;    // выше озера толстый слой может висеть...
        private const int FloatGapTiles = 10;          // ...если под ним столько воздуха подряд
        private const int FloatSearchTiles = 60;       // просвет ищем в пределах стольких тайлов

        private static int[] _surface;
        private static uint[] _stamp;                  // тик пересчёта + 1; 0 — не считали

        public static void Reset()
        {
            _surface = null;
            _stamp = null;
        }

        public static int At(int x)
        {
            if (_surface == null || _surface.Length != Main.maxTilesX)
            {
                _surface = new int[Main.maxTilesX];
                _stamp = new uint[Main.maxTilesX];
            }

            x = Math.Clamp(x, 0, Main.maxTilesX - 1);
            uint now = Main.GameUpdateCount + 1;
            if (_stamp[x] == 0 || now - _stamp[x] > RefreshTicks)
            {
                _surface[x] = Scan(x);
                _stamp[x] = now;
            }
            return _surface[x];
        }

        private static int Scan(int x)
        {
            int top = Math.Max(10, JungleLakeWorldData.WaterTopY - ScanUpTiles);
            int bottom = Math.Min(Main.maxTilesY - 12, top + ScanDepthTiles);
            for (int y = top; y < bottom; y++)
            {
                Tile tile = Main.tile[x, y];
                if (IsSolid(tile))
                {
                    if (!IsSolid(Main.tile[x, y + 2]) || !IsSolid(Main.tile[x, y + 4]))
                        continue;
                    // Висящее — летающий остров, крона живого дерева: под ним снова воздух
                    int below = y < JungleLakeWorldData.WaterTopY - FloatAboveLakeTiles ? OpenRunBelow(x, y, bottom) : -1;
                    if (below < 0)
                        return y;
                    y = below;
                    continue;
                }
                if (tile.LiquidAmount >= MinWater)
                    return y;
            }
            return bottom;
        }

        // Конец первого просвета в FloatGapTiles открытых тайлов под слоем, что начинается на y;
        // -1 — просвета нет, это земля
        private static int OpenRunBelow(int x, int y, int bottom)
        {
            int run = 0;
            for (int yy = y + 1; yy < Math.Min(bottom, y + FloatSearchTiles); yy++)
            {
                Tile tile = Main.tile[x, yy];
                bool open = !IsSolid(tile) && tile.LiquidAmount < MinWater;
                run = open ? run + 1 : 0;
                if (run >= FloatGapTiles)
                    return yy;
            }
            return -1;
        }

        private static bool IsSolid(Tile tile)
            => tile.HasTile && !tile.IsActuated && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];
    }

    // Экранная дымка болота (SwampHaze.fx): грейд, туман по рельефу, лучи, виньетка
    public class SwampHazeFx : ModSystem
    {
        public const string FilterKey = "SoA:SwampHaze";

        private const float LiftAmount = 0.14f;
        private const float GradeStrength = 0.6f;
        private const float Darken = 0.18f;
        private const float FogDensity = 0.48f;
        private const float GroundMistTiles = 5f;
        private const float Vignette = 0.22f;
        private const float RainFog = 0.5f;            // в дождь туман гуще на столько
        private const float RainDarken = 0.08f;

        public override void Load()
        {
            if (Main.dedServ)
                return;

            var shader = new SwampHazeShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/SwampHaze", AssetRequestMode.ImmediateLoad), "HazePass");
            Filters.Scene[FilterKey] = new Filter(shader, EffectPriority.Medium);
        }

        public override void Unload()
        {
            SwampHazeShaderData.DisposeMask();
        }

        // Иначе фильтр переезжает включённым в следующий загруженный мир
        public override void OnWorldUnload()
        {
            if (!Main.dedServ && Filters.Scene[FilterKey]?.IsActive() == true)
                Filters.Scene.Deactivate(FilterKey);
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            Filter filter = Filters.Scene[FilterKey];
            float opacity = SwampAtmosphere.Presence * SwampAtmosphere.Strength;
            if (opacity <= 0.001f)
            {
                if (filter.IsActive())
                    Filters.Scene.Deactivate(FilterKey);
                return;
            }

            if (!filter.IsActive())
                Filters.Scene.Activate(FilterKey);

            SwampLook look = SwampAtmosphere.Look;
            float rain = SwampAtmosphere.Rain;
            ScreenShaderData shader = filter.GetShader()
                .UseColor(look.Fog)
                .UseSecondaryColor(look.RayColor)
                .UseIntensity(GradeStrength)
                .UseOpacity(opacity);

            EffectParameterCollection parameters = shader.Shader.Parameters;
            parameters["uLift"]?.SetValue(look.Lift);
            parameters["uLiftAmount"]?.SetValue(LiftAmount);
            parameters["uGrade"]?.SetValue(look.Grade);
            parameters["uDarken"]?.SetValue(Darken + RainDarken * rain);
            parameters["uFogDensity"]?.SetValue(FogDensity * (1f + RainFog * rain));
            parameters["uGroundMistTiles"]?.SetValue(GroundMistTiles);
            parameters["uRays"]?.SetValue(look.Rays * (1f - rain));
            parameters["uVignette"]?.SetValue(Vignette);
        }
    }

    // Видимую часть мира и маску неба ставим в момент отрисовки, а не в тике: камера двигается
    // уже после обновления, и туман из тика отставал бы на кадр — съезжал бы на ходу.
    // Маска — тексель на тайл: R — туман (в грунт гаснет за FogFadeTiles), G — высота над
    // землёй до MaskHeightTiles, B — грейд (гаснет за GradeFadeTiles: цвет уходит в землю
    // плавно, без полосы по линии поверхности). В доме ослаблено. Маска размывается
    // (BlurPasses x BlurRadius) — на обрывах, краях ям и стенах домов нет ступенек
    public class SwampHazeShaderData : ScreenShaderData
    {
        private const int MarginTiles = 8;             // запас под размытие
        private const float FogFadeTiles = 8f;         // туман заходит в грунт на столько тайлов
        private const float GradeFadeTiles = 24f;      // грейд — гораздо глубже и мягче
        private const int BlurRadius = 2;
        private const int BlurPasses = 2;
        private const float IndoorFactor = 0.45f;      // под крышей со стеной туман слабее
        private const float MaskHeightTiles = 32f;     // = MaskHeightTiles в SwampHaze.fx
        private const int MaskSampler = 1;
        private const int NoiseSampler = 2;

        private static Texture2D _mask;
        private static Color[] _pixels = Array.Empty<Color>();
        private static float[] _fog = Array.Empty<float>();
        private static float[] _grade = Array.Empty<float>();
        private static float[] _height = Array.Empty<float>();
        private static float[] _scratch = Array.Empty<float>();
        private static Asset<Texture2D> _noise;

        public SwampHazeShaderData(Asset<Effect> shader, string passName) : base(shader, passName)
        {
        }

        public static void DisposeMask()
        {
            Texture2D mask = _mask;
            _mask = null;
            _noise = null;
            if (mask != null)
                Main.QueueMainThreadAction(mask.Dispose);
        }

        public override void Apply()
        {
            Vector2 screenPixels = new(Main.screenWidth, Main.screenHeight);
            Vector2 worldViewSize = screenPixels / Main.GameViewMatrix.Zoom;
            Vector2 worldTopLeft = Main.screenPosition + (screenPixels - worldViewSize) / 2f;

            Point origin = new((int)(worldTopLeft.X / 16f) - MarginTiles, (int)(worldTopLeft.Y / 16f) - MarginTiles);
            int width = (int)(worldViewSize.X / 16f) + MarginTiles * 2 + 1;
            int height = (int)(worldViewSize.Y / 16f) + MarginTiles * 2 + 1;
            FillMask(origin, width, height);

            EffectParameterCollection parameters = Shader.Parameters;
            parameters["uWorldTopLeft"]?.SetValue(worldTopLeft);
            parameters["uWorldViewSize"]?.SetValue(worldViewSize);
            parameters["uMaskOriginTiles"]?.SetValue(origin.ToVector2());
            parameters["uMaskSizeTiles"]?.SetValue(new Vector2(width, height));
            base.Apply();

            _noise ??= ModContent.Request<Texture2D>("SoA/Assets/Textures/Swamp/SwampNoise", AssetRequestMode.ImmediateLoad);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[MaskSampler] = _mask;
            device.SamplerStates[MaskSampler] = SamplerState.LinearClamp;
            device.Textures[NoiseSampler] = _noise.Value;
            device.SamplerStates[NoiseSampler] = SamplerState.LinearWrap;
        }

        private static void FillMask(Point origin, int width, int height)
        {
            int count = width * height;
            if (_mask == null || _mask.IsDisposed || _mask.Width != width || _mask.Height != height)
            {
                _mask?.Dispose();
                _mask = new Texture2D(Main.graphics.GraphicsDevice, width, height);
                _pixels = new Color[count];
                _fog = new float[count];
                _grade = new float[count];
                _height = new float[count];
                _scratch = new float[count];
            }

            for (int x = 0; x < width; x++)
            {
                int tileX = Math.Clamp(origin.X + x, 0, Main.maxTilesX - 1);
                int surface = SwampSurface.At(tileX);
                for (int y = 0; y < height; y++)
                {
                    int i = y * width + x;
                    int tileY = origin.Y + y;
                    float under = tileY - surface;
                    float fog = Fade(under, FogFadeTiles);
                    float grade = Fade(under, GradeFadeTiles);
                    if (under < 0f && WorldGen.InWorld(tileX, tileY) && Main.tile[tileX, tileY].WallType != 0)
                        fog *= IndoorFactor;
                    _fog[i] = fog;
                    _grade[i] = grade;
                    _height[i] = MathHelper.Clamp(-under / MaskHeightTiles, 0f, 1f);
                }
            }

            for (int pass = 0; pass < BlurPasses; pass++)
            {
                Blur(_fog, width, height);
                Blur(_grade, width, height);
                Blur(_height, width, height);
            }

            for (int i = 0; i < count; i++)
                _pixels[i] = new Color(_fog[i], _height[i], _grade[i], 1f);
            _mask.SetData(_pixels);
        }

        // Над землёй 1, в грунт плавно гаснет за depth тайлов
        private static float Fade(float under, float depth)
            => under <= 0f ? 1f : 1f - MathHelper.SmoothStep(0f, 1f, Math.Min(under / depth, 1f));

        // Раздельное размытие ящиком: по горизонтали, затем по вертикали
        private static void Blur(float[] values, int width, int height)
        {
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    float sum = 0f;
                    int n = 0;
                    for (int k = Math.Max(0, x - BlurRadius); k <= Math.Min(width - 1, x + BlurRadius); k++, n++)
                        sum += values[row + k];
                    _scratch[row + x] = sum / n;
                }
            }
            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    float sum = 0f;
                    int n = 0;
                    for (int k = Math.Max(0, y - BlurRadius); k <= Math.Min(height - 1, y + BlurRadius); k++, n++)
                        sum += _scratch[k * width + x];
                    values[y * width + x] = sum / n;
                }
            }
        }
    }
}
