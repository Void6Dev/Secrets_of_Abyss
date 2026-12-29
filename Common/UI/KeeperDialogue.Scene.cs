using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;

namespace SoADev.Common.UI
{
    // Иллюминатор — окно в её мир: за ней море и небо как сейчас в игре.
    //   - небо и вода по времени суток: день, закат и рассвет, ночь; в кровавую луну небо и
    //     вода красные (Docs/Story.md: «вода в океане краснеет»), луна красная и крупнее;
    //   - ночью звёзды мерцают, днём солнце, облака и изредка чайка;
    //   - когда маяк горит (как у неё смена: 18:30–5:30), над ней вращается луч: уходит вбок,
    //     укорачивается, светит на нас (небо и она сама теплеют, _beamFlare), уходит в другую сторону;
    //   - по воде бегут блики, в дождь небо серее и идут косые капли.
    // Рисуется кодом в арт-пикселях (56x56, круг радиусом 28) и выводится вдвое крупнее, под кольцо
    // Porthole из листа. Цвета ступенями с дизерингом Байера. Середину закрывает она сама, так что
    // всё, что должно быть видно, стоит по краям
    public partial class KeeperDialogue
    {
        private const int SceneSize = 56;           // арт-пикселей; на экране 112
        private const int SceneOffset = 24;         // от угла иллюминатора до диска
        private const float SceneRadius = 28f;
        private const int Horizon = 35;
        private const int SkySteps = 5;
        private const int SeaSteps = 3;

        private const float BeamTurnPerTick = MathHelper.TwoPi / 520f;   // оборот за ~9 с
        // Лампа за ней: луч виден в небе по бокам от тульи
        private static readonly Vector2 BeamSource = new(28f, 9f);
        private const float BeamReach = 36f;
        private const float FlareSky = 0.22f;       // насколько теплеет небо, когда луч смотрит на нас
        private const float BeamSpread = 0.3f;
        private const float BeamSeaGlint = 0.12f;   // насколько луч добавляет бликов на воде со своей стороны

        private static readonly Color BeamTint = new(255, 228, 165);

        private struct Palette
        {
            public Color SkyTop, SkyHorizon, SeaTop, SeaBottom;

            public Palette(Color skyTop, Color skyHorizon, Color seaTop, Color seaBottom)
            {
                SkyTop = skyTop; SkyHorizon = skyHorizon; SeaTop = seaTop; SeaBottom = seaBottom;
            }

            public static Palette Lerp(Palette a, Palette b, float t) => new(
                Color.Lerp(a.SkyTop, b.SkyTop, t), Color.Lerp(a.SkyHorizon, b.SkyHorizon, t),
                Color.Lerp(a.SeaTop, b.SeaTop, t), Color.Lerp(a.SeaBottom, b.SeaBottom, t));
        }

        private static readonly Palette DayPalette = new(new(70, 130, 210), new(160, 205, 235), new(72, 124, 180), new(28, 58, 108));
        private static readonly Palette DuskPalette = new(new(52, 48, 110), new(236, 140, 92), new(128, 82, 96), new(36, 32, 70));
        private static readonly Palette NightPalette = new(new(10, 14, 36), new(32, 44, 88), new(26, 38, 74), new(8, 12, 30));
        private static readonly Palette BloodPalette = new(new(34, 4, 12), new(132, 26, 32), new(112, 20, 30), new(34, 4, 10));
        private static readonly Color RainGrey = new(70, 78, 92);

        // Звёзды: x, y и фаза мерцания. Стоят по краям неба — середину закрывает она
        private static readonly (int x, int y, float phase)[] Stars =
        {
            (4, 19, 0.1f), (8, 14, 1.7f), (6, 25, 3.1f), (37, 4, 0.6f), (42, 7, 2.4f),
            (49, 13, 4.0f), (3, 30, 5.2f), (52, 24, 1.2f), (33, 2, 2.9f), (54, 30, 4.6f),
        };
        private static readonly Vector2 MoonAt = new(45f, 10f);
        private static readonly Vector2 SunAt = new(44f, 9f);   // справа: слева блик стекла

