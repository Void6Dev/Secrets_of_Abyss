using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.Liquid;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems.Tide;
using SoADev.Content.Biomes;
using SoADev.Content.Water;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Задник Ничьего берега: море до горизонта и три гряды на нём — дальние острова в дымке
    // (OceanHorizon), острова с джунглями (OceanIslands), рифы с обломками мачт (OceanReefs);
    // между островами и рифами — затонувший корабль (OceanShipwreck), он в мире один. Над ними летают чайки (OceanGulls).
    // Море одно (DrawSea): от горизонта вниз светлеет и крупнеет, каждая его строка едет вбок
    // с той скоростью, что у гряды на этой высоте. Рисунок волн — OceanWater: валы
    // со светлым гребнем и тенью под ним, средняя яркость строк ровная: градиент даёт код. Объём: под каждой
    // грядой и кораблём — отражение (строки снизу вверх, гаснут вглубь, медленно колышутся), у
    // подножия — дымка цвета неба (вдали гуще); она же прячет переходы в рисунке моря.
    // Позади каждого тайла с водой — толща (DrawMurk): от цвета моря у поверхности океана (WaterTopY)
    // к темноте в глубине. Сквозь воду видна она, а не острова и даль; где воды нет — задник.
    // В I зоне в толще стоит свой, подводный задник — Затопленный порт (SunkenPortBackdrop).
    // Скалы, тени и волны считает генератор Docs/art_refs/ocean/relief (build.py, горизонт — far.py): солнце слева сверху.
    // Ванильный стиль фона биома (NobodysShoreBackgroundStyle) своих текстур не рисует — только
    // гасит чужие, небо остаётся ванильным. Цвет — как у ванильных задников, по времени суток.
    // «Фон: выкл.» в настройках видео (Main.BackgroundEnabled) убирает море, гряды и корабль, как
    // ванильные горы. Толща остаётся: это вода мира, а не даль, и в ней плывёт DeepBeast. Она же тогда
    // закрывает пустоты без воды ниже уровня моря (DrawHollows)
    public class OceanBackdrop : ModSystem
    {
        private readonly struct LayerInfo
        {
            public readonly string Texture;
            public readonly float Closeness;   // доля движения камеры вбок, на которую сдвигается слой
            public readonly float BottomPx;    // подножие слоя от центра кадра, когда камера на уровне моря
            public readonly float MistAlpha;   // дымка у подножия: плотность на самой линии воды
            public readonly float MistUpPx;    // на столько px вверх она редеет до нуля
            public readonly float MistDownPx;  // и на столько вниз

            public LayerInfo(string texture, float closeness, float bottomPx, float mistAlpha, float mistUpPx, float mistDownPx)
            {
                Texture = texture;
                Closeness = closeness;
                BottomPx = bottomPx;
                MistAlpha = mistAlpha;
                MistUpPx = mistUpPx;
                MistDownPx = mistDownPx;
            }
        }

        // От горизонта к игроку: подножия идут сверху вниз, параллакс вбок растёт. По высоте весь
        // задник едет вместе (SceneClosenessY) — тогда расстояния между грядами и строки моря под
        // ними не меняются, когда камера поднимается или опускается: ничего не рябит
        private static readonly LayerInfo[] Layers =
        {
            new("OceanHorizon", 0.05f, -76f, 0.50f, 30f, 12f),
            new("OceanIslands", 0.10f, -62f, 0.30f, 36f, 16f),
            new("OceanReefs", 0.18f, -24f, 0.14f, 24f, 26f),
        };

        private const int GullLayer = 1;                // дальние чайки — перед этим слоем: над горами, за островами
        private const int ShipLayer = 2;                // корабль и средние чайки — перед этим слоем (рифами)
        private const float ShipCloseness = 0.16f;
        private const float ShipBottomPx = -40f;
        private const int ShipFromEdgeTiles = 150;      // от края мира вглубь океана

        private const float ArtPx = 2f;
        private const float SeaOverlap = 2f;            // море заходит под подножие горизонта, без щели
        private const float SeaStripPx = 2f;            // море рисуется строками такой высоты
        private const float SeaFarLight = 0.85f;        // яркость моря у горизонта (дальше вниз — до 1)
        private const float SeaGradientPx = 260f;       // столько px от горизонта море светлеет
        private const float SeaCoarseBlendPx = 24f;     // мелкая вода (1x) переходит в крупную (2x) около подножия рифов, ± столько
        private const float SeaDriftPx = 2.4f;          // в полный шторм рисунок моря едет к берегу: за тик столько × closeness строки
        private const int SeaCaps = 46;                 // барашки шторма на море задника
        private const float SeaCapDepthPx = 230f;       // от горизонта вниз, где они бывают
        private const float SeaCapSeconds = 2.6f;
        private const float SeaCapAlpha = 0.55f;
        private static readonly Vector3 SeaCapTint = new(0.72f, 0.86f, 1f);
        private const float SeaMaxCloseness = 0.4f;     // параллакс строк моря ниже рифов растёт до этого
        // Доля подъёма камеры, на которую опускается весь задник. Мало — настоящее море уезжает вниз,
        // а задник висит над ним; много — задник прилипает к миру и теряет даль
        private const float SceneClosenessY = 0.4f;
        private const int ReflectRows = 26;             // отражение: столько нижних арт-строк слоя
        private const float ReflectAlpha = 0.44f;       // у самой воды; вглубь гаснет до нуля
        private static readonly Vector3 ReflectTint = new(0.55f, 0.7f, 1f);   // вода забирает красный
        private const float ReflectWaveSpeed = 0.8f;    // строка отражения сдвигается на арт-пиксель раз в несколько секунд
        private static readonly Vector3 MistTint = new(0.66f, 0.76f, 0.97f);  // дымка: цвет неба у горизонта при свете неба
        private static readonly Vector3 MurkTop = new(0.02f, 0.25f, 0.66f);    // толща воды у поверхности ≈ цвет моря задника
        private static readonly Vector3 MurkDeep = new(0.01f, 0.05f, 0.15f);   // и в глубине
        private const float MurkDepthPx = 520f;         // за столько px под поверхностью темнеет до MurkDeep
        private const float PresenceStep = 1f / 60f;    // вход и выход из биома ~ секунда
        private const float ScreenMargin = 64f;

        private static readonly RasterizerState ClipRasterizer = new() { CullMode = CullMode.None, ScissorTestEnable = true };

        private static Asset<Texture2D>[] _layers;
        private static Asset<Texture2D> _water;
        private static Asset<Texture2D> _ship;
        private static float _presence;
        private static float _seaDrift;                 // px: насколько шторм сдвинул рисунок моря к берегу

        public override void Load()
        {
            if (Main.dedServ)
                return;

            _layers = new Asset<Texture2D>[Layers.Length];
            for (int i = 0; i < Layers.Length; i++)
                _layers[i] = ModContent.Request<Texture2D>("SoADev/Common/Backgrounds/Ocean/" + Layers[i].Texture);
            _water = ModContent.Request<Texture2D>("SoADev/Common/Backgrounds/Ocean/OceanWater");
            _ship = ModContent.Request<Texture2D>("SoADev/Common/Backgrounds/Ocean/OceanShipwreck");
            On_Main.DoDraw_WallsAndBlacks += DrawBeforeWalls;
        }

        public override void Unload()
        {
            _layers = null;
            _water = null;
            _ship = null;
        }

        public override void OnWorldLoad() => _presence = _seaDrift = _mirrorY = 0f;

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;
            bool inBiome = !Main.gameMenu && Main.LocalPlayer.active && Main.LocalPlayer.InModBiome<NobodysShoreBiome>();
            float target = inBiome ? 1f : 0f;
            _presence = target > _presence ? Math.Min(_presence + PresenceStep, target) : Math.Max(_presence - PresenceStep, target);
            _seaDrift += TideStorm.Strength * SeaDriftPx;
        }

        internal static bool Visible => _presence > 0.001f && NobodysShoreWorldData.OceanSide != 0 && Ready();

        private static void DrawBeforeWalls(On_Main.orig_DoDraw_WallsAndBlacks orig, Main self)
        {
            if (Visible)
                DrawBackdrop(Main.spriteBatch);
            orig(self);
            OpenWaterBlack.Draw(Main.spriteBatch, _presence);
            // Ванильную черноту воды убрать не вышло (без кэшей кадра) — порт ложится поверх неё ещё раз
            if (!OpenWaterBlack.Live && _presence > 0.001f && SunkenPortBackdrop.Ready)
                DrawDarkPort(Main.spriteBatch);
        }

        private static void DrawDarkPort(SpriteBatch sb)
        {
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            if (!SwampBackdrop.TryClipAboveCaves(device, out Rectangle clip))
                return;
            Rectangle previousScissor = device.ScissorRectangle;
            sb.End();
            device.ScissorRectangle = clip;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, ClipRasterizer, null, Main.Transform);
            SunkenPortBackdrop.DrawDark(sb);
            sb.End();
            device.ScissorRectangle = previousScissor;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
        }

        private static bool Ready()
        {
            if (_layers == null || !_water.IsLoaded || !_ship.IsLoaded)
                return false;
            foreach (Asset<Texture2D> layer in _layers)
            {
                if (!layer.IsLoaded)
                    return false;
            }
            return true;
        }

        private static void DrawBackdrop(SpriteBatch sb)
        {
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            if (!SwampBackdrop.TryClipAboveCaves(device, out Rectangle clip))
                return;

            // Основа цвета ванильных задников (ColorOfSurfaceBackgroundsBase = ColorOfTheSkies, оно internal)
            Color color = Main.ColorOfTheSkies * _presence;
            color.A = (byte)(255 * _presence);
            Vector2 half = new(Main.screenWidth / 2f, Main.screenHeight / 2f);
            Vector2 camera = Main.screenPosition + half;
            float seaY = NobodysShoreWorldData.WaterTopY * 16f;

            Rectangle previousScissor = device.ScissorRectangle;
            sb.End();
            device.ScissorRectangle = clip;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, ClipRasterizer, null, Main.Transform);

            MeasureMurk();
            if (Main.BackgroundEnabled)
                DrawScenery(sb, half, camera, seaY, color);
            else
                DrawHollows(sb, seaY);

            DrawMurk(sb, seaY);
            // Затопленный порт в толще I зоны: в тех же клетках с водой
            if (SunkenPortBackdrop.Ready)
                SunkenPortBackdrop.Draw(sb);
            sb.End();
            // Чудовище проходит в толще (редкий момент): поверх неё, под стенами и блоками
            DeepBeast.Draw(sb, ClipRasterizer);

            device.ScissorRectangle = previousScissor;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
        }

        // Сам задник: море до горизонта, гряды, корабль, дымка
        private static void DrawScenery(SpriteBatch sb, Vector2 half, Vector2 camera, float seaY, Color color)
        {
            DrawSea(sb, half, camera, seaY, color);
            if (TideStorm.Strength > 0f)
                DrawSeaCaps(sb, half, camera, seaY);

            Color mist = new(MistTint * Main.ColorOfTheSkies.ToVector3() * _presence) { A = (byte)(255 * _presence) };
            float time = Main.GlobalTimeWrappedHourly;
            float horizon = LayerBottom(Layers[0].BottomPx, half, camera, seaY);

            for (int i = 0; i < Layers.Length; i++)
            {
                if (i == GullLayer)
                    OceanGulls.Draw(sb, OceanGulls.Plane.Far, horizon, camera, color);
                if (i == ShipLayer)
                {
                    DrawShip(sb, half, camera, seaY, color, time);
                    OceanGulls.Draw(sb, OceanGulls.Plane.Mid, horizon, camera, color);
                }

                LayerInfo layer = Layers[i];
                Texture2D texture = _layers[i].Value;
                float bottom = LayerBottom(layer.BottomPx, half, camera, seaY);
                if (bottom - texture.Height * ArtPx > Main.screenHeight + ScreenMargin || bottom + ReflectRows * ArtPx < -ScreenMargin)
                    continue;
                DrawLayerTiles(sb, texture, layer.Closeness, bottom, camera, color, time, i * 1.7f);
                DrawMist(sb, bottom, layer.MistAlpha, layer.MistUpPx, layer.MistDownPx, mist);
            }
            OceanGulls.Draw(sb, OceanGulls.Plane.Near, horizon, camera, color);
        }

        // Вода кадра, по клетке на тайл, колонками — так тайлы лежат в памяти. С рамкой в тайл: у края
        // кадра спрашивают соседей. Заодно по рядам — где толща не закроет задник: там, где она
        // закрывает весь ряд, море под ней рисовать незачем
        private static byte[] _murkWater = Array.Empty<byte>();
        private static bool[] _murkSolid = Array.Empty<bool>();
        private static int[] _openFrom = Array.Empty<int>();    // первый и последний тайл ряда без полной воды
        private static int[] _openTo = Array.Empty<int>();
        private static int _murkLeft, _murkRight, _murkTop, _murkBottom, _murkStride;

        private static int MurkIndex(int x, int y) => (x - _murkLeft + 1) * _murkStride + y - _murkTop + 1;

        private static void MeasureMurk()
        {
            int margin = (int)(ScreenMargin / 16f) + 1;
            _murkLeft = Math.Max((int)(Main.screenPosition.X / 16f) - margin, 0);
            _murkRight = Math.Min((int)((Main.screenPosition.X + Main.screenWidth) / 16f) + margin, Main.maxTilesX - 1);
            _murkTop = Math.Max((int)(Main.screenPosition.Y / 16f) - margin, 0);
            _murkBottom = Math.Min((int)((Main.screenPosition.Y + Main.screenHeight) / 16f) + margin, Main.maxTilesY - 1);
            _murkStride = _murkBottom - _murkTop + 3;
            int count = (_murkRight - _murkLeft + 3) * _murkStride;
            if (_murkWater.Length < count)
            {
                _murkWater = new byte[count];
                _murkSolid = new bool[count];
            }
            if (_openFrom.Length < _murkStride)
            {
                _openFrom = new int[_murkStride];
                _openTo = new int[_murkStride];
            }
            Array.Fill(_openFrom, int.MaxValue);
            Array.Fill(_openTo, -1);

            for (int x = _murkLeft - 1; x <= _murkRight + 1; x++)
            {
                int index = MurkIndex(x, _murkTop - 1);
                for (int y = _murkTop - 1; y <= _murkBottom + 1; y++, index++)
                {
                    bool inWorld = x >= 0 && y >= 0 && x < Main.maxTilesX && y < Main.maxTilesY;
                    byte amount = inWorld ? (byte)MurkWater(x, y) : (byte)0;
                    _murkWater[index] = amount;
                    _murkSolid[index] = amount == 0 && inWorld && IsFullSolid(Main.tile[x, y]);
                    if (amount == 255 || x < _murkLeft || x > _murkRight)
                        continue;
                    int row = y - _murkTop + 1;
                    _openFrom[row] = Math.Min(_openFrom[row], x);
                    _openTo[row] = x;
                }
            }
        }

        // Виден ли задник в строке экрана y высотой SeaStripPx и на каком отрезке. Толща непрозрачна,
        // только когда биом проявился целиком. Запас — пиксель по высоте и тайл по бокам
        private static bool TryGetOpenSpan(float y, out float from, out float to)
        {
            from = -ScreenMargin;
            to = Main.screenWidth + ScreenMargin;
            if (_presence < 1f)
                return true;
            int first = (int)MathF.Floor((y - 1f + Main.screenPosition.Y) / 16f);
            int last = (int)MathF.Floor((y + SeaStripPx + 1f + Main.screenPosition.Y) / 16f);
            if (first < _murkTop || last > _murkBottom)
                return true;
            int openFrom = int.MaxValue, openTo = -1;
            for (int row = first; row <= last; row++)
            {
                openFrom = Math.Min(openFrom, _openFrom[row - _murkTop + 1]);
                openTo = Math.Max(openTo, _openTo[row - _murkTop + 1]);
            }
            if (openTo < 0)
                return false;
            from = Math.Max(from, (openFrom - 1) * 16f - Main.screenPosition.X);
            to = Math.Min(to, (openTo + 2) * 16f - Main.screenPosition.X);
            return from < to;
        }

        // Толща воды: позади каждого тайла с водой, вровень с её уровнем в тайле. Цвет — по глубине
        // тайла под поверхностью океана; полные тайлы строки сливаются в один прямоугольник
        private static void DrawMurk(SpriteBatch sb, float seaY)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Vector3 sky = Main.ColorOfTheSkies.ToVector3() * _presence;
            byte alpha = (byte)(255 * _presence);
            int left = _murkLeft, right = _murkRight, top = _murkTop, bottom = _murkBottom;
            bool beast = DeepBeast.WantsWindows, port = SunkenPortBackdrop.Ready;

            for (int y = top; y <= bottom; y++)
            {
                var c = new Color(MurkAt(y * 16f, seaY) * sky) { A = alpha };
                float screenY = y * 16f - Main.screenPosition.Y;
                int runStart = -1;
                for (int x = left; x <= right + 1; x++)
                {
                    int amount = x <= right ? _murkWater[MurkIndex(x, y)] : 0;
                    if (amount == 255)
                    {
                        if (runStart < 0)
                            runStart = x;
                        continue;
                    }
                    if (runStart >= 0)
                    {
                        sb.Draw(pixel, new Rectangle((int)(runStart * 16f - Main.screenPosition.X), (int)screenY, (x - runStart) * 16, 16), c);
                        if (beast)
                            DeepBeast.AddWindow(new Rectangle(runStart * 16, y * 16, (x - runStart) * 16, 16), c);
                        if (port)
                            SunkenPortBackdrop.Add(runStart, y, x - runStart, 16, _presence);
                        runStart = -1;
                    }
                    // Неполный тайл: вода стоит в нижней его части
                    if (amount > 0)
                    {
                        int h = Math.Max(1, amount * 16 / 255);
                        sb.Draw(pixel, new Rectangle((int)(x * 16f - Main.screenPosition.X), (int)screenY + 16 - h, 16, h), c);
                        if (beast)
                            DeepBeast.AddWindow(new Rectangle(x * 16, y * 16 + 16 - h / 2 * 2, 16, h / 2 * 2), c);
                        if (port)
                            SunkenPortBackdrop.Add(x, y, 1, h, _presence);
                    }
                    else if (x <= right && _murkSolid[MurkIndex(x, y)] && BordersWater(x, y))
                    {
                        sb.Draw(pixel, new Rectangle((int)(x * 16f - Main.screenPosition.X), (int)screenY, 16, 16), RimColor(c, x, y, out Vector3 waterLight, out float waterAlpha));
                        if (port)
                            SunkenPortBackdrop.AddRim(x, y, waterLight, waterAlpha, _presence);
                    }
                }
            }
            if (TideSwellView.Visible)
                TideSwellView.DrawMurk(sb, new Color(MurkAt(TideSwell.Level, seaY) * sky) { A = alpha }, _presence);
        }

        private const int MirrorTicks = 120, MirrorStepTiles = 8;
        private static float _mirrorY;
        private static uint _mirrorAt;

        // Настоящее зеркало моря, px мира: после генерации море оседает ниже WaterTopY. TideSwell.Level есть
        // только в шторм, поэтому меряем сами. Не нашли (тайлы ещё не пришли) — самая низкая граница поиска
        private static float MirrorY()
        {
            if (_mirrorY > 0f && Main.GameUpdateCount - _mirrorAt < MirrorTicks)
                return _mirrorY;
            _mirrorAt = Main.GameUpdateCount;
            var found = new List<float>();
            for (int offset = 1; offset < NobodysShoreWorldData.ZoneWidth[0]; offset += MirrorStepTiles)
            {
                int x = NobodysShoreWorldData.EdgeX + NobodysShoreWorldData.InlandDir * offset;
                float y = x > 1 && x < Main.maxTilesX - 2 ? TideSwell.FindMirror(x) : 0f;
                if (y > 0f)
                    found.Add(y);
            }
            found.Sort();
            _mirrorY = found.Count > 0 ? found[found.Count / 2] : (NobodysShoreWorldData.WaterTopY + TideSwell.LookDownTiles) * 16f;
            return _mirrorY;
        }

        // «Фон: выкл.»: моря задника нет, и в пустотах без воды (под днищем корабля, в пещерках порта) светило
        // бы небо. Ниже зеркала закрываем их той же толщей. Ряд под самим зеркалом пропускаем: вода в столбцах стоит неровно
        private static void DrawHollows(SpriteBatch sb, float seaY)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Vector3 sky = Main.ColorOfTheSkies.ToVector3() * _presence;
            byte alpha = (byte)(255 * _presence);
            int top = Math.Max(_murkTop, (int)(MirrorY() / 16f) + 2);
            for (int y = top; y <= _murkBottom; y++)
            {
                var c = new Color(MurkAt(y * 16f, seaY) * sky) { A = alpha };
                int screenY = (int)(y * 16f - Main.screenPosition.Y);
                int runStart = -1;
                for (int x = _murkLeft; x <= _murkRight + 1; x++)
                {
                    bool inside = x <= _murkRight && NobodysShoreWorldData.InsideFootprint(x, y);
                    int index = MurkIndex(x, y);
                    int amount = inside ? _murkWater[index] : 0;
                    // Блок у воды красит DrawMurk; остальные — здесь: небо светило бы и сквозь их кромку
                    if (inside && amount == 0 && !(_murkSolid[index] && BordersWater(x, y)))
                    {
                        if (runStart < 0)
                            runStart = x;
                        continue;
                    }
                    if (runStart >= 0)
                    {
                        sb.Draw(pixel, new Rectangle((int)(runStart * 16f - Main.screenPosition.X), screenY, (x - runStart) * 16, 16), c);
                        runStart = -1;
                    }
                    // Воздух над водой в неполном тайле
                    if (amount is > 0 and < 255)
                        sb.Draw(pixel, new Rectangle((int)(x * 16f - Main.screenPosition.X), screenY, 16, 16 - Math.Max(1, amount * 16 / 255)), c);
                }
            }
        }

        private static Vector3 MurkAt(float worldY, float seaY)
            => Vector3.Lerp(MurkTop, MurkDeep, Math.Clamp((worldY - seaY) / MurkDepthPx, 0f, 1f));

        // Цвет толщи на этой высоте при нынешнем небе — для того, кто в ней плывёт (DeepBeast)
        internal static Vector3 MurkColor(float worldY)
            => MurkAt(worldY, NobodysShoreWorldData.WaterTopY * 16f) * Main.ColorOfTheSkies.ToVector3();

        // У спрайта блока по краю прозрачная кромка в арт-пиксель (и дырки между зубцами контура).
        // Воды в клетке блока нет — сквозь кромку светил задник, и на свету контур каждого блока
        // под водой горел пунктиром. За блоком у воды рисуем то, что видно в соседней воде:
        // толщу под водой, нарисованной поверх с ванильной непрозрачностью при здешнем свете
        private static Color RimColor(Color murk, int x, int y, out Vector3 waterLight, out float waterAlpha)
        {
            Vector4 water = WaterTexel();
            float opacity = LiquidRenderer.DEFAULT_OPACITY[LiquidID.Water];
            Vector3 light = Lighting.GetColor(x, y).ToVector3();
            waterLight = new Vector3(water.X, water.Y, water.Z) * light * opacity;
            waterAlpha = water.W * opacity;
            return new Color(waterLight + murk.ToVector3() * (1f - waterAlpha)) { A = murk.A };
        }

        // Средний тексель толщи воды Ничьего берега (кадр без кромки), с домноженной альфой
        private static Vector4? _waterTexel;
        private static Vector4 WaterTexel()
        {
            if (_waterTexel.HasValue)
                return _waterTexel.Value;

            Texture2D texture = ModContent.Request<Texture2D>(ModContent.GetInstance<TideWaterStyle>().Texture, AssetRequestMode.ImmediateLoad).Value;
            var frame = new Rectangle(16, 64, 16, 16);
            var data = new Color[frame.Width * frame.Height];
            texture.GetData(0, frame, data, 0, data.Length);
            Vector4 sum = Vector4.Zero;
            foreach (Color texel in data)
                sum += texel.ToVector4();
            _waterTexel = sum / data.Length;
            return _waterTexel.Value;
        }

        private static bool IsFullSolid(Tile tile)
            => tile.HasTile && !tile.IsActuated && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]
            && tile.Slope == SlopeType.Solid && !tile.IsHalfBlock;

        private static bool BordersWater(int x, int y)
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if ((dx != 0 || dy != 0) && _murkWater[MurkIndex(x + dx, y + dy)] > 0)
                        return true;
            return false;
        }

        private static int WaterAmount(Tile tile)
            => tile.LiquidType == LiquidID.Water ? tile.LiquidAmount : 0;

        // У скоса и половинки своей воды нет, но игра рисует воду в их пустой части —
        // толща за ними нужна та же, иначе сквозь эту воду светит задник
        private static int MurkWater(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            if (tile.HasTile && !tile.IsActuated && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]
                && (tile.Slope != SlopeType.Solid || tile.IsHalfBlock))
                return SlopeWater.WaterBehind(tile, x, y);
            return WaterAmount(tile);
        }

        // На рисунках солнце слева. В мире с океаном справа корабль смотрит в другую сторону — с ним
        // зеркалятся и гряды, иначе свет на них падал бы с разных сторон
        private static SpriteEffects SunFlip
            => NobodysShoreWorldData.OceanSide == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;

        // Гряда плитками на всю ширину кадра, под каждой плиткой — её отражение. Рисунок стыкуется
        // сам с собой; зеркалить плитки через одну нельзя — тени легли бы в разные стороны
        private static void DrawLayerTiles(SpriteBatch sb, Texture2D texture, float closeness, float bottom, Vector2 camera,
            Color color, float time, float phase)
        {
            float width = texture.Width * ArtPx;
            float top = bottom - texture.Height * ArtPx;
            float scroll = camera.X * closeness;
            float x = Snap(-PositiveMod(scroll, width));
            while (x > -ScreenMargin)
                x -= width;
            SpriteEffects flip = SunFlip;
            for (; x < Main.screenWidth + ScreenMargin; x += width)
            {
                DrawReflection(sb, texture, x, bottom, flip, color, time, phase);
                sb.Draw(texture, new Vector2(x, top), null, color, 0f, Vector2.Zero, ArtPx, flip, 0f);
            }
        }

        // Отражение: нижние строки картинки в обратном порядке под подножием, синее и прозрачнее,
        // вглубь гаснет. Строки вразнобой сдвигаются на арт-пиксель — рябь на воде
        private static void DrawReflection(SpriteBatch sb, Texture2D texture, float x, float bottom, SpriteEffects flip,
            Color color, float time, float phase)
        {
            int rows = Math.Min(texture.Height, ReflectRows);
            Color tint = new(color.ToVector3() * ReflectTint) { A = color.A };
            for (int k = 0; k < rows; k++)
            {
                float y = bottom + k * ArtPx;
                if (y > Main.screenHeight + ScreenMargin)
                    break;
                float fade = ReflectAlpha * (1f - k / (float)rows);
                float wobble = k < 2 ? 0f : MathF.Round(MathF.Sin(k * 0.9f + time * ReflectWaveSpeed + phase)) * ArtPx;
                var row = new Rectangle(0, texture.Height - 1 - k, texture.Width, 1);
                sb.Draw(texture, new Vector2(x + wobble, y), row, tint * fade, 0f, Vector2.Zero, ArtPx, flip, 0f);
            }
        }

        // Дымка у линии воды: полосы по 2 px во всю ширину кадра, гуще всего на самой линии
        private static void DrawMist(SpriteBatch sb, float waterline, float alpha, float upPx, float downPx, Color mist)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            int width = (int)(Main.screenWidth + ScreenMargin * 2f);
            for (float y = Snap(waterline - upPx); y < waterline + downPx; y += SeaStripPx)
            {
                float t = y < waterline ? (waterline - y) / upPx : (y - waterline) / downPx;
                float a = alpha * (1f - t) * (1f - t);
                if (a > 0.004f)
                    sb.Draw(pixel, new Rectangle((int)-ScreenMargin, (int)y, width, (int)SeaStripPx), mist * a);
            }
        }

        // Море от горизонта до низа кадра, строками по SeaStripPx. Всё о строке задаёт её глубина под
        // горизонтом, а она от камеры не зависит: яркость растёт от SeaFarLight до 1; параллакс вбок —
        // как у гряды на этой глубине (между подножиями горизонта и рифов — по прямой, ниже — дальше
        // по той же прямой); рисунок — мелкий (1x) вдали и крупный (2x) вблизи, переход у подножия рифов
        private static void DrawSea(SpriteBatch sb, Vector2 half, Vector2 camera, float seaY, Color color)
        {
            LayerInfo far = Layers[0], near = Layers[^1];
            float yFar = LayerBottom(far.BottomPx, half, camera, seaY) - SeaOverlap;
            float nearDepth = near.BottomPx - far.BottomPx + SeaOverlap;
            float screenBottom = Main.screenHeight + ScreenMargin;
            Texture2D water = _water.Value;

            for (float y = Math.Max(yFar, -ScreenMargin); y < screenBottom; y += SeaStripPx)
            {
                if (!TryGetOpenSpan(y, out float from, out float to))
                    continue;
                float depth = y - yFar;
                float light = MathHelper.Lerp(SeaFarLight, 1f, Math.Min(depth / SeaGradientPx, 1f));
                Color tint = new(color.ToVector3() * light) { A = color.A };
                float closeness = SeaCloseness(depth);
                float scroll = (camera.X - NobodysShoreWorldData.InlandDir * _seaDrift) * closeness;
                float coarse = MathHelper.Clamp((depth - (nearDepth - SeaCoarseBlendPx)) / (2f * SeaCoarseBlendPx), 0f, 1f);

                if (coarse < 1f)
                    DrawSeaStrip(sb, water, y, (int)depth, 1f, scroll, tint, from, to);
                // Крупная вода у подножия рифов берёт ту же строку картинки, что и мелкая, —
                // в переходе они не расходятся рисунком
                if (coarse > 0f)
                    DrawSeaStrip(sb, water, y, (int)((depth + nearDepth) / 2f), 2f, scroll, tint * coarse, from, to);
            }
        }

        // Параллакс строки моря на глубине depth под горизонтом
        private static float SeaCloseness(float depth)
        {
            LayerInfo far = Layers[0], near = Layers[^1];
            float nearDepth = near.BottomPx - far.BottomPx + SeaOverlap;
            return Math.Min(far.Closeness + (near.Closeness - far.Closeness) * depth / nearDepth, SeaMaxCloseness);
        }

        // Барашки: короткие светлые гребни, вспыхивают и тают, едут со своей строкой моря. Ближе — крупнее
        private static void DrawSeaCaps(SpriteBatch sb, Vector2 half, Vector2 camera, float seaY)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            float yFar = LayerBottom(Layers[0].BottomPx, half, camera, seaY);
            float span = Main.screenWidth + ScreenMargin * 2f;
            Vector3 tint = SeaCapTint * Main.ColorOfTheSkies.ToVector3();
            double clock = TideStorm.Clock / SeaCapSeconds;
            for (int i = 0; i < SeaCaps; i++)
            {
                double life = clock + i * 0.618;
                float age = (float)(life - Math.Floor(life));
                int seed = (int)(Math.Floor(life) % 9973) * 131 + i * 977;
                float far = Hash(seed), depth = 8f + SeaCapDepthPx * far * far;
                float y = Snap(yFar + depth);
                float scroll = (camera.X - NobodysShoreWorldData.InlandDir * _seaDrift) * SeaCloseness(depth);
                float x = Snap(PositiveMod(Hash(seed + 1) * span - scroll, span) - ScreenMargin);
                if (y > Main.screenHeight || !TryGetOpenSpan(y, out float from, out float to) || x < from || x > to)
                    continue;

                float swell = MathF.Sin(MathF.PI * age);
                float alpha = SeaCapAlpha * TideStorm.Strength * swell * _presence;
                int length = (int)Snap((6f + 26f * depth / SeaCapDepthPx) * (0.5f + 0.5f * swell) * (0.6f + 0.8f * Hash(seed + 2)));
                Color c = new Color(tint) * alpha;
                sb.Draw(pixel, new Rectangle((int)x, (int)y, length, (int)SeaStripPx), c);
                if (depth > SeaCapDepthPx * 0.3f)   // ближние — в два ряда, с горбиком
                    sb.Draw(pixel, new Rectangle((int)x + length / 4 / 2 * 2, (int)(y - SeaStripPx), length / 4 * 2, (int)SeaStripPx), c);
            }
        }

        private static float Hash(int n)
        {
            uint h = (uint)n * 2654435761u;
            h ^= h >> 15;
            h *= 2246822519u;
            return ((h ^ h >> 13) & 0xFFFF) / 65535f;
        }

        // Одна строка моря: строка картинки row в масштабе px, плитками от from до to
        private static void DrawSeaStrip(SpriteBatch sb, Texture2D water, float y, int row, float px, float scroll, Color tint,
            float from, float to)
        {
            int rows = Math.Max(1, (int)(SeaStripPx / px));
            var source = new Rectangle(0, Math.Min(row, water.Height - rows), water.Width, rows);
            float width = water.Width * px;
            float x = MathF.Floor(-PositiveMod(scroll, width) / px) * px;
            while (x > from)
                x -= width;
            while (x + width <= from)
                x += width;
            for (; x < to; x += width)
                sb.Draw(water, new Vector2(x, y), source, tint, 0f, Vector2.Zero, px, SpriteEffects.None, 0f);
        }

        // Корабль стоит в одном месте мира: над океаном в ShipFromEdgeTiles от края
        private static void DrawShip(SpriteBatch sb, Vector2 half, Vector2 camera, float seaY, Color color, float time)
        {
            Texture2D ship = _ship.Value;
            float anchorX = (NobodysShoreWorldData.EdgeX + NobodysShoreWorldData.InlandDir * ShipFromEdgeTiles) * 16f;
            float centerX = half.X + (anchorX - camera.X) * ShipCloseness;
            float left = Snap(centerX - ship.Width * ArtPx / 2f);
            if (left > Main.screenWidth + ScreenMargin || left + ship.Width * ArtPx < -ScreenMargin)
                return;
            float bottom = LayerBottom(ShipBottomPx, half, camera, seaY);
            // Корабль смотрит носом в открытое море
            SpriteEffects flip = SunFlip;
            DrawReflection(sb, ship, left, bottom, flip, color, time, 0.6f);
            sb.Draw(ship, new Vector2(left, bottom - ship.Height * ArtPx), null, color, 0f, Vector2.Zero, ArtPx, flip, 0f);
        }

        // Подножие слоя на экране: от центра кадра на BottomPx, и сдвиг на долю SceneClosenessY от того,
        // насколько камера выше моря. Камера под водой — задник едет с миром: стоит над поверхностью,
        // а не тонет под ней. Координаты кратны арт-пикселю — пиксели слоя не дрожат
        private static float LayerBottom(float bottomPx, Vector2 half, Vector2 camera, float seaY)
        {
            float aboveSea = seaY - camera.Y;
            return Snap(half.Y + bottomPx + (aboveSea > 0f ? aboveSea * SceneClosenessY : aboveSea));
        }

        // Линия горизонта моря от середины кадра, px мира (вниз — плюс). За неё встаёт стена воды в финале Короля-краба.
        // Середина кадра в DrawBG та же, что здесь, поэтому годится и там
        internal static float HorizonFromCenter(Vector2 camera)
            => LayerBottom(Layers[0].BottomPx, Vector2.Zero, camera, NobodysShoreWorldData.WaterTopY * 16f) - SeaOverlap;

        // Насколько задник проявился: 0 — биома нет, 1 — море закрывает низ кадра целиком
        internal static float Presence => Visible && Main.BackgroundEnabled ? _presence : 0f;

        internal static Texture2D ShipTexture => _ship.Value;

        private static float Snap(float value) => MathF.Floor(value / ArtPx) * ArtPx;

        private static float PositiveMod(float value, float modulus) => (value % modulus + modulus) % modulus;
    }
}
