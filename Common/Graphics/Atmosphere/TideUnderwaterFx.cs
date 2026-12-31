using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Graphics.Effects;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems.Tide;
using SoADev.Content.Biomes;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Экранный фильтр толщи воды (TideUnderwater.fx). Параметры берёт из TideAtmosphere,
    // включён, пока игрок в биоме. Чистая косметика на клиенте
    public class TideUnderwaterFx : ModSystem
    {
        public const string FilterKey = "SoADev:TideUnderwater";

        // Свет с поверхности: днём тёплый и сильный, ночью слабый лунный
        private static readonly Color DaylightRayColor = new(255, 244, 214);
        private static readonly Color MoonlightRayColor = new(130, 160, 230);
        private const float NightShallowLight = 0.22f;
        private const float DawnShallowLight = 0.45f;   // у кромки дня солнце низко
        private const float DreadDim = 0.75f;           // настолько тускнеют лучи, пока рядом чудовище
        private const float DreadVignette = 0.10f, DangerVignette = 0.08f;  // и сжимаются края кадра; остальное — DeepBeastScreenFx

        private static TideUnderwaterShaderData _shaderData;

        public override void Load()
        {
            if (Main.dedServ)
                return;

            _shaderData = new TideUnderwaterShaderData(
                Mod.Assets.Request<Effect>("Assets/Effects/TideUnderwater", AssetRequestMode.ImmediateLoad),
                "TidePass");
            Filters.Scene[FilterKey] = new Filter(_shaderData, EffectPriority.Medium);
        }

        public override void Unload()
        {
            TideUnderwaterShaderData shaderData = _shaderData;
            _shaderData = null;
            if (shaderData != null)
                Main.QueueMainThreadAction(shaderData.DisposeMask);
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
            if (!TideAtmosphere.IsActive)
            {
                if (filter.IsActive())
                    Filters.Scene.Deactivate(FilterKey);
                return;
            }

            if (!filter.IsActive())
                Filters.Scene.Activate(FilterKey);

            TideAtmosphereProfile profile = TideAtmosphere.Profile;
            float daylight = SurfaceDaylight();

            ScreenShaderData shader = filter.GetShader()
                .UseColor(profile.Tint)
                .UseSecondaryColor(Color.Lerp(MoonlightRayColor, DaylightRayColor, daylight).ToVector3())
                .UseIntensity(profile.TintStrength)
                .UseOpacity(TideAtmosphere.Presence);

            EffectParameterCollection parameters = shader.Shader.Parameters;
            parameters["uSubmerge"]?.SetValue(TideAtmosphere.Submersion);
            parameters["uVignette"]?.SetValue(Math.Min(profile.Vignette + DreadVignette * DeepBeast.Dread + DangerVignette * DeepBeast.Danger, 0.85f));
            parameters["uWarp"]?.SetValue(profile.Warp);
            parameters["uShallowLight"]?.SetValue(MathHelper.Lerp(NightShallowLight, 1f, daylight) * (1f - DreadDim * DeepBeast.Dread));
            parameters["uWaterTopY"]?.SetValue(NobodysShoreWorldData.WaterTopY * 16f);
        }

        // 0 — ночь, 1 — полдень. У рассвета и заката лучи слабее
        private static float SurfaceDaylight()
        {
            if (!Main.dayTime)
                return 0f;

            float dayProgress = (float)(Main.time / Main.dayLength);
            float sunHeight = (float)Math.Sin(dayProgress * Math.PI);
            return MathHelper.Lerp(DawnShallowLight, 1f, sunHeight);
        }
    }

    // Видимую часть мира ставим в момент отрисовки, а не в тике: камера двигается уже
    // после обновления, и параметр из тика отставал бы на кадр — узор съезжал бы на ходу
    //
    // Заодно собирает маску воды: тексель на тайл видимой области. Лучи идут только в воде,
    // а уровень воды в мире — не зеркало с генерации: вода оседает, есть суша и пещеры
    public class TideUnderwaterShaderData : ScreenShaderData
    {
        private const int MaskMarginTiles = 2;
        private const int MaskSampler = 1;      // uImage1 в шейдере
        private const int SmoothMaskSampler = 2; // uImage2 — та же маска со сглаживанием
        private const int SwellSampler = 3;     // uImage3 — высоты волн шторма (TideSwellView)

        // Свет с поверхности: сверху вниз под наклоном лучей шейдера (RaySlant в .fx),
        // гаснет на сплошных блоках. Чтобы крыша за верхним краем кадра тоже давала тень,
        // свет начинают вести с запасом выше видимого
        private const int SunlightLookAboveTiles = 48;
        private const float RaySlant = 0.3f;
        private const float SunlightSideSpread = 0.12f;   // доля света от соседей: мягкий край тени

        private const int MaskInterval = 3;

        private Point _maskOrigin;
        private uint _maskTick;
        private Texture2D _waterMask;
        private Color[] _maskPixels = Array.Empty<Color>();
        private float[] _sunlight = Array.Empty<float>();
        private float[] _sunlightNext = Array.Empty<float>();
        private bool[] _solid = Array.Empty<bool>();    // ряды маски и запас SunlightLookAboveTiles над ними

        public TideUnderwaterShaderData(Asset<Effect> shader, string passName) : base(shader, passName)
        {
        }

        public override void Apply()
        {
            Vector2 screenPixels = new(Main.screenWidth, Main.screenHeight);
            Vector2 worldViewSize = screenPixels / Main.GameViewMatrix.Zoom;
            Vector2 worldTopLeft = Main.screenPosition + (screenPixels - worldViewSize) / 2f;

            Point maskOrigin = new((int)(worldTopLeft.X / 16f) - MaskMarginTiles, (int)(worldTopLeft.Y / 16f) - MaskMarginTiles);
            int maskWidth = (int)(worldViewSize.X / 16f) + MaskMarginTiles * 2 + 1;
            int maskHeight = (int)(worldViewSize.Y / 16f) + MaskMarginTiles * 2 + 1;
            // Камера в том же тайле — маска та же: воду и блоки перечитываем раз в MaskInterval тиков
            if (_waterMask == null || _waterMask.IsDisposed || _waterMask.Width != maskWidth || _waterMask.Height != maskHeight
                || maskOrigin != _maskOrigin || Main.GameUpdateCount - _maskTick >= MaskInterval)
            {
                FillWaterMask(maskOrigin, maskWidth, maskHeight);
                _maskOrigin = maskOrigin;
                _maskTick = Main.GameUpdateCount;
            }

            EffectParameterCollection parameters = Shader.Parameters;
            parameters["uWorldTopLeft"]?.SetValue(worldTopLeft);
            parameters["uWorldViewSize"]?.SetValue(worldViewSize);
            parameters["uScreenPixels"]?.SetValue(screenPixels);
            parameters["uMaskOriginTiles"]?.SetValue(maskOrigin.ToVector2());
            parameters["uMaskSizeTiles"]?.SetValue(new Vector2(maskWidth, maskHeight));
            bool swell = TideSwellView.Visible;
            parameters["uSwell"]?.SetValue(swell
                ? new Vector4(TideSwellView.HeightsLeftPx, 1f / (TideSwellView.Heights.Width * TideSwellView.ColumnPx), TideSwell.Level, TideSwell.MaxRaisePx)
                : new Vector4(0f, 1f, 0f, 0f));
            base.Apply();

            // Одна и та же маска дважды: точечно — где ровно кончается вода (граница тайла
            // настоящая), со сглаживанием — для плавных величин: света сверху, близости воды.
            // По точечной маске они шли бы ступеньками в тайл
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[MaskSampler] = _waterMask;
            device.SamplerStates[MaskSampler] = SamplerState.PointClamp;
            device.Textures[SmoothMaskSampler] = _waterMask;
            device.SamplerStates[SmoothMaskSampler] = SamplerState.LinearClamp;
            device.Textures[SwellSampler] = swell ? TideSwellView.Heights : _waterMask;
            device.SamplerStates[SwellSampler] = SamplerState.PointClamp;
        }

        // R — доля тайла, залитая водой (у сплошного блока 0: вода за ним не видна;
        //     у скоса и половинки вода видна в пустой части, поэтому они считаются водой).
        // G — твёрдый блок, над которым вода: верх дна, на нём играют каустики.
        // B — сколько солнечного света дошло до тайла: под крышей, палубой, сводом пещеры 0
        private void FillWaterMask(Point origin, int width, int height)
        {
            if (_waterMask == null || _waterMask.IsDisposed || _waterMask.Width != width || _waterMask.Height != height)
            {
                _waterMask?.Dispose();
                _waterMask = new Texture2D(Main.graphics.GraphicsDevice, width, height);
                _maskPixels = new Color[width * height];
                _sunlight = new float[width];
                _sunlightNext = new float[width];
            }

            // Тайлы читаем один раз и колонками — так они лежат в памяти; свет потом идёт рядами
            int rows = height + SunlightLookAboveTiles;
            if (_solid.Length < width * rows)
                _solid = new bool[width * rows];
            for (int x = 0; x < width; x++)
            {
                int tileX = origin.X + x;
                Tile above = Framing.GetTileSafely(tileX, origin.Y - SunlightLookAboveTiles - 1);
                for (int row = 0; row < rows; row++)
                {
                    int y = row - SunlightLookAboveTiles;
                    int tileY = origin.Y + y;
                    Tile tile = Framing.GetTileSafely(tileX, tileY);
                    bool solid = IsSolid(tile);
                    _solid[row * width + x] = solid;
                    if (y >= 0)
                    {
                        byte water = 0;
                        byte seabed = 0;
                        if (!solid)
                            water = WaterAmount(tile);
                        else if (!IsFullBlock(tile))
                            water = SlopeWater.WaterBehind(tile, tileX, tileY);
                        else if (!IsSolid(above) && WaterAmount(above) > 0)
                            seabed = 255;
                        _maskPixels[y * width + x] = new Color(water, seabed, (byte)0, (byte)255);
                    }
                    above = tile;
                }
            }

            Array.Fill(_sunlight, 1f);
            for (int row = 0; row < rows; row++)
            {
                PropagateSunlight(_solid.AsSpan(row * width, width));
                int y = row - SunlightLookAboveTiles;
                if (y < 0)
                    continue;
                for (int x = 0; x < width; x++)
                    _maskPixels[y * width + x].B = (byte)(_sunlight[x] * 255f);
            }

            _waterMask.SetData(_maskPixels);
        }

        // Ряд света из предыдущего: каждый тайл берёт свет с той точки выше, откуда к нему
        // приходит наклонный луч, и чуть-чуть от соседей — за краем крыши тень мягкая.
        // Сплошной блок свет обрезает
        private void PropagateSunlight(ReadOnlySpan<bool> solid)
        {
            int last = solid.Length - 1;
            for (int x = 0; x <= last; x++)
            {
                if (solid[x])
                {
                    _sunlightNext[x] = 0f;
                    continue;
                }
                float here = _sunlight[x], before = _sunlight[Math.Max(x - 1, 0)], after = _sunlight[Math.Min(x + 1, last)];
                float source = here + (after - here) * RaySlant;
                float sides = (before + after) * 0.5f;
                _sunlightNext[x] = source + (sides - source) * SunlightSideSpread;
            }
            (_sunlight, _sunlightNext) = (_sunlightNext, _sunlight);
        }

        private static bool IsSolid(Tile tile)
            => tile.HasUnactuatedTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];

        private static bool IsFullBlock(Tile tile)
            => IsSolid(tile) && tile.Slope == SlopeType.Solid && !tile.IsHalfBlock;

        private static byte WaterAmount(Tile tile)
            => tile.LiquidType == LiquidID.Water ? tile.LiquidAmount : (byte)0;

        public void DisposeMask()
        {
            _waterMask?.Dispose();
            _waterMask = null;
        }
    }
}