        private static readonly float[] Bayer =
        {
            0f / 16, 8f / 16, 2f / 16, 10f / 16,
            12f / 16, 4f / 16, 14f / 16, 6f / 16,
            3f / 16, 11f / 16, 1f / 16, 9f / 16,
            15f / 16, 7f / 16, 13f / 16, 5f / 16,
        };

        private static Texture2D _scene;
        private static readonly Color[] _scenePixels = new Color[SceneSize * SceneSize];
        private static float _beamTurn;
        private static float _beamFlare;        // 0..1: луч смотрит на нас

        private const int GullPeriod = 900;
        private const int GullTicks = 260;

        private static void UpdateScene()
        {
            _beamTurn = (_beamTurn + BeamTurnPerTick) % MathHelper.TwoPi;
            if (_scene == null || _scene.IsDisposed)
                _scene = new Texture2D(Main.graphics.GraphicsDevice, SceneSize, SceneSize);

            Palette pal = CurrentPalette(out float night);
            float rain = Main.raining ? MathHelper.Clamp(Math.Max(Main.cloudAlpha, Main.maxRaining) * 1.4f, 0f, 0.8f) : 0f;
            bool blood = Main.bloodMoon && !Main.dayTime;
            bool lampOn = !Main.dayTime || Main.time >= 50400.0 || Main.time < 3600.0;
            float t = _time;

            // Луч вращается: cos — вбок (с длиной), sin > 0 — к нам (вспышка у лампы)
            float side = MathF.Cos(_beamTurn), toward = MathF.Sin(_beamTurn);
            float reach = BeamReach * Math.Abs(side);
            _beamFlare = lampOn ? MathF.Pow(Math.Max(0f, toward), 6f) * MathHelper.Lerp(0.4f, 1f, night) : 0f;
            float beamStrength = lampOn ? MathHelper.Lerp(0.5f, 1.1f, night) * (toward > 0f ? 1f : 0.6f) : 0f;

            for (int y = 0; y < SceneSize; y++)
            {
                for (int x = 0; x < SceneSize; x++)
                {
                    int i = y * SceneSize + x;
                    float dx = x + 0.5f - SceneSize / 2f, dy = y + 0.5f - SceneSize / 2f;
                    if (dx * dx + dy * dy > SceneRadius * SceneRadius)
                    {
                        _scenePixels[i] = Color.Transparent;
                        continue;
                    }

                    float dither = Bayer[(y & 3) * 4 + (x & 3)];
                    Color c;
                    if (y < Horizon)
                    {
                        float k = Quantize(y / (float)Horizon, SkySteps, dither);
                        c = Color.Lerp(pal.SkyTop, pal.SkyHorizon, k);
                        if (!blood)
                            c = Color.Lerp(c, pal.SkyHorizon, Quantize(CloudAt(x, y, t), 2, dither) * (0.75f - night * 0.55f));
                    }
                    else
                    {
                        float k = Quantize((y - Horizon) / (float)(SceneSize - Horizon), SeaSteps, dither);
                        c = Color.Lerp(pal.SeaTop, pal.SeaBottom, k);
                        // Блики на воде: короткие светлые штрихи бегут вбок, каждый ряд своей скоростью.
                        // Со стороны, куда смотрит луч, бликов больше и они тёплые
                        int row = y - Horizon;
                        float lit = beamStrength > 0f && (x + 0.5f - BeamSource.X) * side > 0f
                            ? beamStrength * Math.Max(0f, 1f - Math.Abs(x + 0.5f - BeamSource.X) / (reach + 6f)) : 0f;
                        float wave = MathF.Sin(x * 0.9f + row * 2.3f - t * (0.05f + row * 0.012f));
                        if (wave > 0.93f - row * 0.01f - lit * BeamSeaGlint * 2f)
                            c = Color.Lerp(c, lit > 0.1f ? BeamTint : pal.SkyHorizon, 0.55f);
                    }

                    if (_beamFlare > 0f && y < Horizon)
                        c = AddLight(c, BeamTint, Quantize(_beamFlare, 4, dither) * FlareSky);

                    if (rain > 0f)
                        c = Color.Lerp(c, RainGrey * (0.4f + 0.6f * (1f - night)), rain * 0.5f);

                    if (beamStrength > 0f && y < Horizon)
                        c = AddLight(c, BeamTint, Quantize(BeamAt(x, y, side, reach), 3, dither) * beamStrength * 0.6f);

                    c.A = 255;
                    _scenePixels[i] = c;
                }
            }

            // Звёзды, луна, солнце — поверх неба
            if (night > 0.2f && rain < 0.5f)
            {
                foreach ((int sx, int sy, float phase) in Stars)
                {
                    float tw = 0.5f + 0.5f * MathF.Sin(t * 0.05f + phase * 3f);
                    float bright = (night - 0.2f) * (0.45f + 0.55f * tw) * (1f - rain);
                    Plot(sx, sy, Color.Lerp(pal.SkyTop, Color.White, bright));
                }
            }
            if (night > 0.3f)
                DrawMoon(blood, night);
            else if (night < 0.3f && rain < 0.4f)
                DrawSun(1f - night / 0.3f);

            if (Main.dayTime && night < 0.3f && rain < 0.3f)
                DrawGull();

            if (rain > 0f)
                DrawRainStreaks(rain);

            _scene.SetData(_scenePixels);
        }

