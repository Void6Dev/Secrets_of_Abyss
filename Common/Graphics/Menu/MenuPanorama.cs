using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics.Effects;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics.Menu
{
    // Панорама главного меню (тема AbyssMenu) — море в разрезе: сверху берег на закате, под водой Затопленный порт.
    // Камера всё время медленно едет вдоль берега, у каждого слоя своя скорость; слой замкнут в кольцо длиной Period.
    // Изредка за портом проплывает змей. Рисуется вместо ванильного фона (DrawBG), до логотипа и пунктов;
    // «Фон: выкл.» возвращает ванильное небо, титры идут на своём фоне.
    // Счёт в арт-пикселях; высота экрана — около BaseHeight, размер арт-пикселя (_pixel) целый. Сдвиги слоёв
    // округлены до экранного пикселя: ход плавный, а рисунок не дрожит.
    // Скалы, корабли и постройки — из задников Common/Backgrounds, своё — Assets/Textures/Menu
    public class MenuPanorama : ModSystem
    {
        private readonly struct Piece
        {
            public readonly string Texture;
            public readonly int X;          // левый край в начале пути камеры
            public readonly int Sink;       // на столько утоплен в дно
            public readonly bool Flip;
            public readonly float Sway;     // размах верхушки водорослей
            public readonly Glow Halo;

            public Piece(string texture, int x, int sink, bool flip = false, float sway = 0f, Glow halo = Glow.None)
            {
                Texture = texture;
                X = x;
                Sink = sink;
                Flip = flip;
                Sway = sway;
                Halo = halo;
            }
        }

        private enum Glow
        {
            None,
            Accent,    // друзы, кораллы, светильные водоросли
            Wide       // пятно света позади галеона
        }

        private sealed class Layer
        {
            public string Ground;
            public int GroundX;             // откуда начинается первая плитка дна
            public int Rise;                // верх картинки дна — на столько выше низа экрана
            public int Period;              // чётное число плиток дна: каждая вторая зеркальная
            public float Speed;             // арт-пикселей в секунду
            public Color Tint;
            public Piece[] Pieces;

            public Asset<Texture2D> GroundTexture, GroundGlow;
            public Asset<Texture2D>[] Textures, Glows;
            public int[] Tops;              // верх каждой постройки от верха картинки дна
        }

        private const string PortFolder = "SoADev/Common/Backgrounds/SunkenPort/";
        private const string ShoreFolder = "SoADev/Common/Backgrounds/Ocean/Ocean";
        private const string MenuFolder = "SoADev/Assets/Textures/Menu/";

        private const float BaseHeight = 540f;
        private const float SurfaceShare = 0.345f;      // уровень воды от верха экрана
        private const int HorizonAbove = 54;            // горизонт выше уровня воды
        private const int WaveReach = 6;                // выше и ниже этого гребень не ходит
        private const float LongestStep = 0.1f;         // секунд за кадр: после подвисания панорама не прыгает

        private const int IslandsRow = 8, ReefsRow = 30, ShipRow = 34;    // подножия гряд ниже горизонта
        private const int ShipX = 706, ShipPeriod = 1920;
        private const float SeaSpeedFar = 0.35f, SeaSpeedPerRow = 0.024f;
        private const float HorizonSpeed = 0.2f;

        private const int SwayRows = 3;                 // водоросли гнутся полосами такой высоты
        private const float SwaySpeed = 0.7f;

        private const float SerpentSpeed = 24f;
        private const float SerpentPauseMin = 40f, SerpentPauseMax = 95f;
        private const int SerpentStrip = 2;             // тело изгибается столбцами такой ширины
        private const float SerpentWave = 430f, SerpentBeat = 1.15f;    // длина волны тела и её ход
        private const float SerpentHeadBend = 1.5f, SerpentTailBend = 13f;

        private static readonly Color DuskHorizon = new(235, 158, 178), DuskIslands = new(199, 133, 163);
        private static readonly Color DuskReefs = new(158, 107, 148), DuskShip = new(158, 112, 153);
        private static readonly Color SunGlint = new(94, 82, 74, 0);
        private static readonly Color AccentHalo = new(16, 122, 150, 0), WideHalo = new(44, 96, 92, 0);
        private static readonly Color ShaftLight = new(32, 56, 60, 0);

        private static readonly (float At, Color Color)[] SkyTones =
        {
            (0f, new(46, 34, 92)), (0.45f, new(112, 66, 128)), (0.8f, new(206, 112, 122)), (1f, new(250, 164, 122)),
        };
        private const int SkySteps = 26;
        private static readonly (float At, Color Color)[] WaterTones =
        {
            (0f, new(30, 54, 152)), (0.25f, new(18, 52, 149)), (0.6f, new(12, 58, 141)), (0.86f, new(18, 78, 152)), (1f, new(10, 34, 88)),
        };
        private const int WaterSteps = 14;

        // Облака: вид ванильного облака, место по ширине экрана, высота, скорость, непрозрачность
        private static readonly (int Type, float X, int Y, float Speed, float Alpha)[] Clouds =
        {
            (17, 0.49f, 14, 1.1f, 0.6f), (3, 0.06f, 24, 1.7f, 0.8f), (12, 0.73f, 30, 1.4f, 0.85f), (7, 0.26f, 52, 2.2f, 0.7f), (1, 0.89f, 70, 2.6f, 0.7f),
        };
        private static readonly Color CloudTint = new(242, 178, 189);
        private const int CloudMargin = 200;

        // Лучи: место, сила, широкий ли
        private static readonly (float X, float Power, bool Wide)[] Shafts =
        {
            (0.12f, 0.85f, true), (0.24f, 0.6f, false), (0.45f, 0.95f, true), (0.58f, 0.55f, false), (0.77f, 0.8f, true), (0.97f, 0.5f, false),
        };
        private const float ShaftSpeed = 0.6f;

        private static readonly Layer Far = new()
        {
            Ground = "FarGround", GroundX = -140, Rise = 150, Period = 2880, Speed = 1.2f, Tint = new(126, 136, 194), Pieces = new Piece[]
            {
                new("FarCity", 40, 12), new("FarTower", 330, 12), new("FarArch", 392, 12), new("FarStacks", 640, 14), new("FarCliff", 790, 14),
                new("FarWreck", 1190, 14), new("FarStacks", 1490, 14, true), new("FarTower", 1790, 10), new("FarCity", 1860, 12, true),
                new("FarCliff", 2190, 14, true), new("FarWreck", 2580, 14, true),
            }
        };
        private static readonly Layer Middle = new()
        {
            Ground = "MidGround", GroundX = -300, Rise = 104, Period = 3360, Speed = 2.8f, Tint = new(114, 123, 175), Pieces = new Piece[]
            {
                new("MidRockA", -60, 14), new("MidGalleon", 96, 26, halo: Glow.Wide), new("MidKelpA", 420, 7, sway: 4f), new("MidKelpB", 462, 7, true, 3f),
                new("MidCrystal", 500, 8, halo: Glow.Accent), new("MidLantern", 560, 7, sway: 4f, halo: Glow.Accent), new("MidPier", 610, 14, true),
                new("MidGrassA", 985, 7, sway: 3f), new("MidFanB", 1046, 7, sway: 1f), new("MidRockB", 1096, 14), new("MidTubes", 1330, 7, halo: Glow.Accent),
                new("MidKelpB", 1424, 7, sway: 3f), new("MidKelpA", 1448, 7, true, 4f), new("MidWreck", 1560, 16), new("MidGrassB", 1846, 7, sway: 2f),
                new("MidFanA", 1888, 7, sway: 1f), new("MidColumns", 2006, 12), new("MidCrystal", 2246, 8, true, halo: Glow.Accent), new("MidRockA", 2356, 14, true),
                new("MidKelpA", 2502, 7, true, 4f), new("MidGrassA", 2566, 7, sway: 3f), new("MidArch", 2676, 10), new("MidLantern", 2872, 7, true, 4f, Glow.Accent),
                new("MidRockB", 2984, 14, true), new("MidFanB", 3222, 7, true, 1f),
            }
        };
        private static readonly Layer Near = new()
        {
            Ground = "NearGround", GroundX = 0, Rise = 64, Period = 3840, Speed = 5f, Tint = new(82, 89, 126), Pieces = new Piece[]
            {
                new("NearRockA", -70, 34), new("NearKelpA", 128, 7, true, 5f), new("NearAnchor", 196, 26), new("NearCrystal", 330, 10, halo: Glow.Accent),
                new("NearGrassA", 420, 7, sway: 4f), new("NearFanA", 560, 7, sway: 1f), new("NearRibs", 640, 14), new("NearKelpB", 830, 7, true, 4f),
                new("NearKelpA", 884, 7, sway: 5f), new("NearGrassB", 1036, 7, sway: 3f), new("NearRockB", 1126, 20), new("NearTubes", 1392, 9, halo: Glow.Accent),
                new("NearKelpA", 1530, 7, sway: 5f), new("NearKelpB", 1600, 7, sway: 4f), new("NearGrassA", 1648, 7, true, 4f), new("NearPosts", 1804, 14),
                new("NearFanB", 2006, 7, sway: 1f), new("NearCrystal", 2130, 10, true, halo: Glow.Accent), new("NearRockA", 2340, 34, true), new("NearKelpB", 2524, 7, true, 4f),
                new("NearLantern", 2650, 8, sway: 5f, halo: Glow.Accent), new("NearGrassB", 2776, 7, true, 3f), new("NearFanA", 2838, 7, true, 1f), new("NearAnchor", 2966, 26, true),
                new("NearKelpA", 3170, 7, sway: 5f), new("NearGrassA", 3252, 7, sway: 4f), new("NearRockB", 3398, 20, true), new("NearFanB", 3648, 7, true, 1f),
            }
        };

        private static Asset<Texture2D> _horizon, _islands, _reefs, _ship;
        private static Asset<Texture2D> _sea, _seaGlint, _shaft, _shaftWide, _waterline, _vignette, _serpent, _serpentGlow, _halo, _haloWide;
        private static bool _broken;

        private static float _clock;                    // часы игры в прошлом кадре
        private static double _time;                    // секунд в пути
        private static float _serpentX, _serpentPause;  // X — левый край картинки, куда бы змей ни плыл
        private static bool _serpentRight, _serpentStarted;
        private static int _serpentDepth;

        // Размер кадра в этом кадре: экранных пикселей в арт-пикселе и сам кадр в арт-пикселях
        private static int _pixel, _width, _height;

        private static bool Showing => Main.gameMenu && Main.BackgroundEnabled && !_broken && ModContent.GetInstance<AbyssMenu>() is { IsSelected: true }
            && !SkyManager.Instance["CreditsRoll"].IsActive();

        public override void Load()
        {
            if (Main.dedServ)
                return;

            foreach (Layer layer in new[] { Far, Middle, Near })
            {
                layer.GroundTexture = ModContent.Request<Texture2D>(PortFolder + layer.Ground);
                layer.GroundGlow = RequestGlow(layer.Ground);
                layer.Textures = Array.ConvertAll(layer.Pieces, p => ModContent.Request<Texture2D>(PortFolder + p.Texture));
                layer.Glows = Array.ConvertAll(layer.Pieces, p => RequestGlow(p.Texture));
            }
            _halo = ModContent.Request<Texture2D>(PortFolder + "Halo");
            _haloWide = ModContent.Request<Texture2D>(PortFolder + "HaloWide");
            _horizon = ModContent.Request<Texture2D>(ShoreFolder + "Horizon");
            _islands = ModContent.Request<Texture2D>(ShoreFolder + "Islands");
            _reefs = ModContent.Request<Texture2D>(ShoreFolder + "Reefs");
            _ship = ModContent.Request<Texture2D>(ShoreFolder + "Shipwreck");
            _sea = ModContent.Request<Texture2D>(MenuFolder + "Sea");
            _seaGlint = ModContent.Request<Texture2D>(MenuFolder + "Sea_Glint");
            _shaft = ModContent.Request<Texture2D>(MenuFolder + "LightShaft");
            _shaftWide = ModContent.Request<Texture2D>(MenuFolder + "LightShaft_Wide");
            _waterline = ModContent.Request<Texture2D>(MenuFolder + "Waterline");
            _vignette = ModContent.Request<Texture2D>(MenuFolder + "Vignette");
            _serpent = ModContent.Request<Texture2D>(MenuFolder + "Serpent");
            _serpentGlow = ModContent.Request<Texture2D>(MenuFolder + "Serpent_Glow");

            On_Main.DrawBG += DrawInsteadOfBackground;
            On_Main.DrawSunAndMoon += HideSunAndMoon;
        }

        private static Asset<Texture2D> RequestGlow(string name)
            => ModContent.RequestIfExists(PortFolder + name + "_Glow", out Asset<Texture2D> glow) ? glow : null;

        public override void Unload()
        {
            foreach (Layer layer in new[] { Far, Middle, Near })
            {
                layer.GroundTexture = layer.GroundGlow = null;
                layer.Textures = layer.Glows = null;
                layer.Tops = null;
            }
            _horizon = _islands = _reefs = _ship = null;
            _sea = _seaGlint = _shaft = _shaftWide = _waterline = _vignette = _serpent = _serpentGlow = _halo = _haloWide = null;
        }

        // Светила панорама закрывает, а мышь продолжала бы за них хвататься — и клик по пункту меню пропадал бы
        private static void HideSunAndMoon(On_Main.orig_DrawSunAndMoon orig, Main self, Main.SceneArea area, Color moonColor, Color sunColor, float mushroom)
        {
            if (Showing)
                Main.alreadyGrabbingSunOrMoon = false;
            else
                orig(self, area, moonColor, sunColor, mushroom);
        }

        private static void DrawInsteadOfBackground(On_Main.orig_DrawBG orig, Main self)
        {
            if (!Showing || !Loaded())
            {
                orig(self);
                return;
            }

            SpriteBatch sb = Main.spriteBatch;
            sb.End();
            try
            {
                Viewport view = Main.graphics.GraphicsDevice.Viewport;
                _pixel = Math.Max(1, (int)MathF.Round(view.Height / BaseHeight));
                _width = (view.Width + _pixel - 1) / _pixel;
                _height = (view.Height + _pixel - 1) / _pixel;
                Advance();

                // PointWrap: строки моря берутся из повторяющейся картинки
                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointWrap, DepthStencilState.None, RasterizerState.CullNone);
                try
                {
                    DrawScene(sb);
                }
                finally
                {
                    sb.End();
                }
                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
                sb.Draw(_vignette.Value, new Rectangle(0, 0, view.Width, view.Height), Color.White);
                sb.End();
            }
            catch (Exception exception)
            {
                // Сломалось — остаётся ванильный фон, в лог один раз
                _broken = true;
                ModContent.GetInstance<MenuPanorama>().Mod.Logger.Warn("Menu panorama failed: " + exception);
            }
            finally
            {
                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, DepthStencilState.None, Main.Rasterizer, null,
                    Main.CurrentFrameFlags.Hacks.CurrentBackgroundMatrixForCreditsRoll);
            }
        }

        private static bool Loaded()
        {
            foreach (Layer layer in new[] { Far, Middle, Near })
            {
                if (layer.Textures == null || !layer.GroundTexture.IsLoaded || layer.GroundGlow is { IsLoaded: false }
                    || Array.Exists(layer.Textures, t => !t.IsLoaded) || Array.Exists(layer.Glows, t => t is { IsLoaded: false }))
                    return false;
                layer.Tops ??= PlaceOnGround(layer);
            }
            foreach (Asset<Texture2D> texture in new[] { _horizon, _islands, _reefs, _ship, _sea, _seaGlint, _shaft, _shaftWide, _waterline, _vignette, _serpent, _serpentGlow, _halo, _haloWide })
            {
                if (!texture.IsLoaded)
                    return false;
            }
            return true;
        }

        // Дно неровное: постройка стоит на самом низком месте под собой, так она нигде не висит
        private static int[] PlaceOnGround(Layer layer)
        {
            Texture2D ground = layer.GroundTexture.Value;
            var data = new Color[ground.Width * ground.Height];
            ground.GetData(data);
            var surface = new int[ground.Width];
            for (int x = 0; x < ground.Width; x++)
            {
                // Трава и кочки тонкие: дно — там, где сплошь до низа картинки
                int y = ground.Height;
                while (y > 0 && data[(y - 1) * ground.Width + x].A > 0)
                    y--;
                surface[x] = y;
            }

            var tops = new int[layer.Pieces.Length];
            for (int i = 0; i < tops.Length; i++)
            {
                Piece piece = layer.Pieces[i];
                Texture2D texture = layer.Textures[i].Value;
                int low = 0;
                for (int x = 0; x < texture.Width; x += 4)
                {
                    int along = piece.X + x - layer.GroundX;
                    int tile = (int)MathF.Floor(along / (float)ground.Width), inside = along - tile * ground.Width;
                    low = Math.Max(low, surface[(tile & 1) == 0 ? inside : ground.Width - 1 - inside]);
                }
                tops[i] = low + piece.Sink - texture.Height;
            }
            return tops;
        }

        private static void Advance()
        {
            float now = Main.GlobalTimeWrappedHourly, step = Math.Clamp(now - _clock, 0f, LongestStep);
            _clock = now;
            _time += step;

            int length = _serpent.Value.Width;
            if (!_serpentStarted)
            {
                // Меню открывается, когда змей уже вплывает справа
                _serpentStarted = true;
                _serpentX = _width * 0.7f;
                _serpentDepth = 30;
            }
            if (_serpentPause > 0f)
            {
                _serpentPause -= step;
                if (_serpentPause <= 0f)
                {
                    _serpentRight = Main.rand.NextBool();
                    _serpentDepth = Main.rand.Next(24, 52);
                    _serpentX = _serpentRight ? -length : _width;
                }
                return;
            }
            _serpentX += (_serpentRight ? SerpentSpeed : -SerpentSpeed) * step;
            if (_serpentRight ? _serpentX > _width : _serpentX < -length)
                _serpentPause = Main.rand.NextFloat(SerpentPauseMin, SerpentPauseMax);
        }

        private static void DrawScene(SpriteBatch sb)
        {
            int surface = (int)(_height * SurfaceShare), horizon = surface - HorizonAbove;
            DrawBands(sb, SkyTones, SkySteps, 0, horizon + 4);
            DrawClouds(sb);
            DrawSea(sb, horizon, surface + WaveReach);
            DrawRow(sb, _horizon.Value, 120, HorizonSpeed, horizon + 1, DuskHorizon);
            DrawRow(sb, _islands.Value, 420, SeaSpeed(IslandsRow), horizon + IslandsRow, DuskIslands);
            DrawShoreReflection(sb, horizon);
            DrawRow(sb, _reefs.Value, 260, SeaSpeed(ReefsRow), horizon + ReefsRow, DuskReefs);
            Draw(sb, _ship.Value, ShipLeft(), horizon + ShipRow - _ship.Value.Height, DuskShip);

            DrawBands(sb, WaterTones, WaterSteps, surface + WaveReach, _height);
            DrawLayer(sb, Far);
            DrawSerpent(sb, surface);
            DrawShafts(sb, surface);
            DrawLayer(sb, Middle);
            DrawLayer(sb, Near);
            DrawWaterline(sb, surface);
        }

        #region Берег

        private static void DrawClouds(SpriteBatch sb)
        {
            foreach ((int type, float x, int y, float speed, float alpha) in Clouds)
            {
                Asset<Texture2D> cloud = TextureAssets.Cloud[type];
                if (!cloud.IsLoaded)
                    continue;
                int left = Shift(x * _width + CloudMargin + _time * speed, _width + CloudMargin * 2) - CloudMargin * _pixel;
                // У ванильных облаков арт-пиксель уже 2x2
                sb.Draw(cloud.Value, new Vector2(left, y * _pixel), null, CloudTint * alpha, 0f, Vector2.Zero, _pixel / 2f, SpriteEffects.None, 0f);
            }
        }

        // Чем ближе строка моря, тем быстрее она едет; гряды стоят на своих строках и едут вместе с ними
        private static float SeaSpeed(int row) => SeaSpeedFar + SeaSpeedPerRow * row;

        private static void DrawSea(SpriteBatch sb, int from, int to)
        {
            Texture2D sea = _sea.Value, glint = _seaGlint.Value;
            for (int y = from; y < to; y++)
            {
                int row = y - from, shift = Shift(_time * SeaSpeed(row), sea.Width), along = shift / _pixel, line = Math.Min(row, sea.Height - 1);
                int left = -(shift % _pixel);
                sb.Draw(sea, new Vector2(left, y * _pixel), new Rectangle(along, line, _width + 1, 1), Color.White, 0f, Vector2.Zero, _pixel, SpriteEffects.None, 0f);

                // Солнечная дорожка: гребни вспыхивают под самым солнцем
                int half = (int)((10f + row * 0.55f) * (1f + 0.4f * MathF.Sin(row * 1.7f + (float)(_time * 0.9 % MathHelper.TwoPi))));
                sb.Draw(glint, new Vector2(left + (_width / 2 - half) * _pixel, y * _pixel), new Rectangle(along + _width / 2 - half, line, half * 2, 1),
                    SunGlint, 0f, Vector2.Zero, _pixel, SpriteEffects.None, 0f);
            }
        }

        private static int ShipLeft()
        {
            int left = -Shift(_time * SeaSpeed(ShipRow) - ShipX, ShipPeriod);
            return left < -_ship.Value.Width * _pixel ? left + ShipPeriod * _pixel : left;
        }

        private const int ReflectionRows = 12;

        // Под рифами и кораблём — их строки снизу вверх, гаснут к зрителю и колышутся
        private static void DrawShoreReflection(SpriteBatch sb, int horizon)
        {
            for (int row = 0; row < ReflectionRows; row++)
            {
                float fade = 0.42f * (1f - row / (float)ReflectionRows);
                int wobble = row < 2 ? 0 : (int)MathF.Round(MathF.Sin(row * 0.9f + (float)(_time * 0.8 % MathHelper.TwoPi))) * _pixel;
                Texture2D reefs = _reefs.Value, ship = _ship.Value;
                for (int x = -Shift(_time * SeaSpeed(ReefsRow) + 260, reefs.Width) + wobble; x < _width * _pixel; x += reefs.Width * _pixel)
                    Draw(sb, reefs, x, horizon + ReefsRow + row, DuskReefs * fade, new Rectangle(0, reefs.Height - 1 - row, reefs.Width, 1));
                Draw(sb, ship, ShipLeft() + wobble, horizon + ShipRow + row, DuskShip * fade, new Rectangle(0, ship.Height - 1 - row, ship.Width, 1));
            }
        }

        private static void DrawRow(SpriteBatch sb, Texture2D texture, int offset, float speed, int bottom, Color color)
        {
            for (int x = -Shift(offset + _time * speed, texture.Width); x < _width * _pixel; x += texture.Width * _pixel)
                Draw(sb, texture, x, bottom - texture.Height, color);
        }

        #endregion

        #region Под водой

        private static void DrawLayer(SpriteBatch sb, Layer layer)
        {
            int groundTop = _height - layer.Rise, shift = Shift(_time * layer.Speed, layer.Period), period = layer.Period * _pixel;
            for (int i = 0; i < layer.Pieces.Length; i++)
            {
                Piece piece = layer.Pieces[i];
                Texture2D texture = layer.Textures[i].Value;
                int left = piece.X * _pixel - shift;
                if (left < -texture.Width * _pixel)
                    left += period;
                if (left >= _width * _pixel)
                    continue;

                int top = groundTop + layer.Tops[i];
                float breath = 0.9f + 0.1f * MathF.Sin((float)(_time * 0.9 % MathHelper.TwoPi) + piece.X);
                if (piece.Halo == Glow.Wide)
                    DrawHalo(sb, _haloWide.Value, left, texture.Width / 2, top + texture.Height / 2, WideHalo * breath);
                DrawSwaying(sb, texture, left, top, piece, layer.Tint);
                if (layer.Glows[i] is { } glow)
                    DrawSwaying(sb, glow.Value, left, top, piece, Color.White * breath);
                if (piece.Halo == Glow.Accent)
                    DrawHalo(sb, _halo.Value, left, texture.Width / 2, top + texture.Height * 2 / 5, AccentHalo * breath);
            }

            Texture2D ground = layer.GroundTexture.Value;
            int tile = (int)MathF.Floor((shift / (float)_pixel - layer.GroundX) / ground.Width);
            for (int x = (layer.GroundX + tile * ground.Width) * _pixel - shift; x < _width * _pixel; x += ground.Width * _pixel, tile++)
            {
                bool flip = (tile & 1) != 0;
                Draw(sb, ground, x, groundTop, layer.Tint, null, flip);
                if (layer.GroundGlow is { } glow)
                    Draw(sb, glow.Value, x, groundTop, Color.White * 0.9f, null, flip);
            }
        }

        private static void DrawSwaying(SpriteBatch sb, Texture2D texture, int left, int top, Piece piece, Color color)
        {
            if (piece.Sway <= 0f)
            {
                Draw(sb, texture, left, top, color, null, piece.Flip);
                return;
            }
            float time = (float)(_time * SwaySpeed % MathHelper.TwoPi);
            for (int row = 0; row < texture.Height; row += SwayRows)
            {
                float up = 1f - row / (float)texture.Height;
                int bend = (int)MathF.Round(piece.Sway * up * MathF.Sin(time + piece.X - up * 2.2f));
                Draw(sb, texture, left + bend * _pixel, top + row, color, new Rectangle(0, row, texture.Width, Math.Min(SwayRows, texture.Height - row)), piece.Flip);
            }
        }

        private static void DrawHalo(SpriteBatch sb, Texture2D halo, int left, int centerX, int centerY, Color color)
            => Draw(sb, halo, left + (centerX - halo.Width / 2) * _pixel, centerY - halo.Height / 2, color);

        private static void DrawShafts(SpriteBatch sb, int surface)
        {
            int span = _width + _shaftWide.Value.Width;
            for (int i = 0; i < Shafts.Length; i++)
            {
                (float x, float power, bool wide) = Shafts[i];
                Texture2D shaft = wide ? _shaftWide.Value : _shaft.Value;
                int left = _width * _pixel - Shift(_time * ShaftSpeed - x * span, span);
                float light = power * (0.72f + 0.28f * MathF.Sin((float)(_time * (0.21 + i * 0.037) % MathHelper.TwoPi) + i * 2.1f));
                Draw(sb, shaft, left, surface + 1, ShaftLight * light);
            }
        }

        // Картинка вытянута в линию, плывёт она волной от головы к хвосту; хвост ходит шире
        private static void DrawSerpent(SpriteBatch sb, int surface)
        {
            if (_serpentPause > 0f)
                return;
            Texture2D body = _serpent.Value, glow = _serpentGlow.Value;
            float beat = (float)(_time * SerpentBeat % MathHelper.TwoPi);
            int left = (int)MathF.Round(_serpentX * _pixel);
            int top = surface + _serpentDepth + (int)MathF.Round(4f * MathF.Sin((float)(_time * 0.3 % MathHelper.TwoPi)));
            for (int x = 0; x < body.Width; x += SerpentStrip)
            {
                int width = Math.Min(SerpentStrip, body.Width - x);
                int at = left + (_serpentRight ? body.Width - x - width : x) * _pixel;
                if (at + width * _pixel < 0 || at >= _width * _pixel)
                    continue;
                float along = x / (float)body.Width;
                float bend = MathHelper.Lerp(SerpentHeadBend, SerpentTailBend, along * along) * MathF.Sin(x / SerpentWave * MathHelper.TwoPi - beat);
                var strip = new Rectangle(x, 0, width, body.Height);
                int y = top + (int)MathF.Round(bend);
                Draw(sb, body, at, y, Color.White, strip, _serpentRight);
                Draw(sb, glow, at, y, Color.White * 0.85f, strip, _serpentRight);
            }
        }

        // Срез воды: гребень и отсвет под ним; соседние столбцы одной высоты — одним куском
        private static void DrawWaterline(SpriteBatch sb, int surface)
        {
            Texture2D line = _waterline.Value;
            int bottom = surface + WaveReach, start = 0, height = Crest(0);
            for (int x = 1; x <= _width; x++)
            {
                int next = x < _width ? Crest(x) : int.MinValue;
                if (next == height)
                    continue;
                Fill(sb, start, surface + height, x - start, bottom - surface - height, WaterTones[0].Color);
                sb.Draw(line, new Rectangle(start * _pixel, (surface + height) * _pixel, (x - start) * _pixel, line.Height * _pixel),
                    new Rectangle(0, 0, 1, line.Height), Color.White);
                start = x;
                height = next;
            }
        }

        private static int Crest(int x)
        {
            float Wave(float length, double speed, float phase) => MathF.Sin(x / length + phase + (float)(_time * speed % MathHelper.TwoPi));
            return (int)MathF.Round(2.2f * Wave(37f, 0.55, 0f) + 1.6f * Wave(17f, -0.8, 1f) + 1.2f * Wave(71f, 0.3, 2f));
        }

        #endregion

        // Путь по кольцу длиной period, экранные пиксели от нуля
        private static int Shift(double path, int period) => (int)((path % period + period) % period * _pixel);

        private static void Draw(SpriteBatch sb, Texture2D texture, int left, int top, Color color, Rectangle? source = null, bool flip = false)
        {
            if (left + texture.Width * _pixel > 0 && left < _width * _pixel)
                sb.Draw(texture, new Vector2(left, top * _pixel), source, color, 0f, Vector2.Zero, _pixel, flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
        }

        private static void Fill(SpriteBatch sb, int x, int y, int width, int height, Color color)
            => sb.Draw(TextureAssets.MagicPixel.Value, new Rectangle(x * _pixel, y * _pixel, width * _pixel, height * _pixel), new Rectangle(0, 0, 1, 1), color);

        // Ровные полосы от from до to: тон берётся ступенями
        private static void DrawBands(SpriteBatch sb, (float At, Color Color)[] tones, int steps, int from, int to)
        {
            for (int i = 0; i < steps; i++)
            {
                int top = from + (to - from) * i / steps, bottom = from + (to - from) * (i + 1) / steps;
                float at = i / (float)steps;
                int tone = 0;
                while (tone < tones.Length - 2 && at > tones[tone + 1].At)
                    tone++;
                float share = (at - tones[tone].At) / (tones[tone + 1].At - tones[tone].At);
                Fill(sb, 0, top, _width, bottom - top, Color.Lerp(tones[tone].Color, tones[tone + 1].Color, share));
            }
        }
    }
}
