using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Graphics.Effects;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Config;
using SoADev.Common.Systems;
using SoADev.Common.Systems.JungleLake;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Вид болота в данный час: туман, свет на заднике, грейд, лучи и туман над водой. Значения —
    // для полудня, рассвета, заката и ночи, между ними смешиваются по высоте солнца
    // (SwampAtmosphere.Look)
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
        public float RayLength;     // px: за столько луч гаснет книзу — утром и вечером длинные
        public float WaterMist;     // туман, стелющийся над зеркалом озера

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
            RayLength = MathHelper.Lerp(a.RayLength, b.RayLength, t),
            WaterMist = MathHelper.Lerp(a.WaterMist, b.WaterMist, t),
        };
    }

    // Болото у деревни на сваях: насколько игрок «внутри» него и какой сейчас вид. Сама ничего
    // не рисует — это читают дымка (SwampHazeFx), задник (SwampBackdrop) и живность (SwampAmbience).
    // Подобрано на офлайн-превью Docs/art_refs/swamp/preview_swamp.py — числа там те же.
    // Только под открытым небом (SwampSurface): в пещере у озера болота нет. Только клиент
    public class SwampAtmosphere : ModSystem
    {
        // Полдень: лучи короткие и бледные, над водой лёгкая дымка
        private static readonly SwampLook Noon = new()
        {
            Fog = new(0.60f, 0.70f, 0.58f), Rim = new(0.22f, 0.23f, 0.10f), Light = 1f, Tint = Vector3.One,
            Lift = new(0.05f, 0.10f, 0.07f), Grade = new(0.86f, 1.04f, 0.80f),
            RayColor = new(1f, 0.97f, 0.84f), Rays = 0.42f, RayLength = 340f, WaterMist = 0.22f,
        };

        // Рассвет: холоднее заката, лучи длинные, над водой густой туман
        private static readonly SwampLook Dawn = new()
        {
            Fog = new(0.70f, 0.66f, 0.56f), Rim = new(0.40f, 0.28f, 0.14f), Light = 0.78f, Tint = new(1.08f, 0.96f, 0.82f),
            Lift = new(0.08f, 0.07f, 0.06f), Grade = new(1f, 0.95f, 0.78f),
            RayColor = new(1f, 0.8f, 0.55f), Rays = 0.62f, RayLength = 1100f, WaterMist = 1f,
        };

        // Закат: тёплый, лучи длинные и рыжие
        private static readonly SwampLook Dusk = new()
        {
            Fog = new(0.66f, 0.56f, 0.42f), Rim = new(0.45f, 0.22f, 0.07f), Light = 0.78f, Tint = new(1.15f, 0.9f, 0.7f),
            Lift = new(0.08f, 0.07f, 0.06f), Grade = new(1f, 0.95f, 0.78f),
            RayColor = new(1f, 0.68f, 0.38f), Rays = 0.62f, RayLength = 1100f, WaterMist = 0.4f,
        };

        private static readonly SwampLook Night = new()
        {
            Fog = new(0.07f, 0.115f, 0.12f), Rim = new(0.06f, 0.09f, 0.13f), Light = 0.17f, Tint = new(0.55f, 0.85f, 1f),
            Lift = new(0.012f, 0.03f, 0.03f), Grade = new(0.8f, 1f, 1f),
            RayColor = new(0.6f, 0.7f, 1f), Rays = 0f, RayLength = 600f, WaterMist = 0.45f,
        };

        private const int VillageMarginTiles = 20;     // от краёв озера — полная сила
        private const float FadeTiles = 35f;           // дальше гаснет за столько тайлов
        private const int SkyLimitTiles = 110;         // верхушка дерева деревни ниже; дальше — уже небо
        private const float SkyFadeTiles = 30f;
        private const float BuriedFadeStart = 1f;      // голова под землёй на столько тайлов — начинает гаснуть
        private const float BuriedFadeEnd = 6f;
        private const float PresenceStep = 0.015f;     // вход/выход ~ секунда
        private const float TwilightNightShare = 0.1f; // доля ночи в начале и в конце, где ещё сумерки
        private const float MaxRaySlant = 0.75f;       // утром и вечером лучи наклонены на столько px вбок на px вниз

        // 0..1: игрок в болоте (под открытым небом у деревни или в озере до самого дна)
        public static float Presence { get; private set; }

        // 0..1: голова над зеркалом воды. Вид болота в озере остаётся, а воздуха там уже нет
        public static float AboveWater { get; private set; } = 1f;

        // 0..1: насколько день (0 — ночь)
        public static float Daylight { get; private set; } = 1f;

        // 0..1: дождь
        public static float Rain { get; private set; }

        public static SwampLook Look { get; private set; } = Noon;

        // Наклон лучей: на столько px вбок на каждый px вниз. Солнце идёт по небу слева
        // направо — утром лучи падают вправо, в полдень почти отвесно, вечером влево
        public static float RaySlant { get; private set; }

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
            bool inWorld = player.active && JungleLakeWorldData.Exists;
            Point head = (player.Center - new Vector2(0f, 12f * player.gravDir)).ToTileCoordinates();
            Presence = StepTo(Presence, inWorld ? PresenceAt(head) : 0f);
            AboveWater = StepTo(AboveWater, inWorld ? Openness(head.Y - SwampSurface.At(head.X)) : 1f);

            UpdateLook();
        }

        private static float StepTo(float value, float target)
            => target > value ? Math.Min(value + PresenceStep, target) : Math.Max(value - PresenceStep, target);

        private static float PresenceAt(Point tile)
        {
            int left = JungleLakeWorldData.LeftX, right = JungleLakeWorldData.RightX;
            float outside = tile.X < left ? left - tile.X : tile.X > right ? tile.X - right : 0f;
            float horizontal = 1f - MathHelper.Clamp((outside - VillageMarginTiles) / FadeTiles, 0f, 1f);
            float sky = 1f - MathHelper.Clamp((JungleLakeWorldData.WaterTopY - SkyLimitTiles - tile.Y) / SkyFadeTiles, 0f, 1f);
            if (horizontal * sky <= 0f)
                return 0f;

            // Голова под землёй — болота не видно. Вода не считается: в озере оно есть до самого дна
            return horizontal * sky * Openness(tile.Y - SwampSurface.GroundAt(tile.X));
        }

        // 1 — голова выше отметки, 0 — на BuriedFadeEnd тайлов ниже неё
        private static float Openness(float buried)
            => 1f - MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((buried - BuriedFadeStart) / (BuriedFadeEnd - BuriedFadeStart), 0f, 1f));

        // Высота солнца: полдень — Noon, у горизонта — Dusk, ночь — Night. В начале и конце ночи
        // ещё догорают сумерки
        private static void UpdateLook()
        {
            float progress = (float)(Main.time / (Main.dayTime ? Main.dayLength : Main.nightLength));
            float duskness;
            float daylight;
            bool morning;
            if (Main.dayTime)
            {
                float sun = (float)Math.Sin(progress * Math.PI);
                daylight = MathHelper.Lerp(0.35f, 1f, MathHelper.SmoothStep(0f, 1f, Math.Min(sun / 0.45f, 1f)));
                duskness = 1f - MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((sun - 0.05f) / 0.3f, 0f, 1f));
                RaySlant = MathHelper.Lerp(MaxRaySlant, -MaxRaySlant, progress);
                morning = progress < 0.5f;
            }
            else
            {
                float edge = Math.Min(progress, 1f - progress) / TwilightNightShare;
                daylight = 0.35f * (1f - MathHelper.SmoothStep(0f, 1f, Math.Min(edge, 1f)));
                duskness = 1f;
                morning = progress > 0.5f;                 // конец ночи — уже предрассветье
            }

            Rain = MathHelper.Clamp(Main.cloudAlpha, 0f, 1f);
            Daylight = daylight;
            SwampLook sunLook = SwampLook.Lerp(Noon, morning ? Dawn : Dusk, duskness);
            Look = SwampLook.Lerp(Night, sunLook, daylight);
        }
    }

    // Где кончается открытое небо: в каждой колонке — первая настоящая земля или зеркало воды
    // сверху. Тонкое (крыша, помост, пол хижины на сваях, ветка) не считается: под ним тот же
    // воздух болота. Висящее высоко над озером (летающий остров вместе со своим озером, крона
    // живого махагона из листвы-блоков) тоже: под ним снова небо, а не пещера. Над самим озером
    // деревни земли нет вовсе, что бы там ни висело. Колонки кэшируются и пересчитываются
    // раз в RefreshTicks — рельеф меняется редко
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
        private static int[] _ground;
        private static uint[] _stamp;                  // тик пересчёта + 1; 0 — не считали

        private static int ScanTop => Math.Max(10, JungleLakeWorldData.WaterTopY - ScanUpTiles);
        private static int ScanBottom => Math.Min(Main.maxTilesY - 12, ScanTop + ScanDepthTiles);

        public static void Reset()
        {
            _surface = null;
            _ground = null;
            _stamp = null;
        }

        // Земля или зеркало воды
        public static int At(int x)
        {
            x = Fresh(x);
            return _surface[x];
        }

        // Земля: в воде — её дно, иначе то же, что At
        public static int GroundAt(int x)
        {
            x = Fresh(x);
            return _ground[x];
        }

        private static int Fresh(int x)
        {
            if (_surface == null || _surface.Length != Main.maxTilesX)
            {
                _surface = new int[Main.maxTilesX];
                _ground = new int[Main.maxTilesX];
                _stamp = new uint[Main.maxTilesX];
            }

            x = Math.Clamp(x, 0, Main.maxTilesX - 1);
            uint now = Main.GameUpdateCount + 1;
            if (_stamp[x] == 0 || now - _stamp[x] > RefreshTicks)
            {
                _surface[x] = Scan(x);
                _ground[x] = GroundBelow(x, _surface[x]);
                _stamp[x] = now;
            }
            return x;
        }

        // От зеркала вниз до первой настоящей земли или конца воды. Одиночный блок в толще — не дно
        private static int GroundBelow(int x, int surface)
        {
            Tile first = Main.tile[x, surface];
            if (IsSolid(first) || first.LiquidAmount < MinWater)
                return surface;

            int bottom = ScanBottom;
            for (int y = surface + 1; y < bottom; y++)
            {
                Tile tile = Main.tile[x, y];
                if (IsSolid(tile))
                {
                    if (IsSolid(Main.tile[x, y + 2]) && IsSolid(Main.tile[x, y + 4]))
                        return y;
                    continue;
                }
                if (tile.LiquidAmount < MinWater)
                    return y;
            }
            return bottom;
        }

        private static int Scan(int x)
        {
            bool overLake = x >= JungleLakeWorldData.LeftX && x <= JungleLakeWorldData.RightX;
            int top = overLake ? JungleLakeWorldData.WaterTopY : ScanTop;
            int bottom = ScanBottom;
            for (int y = top; y < bottom; y++)
            {
                Tile tile = Main.tile[x, y];
                bool ground = IsSolid(tile)
                    ? IsSolid(Main.tile[x, y + 2]) && IsSolid(Main.tile[x, y + 4])
                    : tile.LiquidAmount >= MinWater;
                if (!ground)
                    continue;

                int below = y < JungleLakeWorldData.WaterTopY - FloatAboveLakeTiles ? OpenRunBelow(x, y, bottom) : -1;
                if (below < 0)
                    return y;
                y = below;
            }
            return bottom;
        }

        // Конец первого просвета в FloatGapTiles тайлов неба под слоем, что начинается на y;
        // -1 — просвета нет, это земля. Пещера в холме — не просвет: за ней стена
        private static int OpenRunBelow(int x, int y, int bottom)
        {
            int run = 0;
            for (int yy = y + 1; yy < Math.Min(bottom, y + FloatSearchTiles); yy++)
            {
                Tile tile = Main.tile[x, yy];
                bool open = !IsSolid(tile) && tile.LiquidAmount < MinWater && tile.WallType == WallID.None;
                run = open ? run + 1 : 0;
                if (run >= FloatGapTiles)
                    return yy;
            }
            return -1;
        }

        private static bool IsSolid(Tile tile)
            => tile.HasTile && !tile.IsActuated && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];
    }

    // Экранная дымка болота (SwampHaze.fx): грейд, туман по рельефу, лучи, виньетка — и вода
    // озера (SwampWaterSurface): одним проходом, чтобы туман и грейд ложились поверх ряби.
    // Работает, пока игрок в болоте или у озера
    public class SwampHazeFx : ModSystem
    {
        public const string FilterKey = "SoADev:SwampHaze";

        private const float LiftAmount = 0.07f;
        private const float GradeStrength = 0.6f;
        private const float Darken = 0.14f;
        private const float FogDensity = 0.5f;
        private const float GroundMistTiles = 3f;
        private const float Vignette = 0.22f;
        private const float RainFog = 0.5f;            // в дождь туман гуще на столько
        private const float RainDarken = 0.08f;
        private const float RainMist = 0.5f;           // и над водой гуще на столько
        private const int RayTopTiles = 40;
        // Фильтр с нулевой силой менеджер не рисует вовсе (IsVisible), а с ним и воду озера: за
        // краем болота она оставалась без шейдера. У озера сила не ниже этой — воздух не тронут
        private const float WaterOnlyOpacity = 0.001f;            // лучи начинаются под пологом: столько тайлов над озером

        // Вода озера: толща днём до света мира (ночью и в тени её гасит свет)
        private static readonly Vector3 WaterTop = new(0.2f, 0.19f, 0.08f);     // чайно-оливковая у зеркала
        private static readonly Vector3 WaterDeep = new(0.03f, 0.035f, 0.018f); // вглубь почти чёрная
        private static readonly Vector3 Silt = new(0.36f, 0.3f, 0.17f);         // взвесь у берега и свай, ил
        private const float Mirror = 0.7f;             // сила тёмного зеркала у кромки
        // Мутная, но не глухая: сквозь неё видно рыб, игрока, сваи, дно. Чайный фильтр съедает
        // синий, всё в воде — оливковое. За тем, что в воде, — заливка цветом толщи (SwampWater)
        private static readonly Vector3 MurkTint = new(1f, 0.88f, 0.62f);
        private const float Clarity = 1f;              // столько видно у самого зеркала
        private const float ClearPx = 700f;            // вглубь видимость падает в e раз за столько px

        // Прозрачной вода становится, только когда игрок сам в ней (по пояс и глубже):
        // снаружи она глухая, как была. Переход — за DiveFadeTicks
        private const int DiveFadeTicks = 30;
        public static float Dive { get; private set; }

        // Насколько вода озера в кадре сейчас прозрачная (0..1): шейдер рисует её и игрок в ней.
        // Столько же ванильная передняя вода уступает прозрачности (SwampWater)
        public static float SeeThrough => WaterShown * Dive;

        // Насколько вода озера сейчас глухая: шейдер рисует её, а игрок снаружи
        public static float Opaque => WaterShown * (1f - Dive);

        // Насколько воду озера в кадре сейчас рисует шейдер (0..1). Экранные фильтры работают
        // только в новом освещении и при отрисовке через цели
        public static float WaterShown
        {
            get
            {
                if (Main.dedServ || !SwampWaterSurface.Active || Main.drawToScreen || !Lighting.NotRetro || Main.mapFullscreen)
                    return 0f;
                Filter filter = Filters.Scene[FilterKey];
                return filter != null && filter.IsActive() && filter.IsVisible() ? filter.Opacity : 0f;
            }
        }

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

            Player me = Main.LocalPlayer;
            Vector2 chest = me.Center + new Vector2(0f, 8f);
            Tile at = Framing.GetTileSafely(chest.ToTileCoordinates());
            bool diving = !Main.gameMenu && me.active && !me.dead && me.wet && !me.lavaWet && !me.honeyWet && !me.shimmerWet
                && SwampWater.Contains(chest) && at.LiquidAmount > 0 && at.LiquidType == LiquidID.Water
                && chest.Y % 16f >= 16f * (1f - at.LiquidAmount / 255f);
            Dive = MathHelper.Clamp(Dive + (diving ? 1f : -1f) / DiveFadeTicks, 0f, 1f);

            Filter filter = Filters.Scene[FilterKey];
            float opacity = SwampAtmosphere.Presence * SwampAtmosphere.Strength;
            if (opacity <= 0.001f && !SwampWaterSurface.Active)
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
                .UseOpacity(Math.Max(opacity, SwampWaterSurface.Active ? WaterOnlyOpacity : 0f));

            EffectParameterCollection parameters = shader.Shader.Parameters;
            parameters["uLift"]?.SetValue(look.Lift);
            parameters["uLiftAmount"]?.SetValue(LiftAmount);
            parameters["uGrade"]?.SetValue(look.Grade);
            parameters["uDarken"]?.SetValue(Darken + RainDarken * rain);
            parameters["uFogDensity"]?.SetValue(FogDensity * (1f + RainFog * rain));
            parameters["uGroundMistTiles"]?.SetValue(GroundMistTiles);
            // В дождь лучей нет: гаснут уже в слабый
            parameters["uRays"]?.SetValue(look.Rays * (1f - MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((rain - 0.05f) / 0.35f, 0f, 1f))));
            parameters["uRaySlant"]?.SetValue(SwampAtmosphere.RaySlant);
            parameters["uRayPivotY"]?.SetValue(JungleLakeWorldData.WaterTopY * 16f);
            parameters["uRayTopY"]?.SetValue((JungleLakeWorldData.WaterTopY - RayTopTiles) * 16f);
            parameters["uRayLength"]?.SetValue(look.RayLength);
            parameters["uVignette"]?.SetValue(Vignette);
            parameters["uWaterTop"]?.SetValue(WaterTop);
            parameters["uWaterDeep"]?.SetValue(WaterDeep);
            parameters["uSilt"]?.SetValue(Silt);
            parameters["uMirror"]?.SetValue(Mirror);
            parameters["uMurkTint"]?.SetValue(MurkTint);
            parameters["uClarity"]?.SetValue(Clarity);
            parameters["uDive"]?.SetValue(MathHelper.SmoothStep(0f, 1f, Dive));
            parameters["uClearPx"]?.SetValue(ClearPx);
            parameters["uRain"]?.SetValue(rain);
            parameters["uWaterMist"]?.SetValue(Math.Min(1f, look.WaterMist + RainMist * rain));
        }
    }

    // Видимую часть мира и маску неба ставим в момент отрисовки, а не в тике: камера двигается
    // уже после обновления, и туман из тика отставал бы на кадр — съезжал бы на ходу.
    // Маска — тексель на тайл: R — туман (в грунт гаснет за FogFadeTiles), G — высота над
    // землёй до MaskHeightTiles, B — грейд (гаснет за GradeFadeTiles: цвет уходит в землю
    // плавно, без полосы по линии поверхности). В доме ослаблено. Маска размывается
    // (BlurPasses x BlurRadius) — на обрывах, краях ям и стенах домов нет ступенек.
    // A — солнце: сколько света доходит до тайла по лучу сквозь всё, что выше (FillSun).
    // Рядом — текстура света мира той же сетки (FillLight): вода озера красится шейдером
    // целиком, и свет она берёт отсюда — ночью и в тени не светится сама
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
        private const int WaterSampler = 3;
        private const int LightSampler = 4;

        // Тень лучей: от солнца по наклону лучей вниз, ряд за рядом
        private const int SunReachTiles = 48;          // тень бросает и то, что выше кадра на столько тайлов
        private const float SunScatter = 0.08f;        // свет расползается вбок — тень мягчеет с расстоянием
        private const float PlatformTransmit = 0.55f;
        private const float TrunkTransmit = 0.45f;
        private const float PlantTransmit = 0.8f;      // лианы, трава, мебель
        private const float LeafTransmit = 0.35f;      // крона дерева: рисуется спрайтом, тайлов у неё нет
        private const float CanopyRadiusX = 3f;        // крона над верхушкой — 80x80 px
        private const float CanopyRadiusY = 2.5f;
        private const float BranchRadius = 1.5f;       // листва на ветке — 40x40 px

        private static Texture2D _mask;
        private static Texture2D _light;
        private static Color[] _pixels = Array.Empty<Color>();
        private static Color[] _lightPixels = Array.Empty<Color>();
        private static float[] _fog = Array.Empty<float>();
        private static float[] _grade = Array.Empty<float>();
        private static float[] _height = Array.Empty<float>();
        private static float[] _scratch = Array.Empty<float>();
        private static float[] _sun = Array.Empty<float>();
        private static float[] _transmit = Array.Empty<float>();
        private static float[] _sunRow = Array.Empty<float>();
        private static float[] _sunNext = Array.Empty<float>();
        private static Point _maskOrigin;
        private static uint _maskTick;

        // Туман, высоту и тень даёт рельеф — он не меняется от кадра к кадру: маску пересчитываем раз
        // в MaskInterval тиков или когда камера ушла на MaskSnap тайлов. Свет (FillLight) — каждый кадр
        private const int MaskInterval = 8;
        private const int MaskSnap = 4;
        private static readonly List<Point> _foliage = new();
        private static Asset<Texture2D> _noise;

        public SwampHazeShaderData(Asset<Effect> shader, string passName) : base(shader, passName)
        {
        }

        public static void DisposeMask()
        {
            Texture2D mask = _mask, light = _light;
            _mask = null;
            _light = null;
            _noise = null;
            if (mask != null)
                Main.QueueMainThreadAction(mask.Dispose);
            if (light != null)
                Main.QueueMainThreadAction(light.Dispose);
        }

        public override void Apply()
        {
            Vector2 screenPixels = new(Main.screenWidth, Main.screenHeight);
            Vector2 worldViewSize = screenPixels / Main.GameViewMatrix.Zoom;
            Vector2 worldTopLeft = Main.screenPosition + (screenPixels - worldViewSize) / 2f;

            Point origin = new(((int)(worldTopLeft.X / 16f) - MarginTiles) / MaskSnap * MaskSnap,
                ((int)(worldTopLeft.Y / 16f) - MarginTiles) / MaskSnap * MaskSnap);
            int width = (int)(worldViewSize.X / 16f) + MarginTiles * 2 + 1 + MaskSnap;
            int height = (int)(worldViewSize.Y / 16f) + MarginTiles * 2 + 1 + MaskSnap;
            FillMask(origin, width, height);

            EffectParameterCollection parameters = Shader.Parameters;
            parameters["uWorldTopLeft"]?.SetValue(worldTopLeft);
            parameters["uWorldViewSize"]?.SetValue(worldViewSize);
            parameters["uMaskOriginTiles"]?.SetValue(origin.ToVector2());
            parameters["uMaskSizeTiles"]?.SetValue(new Vector2(width, height));
            base.Apply();

            _noise ??= ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/SwampNoise", AssetRequestMode.ImmediateLoad);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[MaskSampler] = _mask;
            device.SamplerStates[MaskSampler] = SamplerState.LinearClamp;
            device.Textures[NoiseSampler] = _noise.Value;
            device.SamplerStates[NoiseSampler] = SamplerState.LinearWrap;
            device.Textures[LightSampler] = _light;
            device.SamplerStates[LightSampler] = SamplerState.LinearClamp;
            ApplyWater(parameters, device);
        }

        // Без воды в кадре сэмплер всё равно чем-то занят — шейдер читает его всегда
        private static void ApplyWater(EffectParameterCollection parameters, GraphicsDevice device)
        {
            Texture2D columns = SwampWaterSurface.Texture;
            bool water = SwampWaterSurface.Active && columns != null && !columns.IsDisposed;
            // Ставим и без воды: ширина 0 в шейдере — деление на ноль, NaN, чёрный кадр
            parameters["uWater"]?.SetValue(water ? Filters.Scene[SwampHazeFx.FilterKey].Opacity : 0f);
            parameters["uWaveLeft"]?.SetValue(water ? SwampWaterSurface.LeftPx : 0f);
            parameters["uWaveWidth"]?.SetValue(water ? Math.Max(SwampWaterSurface.WidthPx, 1f) : 1f);
            parameters["uSurfaceBase"]?.SetValue(water ? SwampWaterSurface.SurfaceBasePx : 0f);
            device.Textures[WaterSampler] = water ? columns : _mask;
            device.SamplerStates[WaterSampler] = SamplerState.PointClamp;
        }

        private static void FillMask(Point origin, int width, int height)
        {
            int count = width * height;
            bool stale = origin != _maskOrigin || Main.GameUpdateCount - _maskTick >= MaskInterval;
            if (_mask == null || _mask.IsDisposed || _mask.Width != width || _mask.Height != height)
            {
                _mask?.Dispose();
                _light?.Dispose();
                _mask = new Texture2D(Main.graphics.GraphicsDevice, width, height);
                _light = new Texture2D(Main.graphics.GraphicsDevice, width, height);
                _pixels = new Color[count];
                _lightPixels = new Color[count];
                _fog = new float[count];
                _grade = new float[count];
                _height = new float[count];
                _scratch = new float[count];
                _sun = new float[count];
                stale = true;
            }
            if (!stale)
            {
                FillLight(origin, width, height);
                return;
            }
            _maskOrigin = origin;
            _maskTick = Main.GameUpdateCount;

            FillSun(origin, width, height);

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
                    if (under < 0f && WorldGen.InWorld(tileX, tileY) && Main.tile[tileX, tileY].WallType != WallID.None)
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
                _pixels[i] = new Color(_fog[i], _height[i], _grade[i], _sun[i]);
            _mask.SetData(_pixels);
            FillLight(origin, width, height);
        }

        // Свет мира по тайлам кадра — им шейдер освещает свою воду. Нужен только у озера
        private static void FillLight(Point origin, int width, int height)
        {
            if (!SwampWaterSurface.Active)
                return;
            // Тайлы мира лежат в памяти колонками: обход поперёк колонок в разы медленнее
            for (int x = 0; x < width; x++)
            {
                int tileX = origin.X + x;
                for (int y = 0; y < height; y++)
                {
                    int tileY = origin.Y + y;
                    if (!WorldGen.InWorld(tileX, tileY, 1))
                    {
                        _lightPixels[y * width + x] = Color.Transparent;
                        continue;
                    }
                    Color light = Lighting.GetColor(tileX, tileY);
                    light.A = (byte)(LakeWater(tileX, tileY) ? 255 : 0);
                    _lightPixels[y * width + x] = light;
                }
            }
            _light.SetData(_lightPixels);
        }

        // Вода озера в тайле — или блок в толще (вода над и под ним, или слева и справа): шапка
        // сваи, мостки. Дно и берег — нет: под ними воды нет
        private static bool LakeWater(int x, int y)
        {
            if (!SwampWater.Contains(x, y))
                return false;
            Tile tile = Main.tile[x, y];
            if (tile.LiquidAmount >= 32 && tile.LiquidType == LiquidID.Water)
                return true;
            if (!tile.HasTile)
                return false;
            return Wet(x, y - 1) && Wet(x, y + 1) || Wet(x - 1, y) && Wet(x + 1, y);
        }

        private static bool Wet(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            return tile.LiquidAmount >= 32 && tile.LiquidType == LiquidID.Water;
        }

        // Солнце в каждом тайле кадра. Идём рядами сверху вниз, начиная выше кадра на
        // SunReachTiles: свет приходит из ряда выше, сдвинутого на наклон лучей, чуть
        // расползается вбок и проходит тайл с его проницаемостью. Над верхним рядом — небо
        private static void FillSun(Point origin, int width, int height)
        {
            float slant = SwampAtmosphere.RaySlant;
            int top = origin.Y - SunReachTiles;
            int rows = height + SunReachTiles;
            int drift = (int)MathF.Ceiling(Math.Abs(slant) * rows) + 1;
            int left = origin.X - (slant > 0f ? drift : 0);
            int sweep = width + drift;
            if (_transmit.Length < sweep * rows)
                _transmit = new float[sweep * rows];
            if (_sunRow.Length < sweep)
            {
                _sunRow = new float[sweep];
                _sunNext = new float[sweep];
            }

            // Колонками — так тайлы лежат в памяти. Стволы запоминаем: листву кладём вторым проходом
            _foliage.Clear();
            for (int c = 0; c < sweep; c++)
            {
                for (int r = 0; r < rows; r++)
                {
                    float transmit = Transmit(left + c, top + r);
                    _transmit[r * sweep + c] = transmit;
                    if (transmit == TrunkTransmit)
                        _foliage.Add(new Point(left + c, top + r));
                }
            }
            foreach (Point trunk in _foliage)
                StampFoliage(trunk.X, trunk.Y, left, top, sweep, rows);

            Array.Fill(_sunRow, 1f, 0, sweep);
            int maskLeft = origin.X - left;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < sweep; c++)
                {
                    float source = c - slant;
                    int i0 = (int)MathF.Floor(source);
                    float a = i0 >= 0 && i0 < sweep ? _sunRow[i0] : 1f;
                    float b = i0 + 1 >= 0 && i0 + 1 < sweep ? _sunRow[i0 + 1] : 1f;
                    _sunNext[c] = a + (b - a) * (source - i0);
                }
                for (int c = 0; c < sweep; c++)
                {
                    float l = c > 0 ? _sunNext[c - 1] : _sunNext[c];
                    float rr = c < sweep - 1 ? _sunNext[c + 1] : _sunNext[c];
                    float light = _sunNext[c] * (1f - 2f * SunScatter) + (l + rr) * SunScatter;
                    _sunRow[c] = light * _transmit[r * sweep + c];
                }

                int y = r - SunReachTiles;
                if (y < 0)
                    continue;
                Array.Copy(_sunRow, maskLeft, _sun, y * width, width);
            }
        }

        private static float Transmit(int x, int y)
        {
            if (!WorldGen.InWorld(x, y))
                return 1f;
            Tile tile = Main.tile[x, y];
            if (tile.LiquidAmount >= 128)
                return 0f;                             // вода озера непрозрачная — свет под ней рисует сама вода
            if (!tile.HasTile || tile.IsActuated)
                return 1f;
            ushort type = tile.TileType;
            if (Main.tileSolid[type])
                return Main.tileSolidTop[type] ? PlatformTransmit : 0f;
            return TileID.Sets.IsATreeTrunk[type] ? TrunkTransmit : PlantTransmit;
        }

        // Крона рисуется спрайтом над верхушкой ствола, листва — у веток (рамки как в TileDrawing):
        // в тайлах их нет, тень от них кладём сами
        private static void StampFoliage(int x, int y, int left, int top, int sweep, int rows)
        {
            if (!WorldGen.InWorld(x, y))
                return;
            Tile tile = Main.tile[x, y];
            if (!tile.HasTile || !TileID.Sets.IsATreeTrunk[tile.TileType] || tile.TileFrameY < 198 || tile.TileFrameX < 22)
                return;

            float cx = x, cy = y, rx = BranchRadius, ry = BranchRadius;
            switch (tile.TileFrameX)
            {
                case 22:
                    cy = y - CanopyRadiusY;
                    rx = CanopyRadiusX;
                    ry = CanopyRadiusY;
                    break;
                case 44:
                    cx = x - 1;
                    break;
                case 66:
                    cx = x + 1;
                    break;
                default:
                    return;
            }

            for (int ty = (int)MathF.Floor(cy - ry); ty <= (int)MathF.Ceiling(cy + ry); ty++)
            {
                int r = ty - top;
                if (r < 0 || r >= rows)
                    continue;
                for (int tx = (int)MathF.Floor(cx - rx); tx <= (int)MathF.Ceiling(cx + rx); tx++)
                {
                    int c = tx - left;
                    float dx = (tx - cx) / rx, dy = (ty - cy) / ry;
                    if (c >= 0 && c < sweep && dx * dx + dy * dy <= 1f)
                        _transmit[r * sweep + c] *= LeafTransmit;
                }
            }
        }

        // Над землёй 1, в грунт плавно гаснет за depth тайлов
        private static float Fade(float under, float depth)
            => under <= 0f ? 1f : 1f - MathHelper.SmoothStep(0f, 1f, Math.Min(under / depth, 1f));

        // Раздельное размытие ящиком: по горизонтали, затем по вертикали. У края в среднее идёт
        // меньше клеток. Середина ряда и все колонки считаются векторами
        private static void Blur(float[] values, int width, int height)
        {
            const float share = 1f / (BlurRadius * 2 + 1);
            for (int y = 0; y < height; y++)
            {
                ReadOnlySpan<float> row = values.AsSpan(y * width, width);
                Span<float> target = _scratch.AsSpan(y * width, width);
                for (int x = 0; x < width; x++)
                {
                    if (x == BlurRadius && width > BlurRadius * 2)
                    {
                        int count = width - BlurRadius * 2;
                        Span<float> middle = target.Slice(BlurRadius, count);
                        middle.Clear();
                        for (int k = 0; k <= BlurRadius * 2; k++)
                            AddRow(middle, row.Slice(k, count));
                        Scale(middle, share);
                        x += count;
                    }
                    float sum = 0f;
                    int n = 0;
                    for (int k = Math.Max(0, x - BlurRadius); k <= Math.Min(width - 1, x + BlurRadius); k++, n++)
                        sum += row[k];
                    target[x] = sum / n;
                }
            }
            for (int y = 0; y < height; y++)
            {
                Span<float> target = values.AsSpan(y * width, width);
                target.Clear();
                int n = 0;
                for (int k = Math.Max(0, y - BlurRadius); k <= Math.Min(height - 1, y + BlurRadius); k++, n++)
                    AddRow(target, _scratch.AsSpan(k * width, width));
                Scale(target, 1f / n);
            }
        }

        private static void AddRow(Span<float> sums, ReadOnlySpan<float> row)
        {
            Span<System.Numerics.Vector<float>> wide = MemoryMarshal.Cast<float, System.Numerics.Vector<float>>(sums);
            ReadOnlySpan<System.Numerics.Vector<float>> wideRow = MemoryMarshal.Cast<float, System.Numerics.Vector<float>>(row);
            for (int i = 0; i < wide.Length; i++)
                wide[i] += wideRow[i];
            for (int x = wide.Length * System.Numerics.Vector<float>.Count; x < sums.Length; x++)
                sums[x] += row[x];
        }

        private static void Scale(Span<float> sums, float share)
        {
            Span<System.Numerics.Vector<float>> wide = MemoryMarshal.Cast<float, System.Numerics.Vector<float>>(sums);
            for (int i = 0; i < wide.Length; i++)
                wide[i] *= share;
            for (int x = wide.Length * System.Numerics.Vector<float>.Count; x < sums.Length; x++)
                sums[x] *= share;
        }
    }
}