        // Сколько света луча в арт-пикселе: клин от лампы вбок, к концу шире и бледнее
        private static float BeamAt(int x, int y, float side, float reach)
        {
            float dx = (x + 0.5f - BeamSource.X) * Math.Sign(side);
            if (dx <= 0f || dx > reach || reach < 1f)
                return 0f;
            float half = 1f + dx * BeamSpread;
            float across = Math.Abs(y + 0.5f - BeamSource.Y) / half;
            if (across >= 1f)
                return 0f;
            return (1f - across) * (1f - dx / (reach + 4f));
        }

        // Облака: две плоские гряды медленно плывут по небу
        private static float CloudAt(int x, int y, float t)
        {
            float low = MathF.Sin((x + t * 0.03f) * 0.21f) + 0.6f * MathF.Sin((x + t * 0.03f) * 0.47f + 2f);
            float high = MathF.Sin((x + t * 0.018f) * 0.16f + 4f) + 0.5f * MathF.Sin((x + t * 0.018f) * 0.39f);
            float a = 1f - Math.Abs(y - 27f) / Math.Max(0.5f, 2.6f * low), b = 1f - Math.Abs(y - 9f) / Math.Max(0.5f, 2.2f * high);
            return MathHelper.Clamp(Math.Max(low > 0.2f ? a : 0f, high > 0.2f ? b : 0f), 0f, 1f);
        }

        // Чайка пролетает справа налево за шляпой: два взмаха — два кадра
        private static void DrawGull()
        {
            int t = _time % GullPeriod;
            if (t >= GullTicks)
                return;
            int x = SceneSize - (int)(t * (SceneSize + 6f) / GullTicks), y = 12 + (int)(MathF.Sin(t * 0.05f) * 2f);
            int wing = t / 14 % 2 == 0 ? -1 : 1;
            Color body = new(246, 248, 252), tip = new(120, 132, 156);
            Plot(x, y, body);
            Plot(x - 1, y + Math.Min(0, wing), body);
            Plot(x + 1, y + Math.Min(0, wing), body);
            Plot(x - 2, y + wing, tip);
            Plot(x + 2, y + wing, tip);
        }

        private static Palette CurrentPalette(out float night)
        {
            if (Main.dayTime)
            {
                float p = (float)(Main.time / Main.dayLength);
                float dusk = Math.Max(Math.Max(0f, 1f - p / 0.1f), Math.Max(0f, (p - 0.86f) / 0.14f));
                night = dusk * 0.4f;
                return Palette.Lerp(DayPalette, DuskPalette, dusk);
            }

            float q = (float)(Main.time / Main.nightLength);
            float edge = Math.Max(Math.Max(0f, 1f - q / 0.08f), Math.Max(0f, (q - 0.92f) / 0.08f));
            night = 1f - edge * 0.6f;
            Palette dark = Main.bloodMoon ? BloodPalette : NightPalette;
            return Palette.Lerp(dark, DuskPalette, edge);
        }

        private static void DrawMoon(bool blood, float night)
        {
            Color moon = blood ? new Color(230, 60, 60) : new Color(226, 232, 214);
            Color shade = blood ? new Color(150, 24, 30) : new Color(168, 176, 170);
            int r = blood ? 3 : 2;
            int cx = (int)MoonAt.X, cy = (int)MoonAt.Y;
            for (int y = -r; y <= r; y++)
            {
                for (int x = -r; x <= r; x++)
                {
                    float d = MathF.Sqrt(x * x + y * y);
                    if (d > r + 0.3f)
                        continue;
                    Color c = x + y > 1 ? shade : moon;
                    Plot(cx + x, cy + y, Color.Lerp(Get(cx + x, cy + y), c, Math.Min(1f, night * 1.2f)));
                }
            }
            if (blood)
            {
                // Красный ореол вокруг: глаз открыт
                for (int y = -r - 2; y <= r + 2; y++)
                    for (int x = -r - 2; x <= r + 2; x++)
                    {
                        float d = MathF.Sqrt(x * x + y * y);
                        if (d > r + 0.3f && d < r + 2.3f)
                            Plot(cx + x, cy + y, AddLight(Get(cx + x, cy + y), new Color(255, 40, 40), 0.25f * (r + 2.3f - d) / 2f));
                    }
            }
        }

        private static void DrawSun(float day)
        {
            int cx = (int)SunAt.X, cy = (int)SunAt.Y;
            for (int y = -2; y <= 2; y++)
                for (int x = -2; x <= 2; x++)
                {
                    float d = MathF.Sqrt(x * x + y * y);
                    if (d <= 1.6f)
                        Plot(cx + x, cy + y, Color.Lerp(Get(cx + x, cy + y), new Color(255, 246, 200), day));
                    else if (d <= 2.6f)
                        Plot(cx + x, cy + y, AddLight(Get(cx + x, cy + y), new Color(255, 230, 150), 0.35f * day));
                }
        }

        // Косые капли: пары пикселей, сдвигаются вниз-влево, у каждой свой столбец и скорость
        private static void DrawRainStreaks(float rain)
        {
            int drops = (int)(6 + rain * 12);
            Color drop = new(210, 222, 240);
            for (int k = 0; k < drops; k++)
            {
                float speed = 0.5f + (k * 37 % 10) * 0.035f;
                float y0 = (_time * speed + k * 53) % (SceneSize + 8) - 4;
                int x0 = (int)((k * 97 + 11 - y0 * 0.5f) % SceneSize + SceneSize) % SceneSize;
                int y = (int)y0;
                // Капля — три пикселя наискосок, к хвосту бледнее
                for (int j = 0; j < 3; j++)
                    Plot(x0 + j, y - j * 2, Color.Lerp(Get(x0 + j, y - j * 2), drop, (0.75f - j * 0.22f) * (0.5f + rain * 0.5f)));
            }
        }

        private static float Quantize(float t, int steps, float dither) =>
            MathHelper.Clamp(MathF.Floor(t * steps + dither) / steps, 0f, 1f);

        private static Color AddLight(Color c, Color light, float k)
        {
            if (k <= 0f)
                return c;
            return new Color(
                Math.Min(255, c.R + (int)(light.R * k)),
                Math.Min(255, c.G + (int)(light.G * k)),
                Math.Min(255, c.B + (int)(light.B * k)), c.A);
        }

        // Пиксель сцены, только внутри круга (за кругом прозрачно — не трогаем)
        private static void Plot(int x, int y, Color c)
        {
            if (x < 0 || y < 0 || x >= SceneSize || y >= SceneSize)
                return;
            int i = y * SceneSize + x;
            if (_scenePixels[i].A == 0)
                return;
            c.A = 255;
            _scenePixels[i] = c;
        }

        private static Color Get(int x, int y) =>
            x < 0 || y < 0 || x >= SceneSize || y >= SceneSize ? Color.Transparent : _scenePixels[y * SceneSize + x];

        private static void DrawScene(SpriteBatch sb, Vector2 port, float a)
        {
            if (_scene == null || _scene.IsDisposed)
                UpdateScene();
            sb.Draw(_scene, port + new Vector2(SceneOffset), null, Color.White * a, 0f, Vector2.Zero, 2f, SpriteEffects.None, 0f);
        }
    }
}
