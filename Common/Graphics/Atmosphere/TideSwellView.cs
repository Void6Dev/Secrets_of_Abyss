using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.Graphics.Effects;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems.Tide;
using SoADev.Content.Biomes;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Волны шторма (TideSwell) на экране. Вода мира остаётся в своих тайлах, меняется только её картинка.
    //
    // Ваниль держит воду готовой в Main.waterTarget и кладёт её в кадр одним куском, после сущностей и пыли.
    // Перед этим куском рисуем её сами: всё как есть, а у моря — столбцами, где верхние StretchPx воды
    // растянуты вверх до гребня. На суше, куда зашла волна, — вода из моря напротив. Ванильный кусок в этот
    // миг подменён пустой картинкой. В режимах света без кэша (Main.drawToScreen) волн не видно.
    //
    // Позади гребня — та же толща, что за водой (DrawMurk, зовёт OceanBackdrop), а за ней — вторая череда
    // валов, темнее. Поверх воды — пена (DrawFoam), с гребней ветер срывает капли (Spray). Лучи, отражение и кромку
    // поднимает вместе с волной экранный фильтр: высоты ему даёт Heights (TideUnderwater.fx)
    public class TideSwellView : ModSystem
    {
        public const int ColumnPx = 2;                  // арт-пиксель
        public const float StretchPx = 64f;             // на такой глубине вода уже стоит на месте; то же в TideUnderwater.fx

        private const int CrestStep = 4;                // столбцов между точками, где вал посчитан
        private const int MarginPx = 64;                // за край кадра
        private const int AboveMirrorPx = 4;            // кромку воды ваниль рисует чуть выше уровня

        // ---------- Пена ----------
        private const float FoamFrom = 0.44f, FoamFull = 0.8f;      // высота вала (0..1), с которой гребень белеет
        private const int FoamRowsMax = 4;                          // арт-пикселей в толщину
        private const float FoamAlpha = 0.85f;
        private const float FoamCellPx = 14f;                       // размер клочьев
        private const float MinFoamLight = 0.22f;                   // ночью пена видна чуть-чуть
        private const int SwashFoamPx = 6;                          // белая кромка воды, зашедшей на берег
        private static readonly Vector3 FoamTint = new(0.80f, 0.93f, 1f);

        // ---------- Дальняя череда ----------
        private static readonly Vector3 FarTint = new(0.30f, 0.36f, 0.86f);     // между морем задника и водой мира
        private static readonly Vector3 FarCrestTint = new(0.62f, 0.72f, 1.25f); // кромка гребня

        // ---------- Брызги ----------
        private const float SprayFrom = 0.72f;                      // срывает только с высоких гребней
        private const float SprayPerTick = 1.6f;                    // попыток за тик на экран в полный шторм
        private const float SprayWindPx = 5f;
        private const float WallHitAt = 0.55f;                      // вал дорос до этой высоты у стенки — удар
        private const float WallHitFarPx = 1500f;                   // дальше не видно и не слышно
        private const float NextTick = 1f / 60f;

        // Столбцы с одинаковым верхом — одним прямоугольником
        private struct Strip
        {
            public int Left, Width;
            public int Top;         // гребень, px мира
            public int Floor;       // море: ровный уровень, суша: грунт
            public int Depth;       // сколько воды под зеркалом растянуто
            public int Source;      // левый край картинки воды, px мира
            public int Far;         // гребень дальней череды, px мира
            public bool Land;
        }

        private static Strip[] _strips = new Strip[256];
        private static int _count;
        private static int _level;

        private static Color[] _heightPixels = Array.Empty<Color>();
        private static float[] _crests = Array.Empty<float>();      // высота вала 0..1 по тем же столбцам
        private static float[] _farCrests = Array.Empty<float>();   // и дальней череды
        private static int _from;                                   // px мира: левый столбец
        private static Texture2D _heights;
        private static RenderTarget2D _empty, _hidden;

        // Высоты волны для фильтра: столбец — ColumnPx мира, R — доля TideSwell.MaxRaisePx
        internal static Texture2D Heights => _heights;
        internal static float HeightsLeftPx => _from;
        internal static bool Visible => _count > 0;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            On_Main.CheckMonoliths += MeasureBeforeFrame;
            On_OverlayManager.Draw += DrawInsteadOfWater;
        }

        public override void Unload()
        {
            ShowVanillaWater();
            Texture2D heights = _heights, empty = _empty;
            _heights = null;
            _empty = null;
            Main.QueueMainThreadAction(() =>
            {
                heights?.Dispose();
                empty?.Dispose();
            });
        }

        #region Обмер кадра

        // Камера уже стоит, рисовать ещё не начали
        private static void MeasureBeforeFrame(On_Main.orig_CheckMonoliths orig)
        {
            orig();
            ShowVanillaWater();
            _count = 0;
            if (Main.gameMenu || Main.mapFullscreen || !TideSwell.Active)
                return;

            _level = (int)TideSwell.Level;
            int from = Math.Max((int)Main.screenPosition.X - MarginPx, TideSwell.LeftTile * 16) / ColumnPx * ColumnPx;
            int to = Math.Min((int)Main.screenPosition.X + Main.screenWidth + MarginPx, (TideSwell.RightTile + 1) * 16);
            bool offscreen = _level + StretchPx < Main.screenPosition.Y || _level - TideSwell.MaxRaisePx > Main.screenPosition.Y + Main.screenHeight;
            if (from >= to || offscreen)
                return;

            int columns = (to - from + ColumnPx - 1) / ColumnPx;
            if (_heightPixels.Length < columns)
            {
                _heightPixels = new Color[columns];
                _crests = new float[columns];
                _farCrests = new float[columns];
            }
            _from = from;
            FillCrests(_crests, columns, x => TideSwell.CrestAt(x));
            FillCrests(_farCrests, columns, TideSwell.FarCrestAt);
            for (int c = 0; c < columns; c++)
            {
                int x = from + c * ColumnPx;
                bool water = TideSwell.TryGetSurfaceFor(x + 1f, _crests[c], out float surface, out float floor);
                // Фильтру нужна вся высота, а не только та, что над грунтом
                _heightPixels[c] = new Color((byte)(water ? Math.Clamp((TideSwell.Level - surface) / TideSwell.MaxRaisePx, 0f, 1f) * 255f : 0f), (byte)0, (byte)0, (byte)255);
                if (water)
                    AddColumn(x, surface, floor, _farCrests[c]);
            }
            UploadHeights(columns);
        }

        // Вал считаем через CrestStep столбцов, между ними — по прямой: самая мелкая волна вшестеро длиннее шага
        private static void FillCrests(float[] crests, int columns, Func<float, float> crestAt)
        {
            float left = crestAt(_from + 1f);
            for (int c = 0; c < columns; c += CrestStep)
            {
                float right = crestAt(_from + (c + CrestStep) * ColumnPx + 1f);
                for (int k = 0; k < CrestStep && c + k < columns; k++)
                    crests[c + k] = MathHelper.Lerp(left, right, k / (float)CrestStep);
                left = right;
            }
        }

        private static void AddColumn(int x, float surface, float floor, float farCrest)
        {
            TideSwell.GetWater(x, out bool land, out float depth, out float seaX);
            var strip = new Strip
            {
                Left = x, Width = ColumnPx, Land = land,
                Top = (int)MathF.Round(surface / ColumnPx) * ColumnPx,
                Floor = land ? (int)MathF.Ceiling(floor / ColumnPx) * ColumnPx : _level,
                Depth = (int)Math.Min(depth, StretchPx),
                Source = (int)seaX,
                Far = land ? int.MaxValue : _level - (int)MathF.Round(TideSwell.FarRaiseFor(x + 1f, farCrest) / ColumnPx) * ColumnPx,
            };
            if (_count > 0)
            {
                ref Strip last = ref _strips[_count - 1];
                if (last.Left + last.Width == x && last.Top == strip.Top && last.Floor == strip.Floor && last.Depth == strip.Depth
                    && last.Land == land && last.Far == strip.Far && last.Source + last.Width == strip.Source)
                {
                    last.Width += ColumnPx;
                    return;
                }
            }
            if (_count == _strips.Length)
                Array.Resize(ref _strips, _count * 2);
            _strips[_count++] = strip;
        }

        private static void UploadHeights(int columns)
        {
            if (_heights == null || _heights.IsDisposed || _heights.Width != columns)
            {
                _heights?.Dispose();
                _heights = new Texture2D(Main.graphics.GraphicsDevice, columns, 1);
            }
            _heights.SetData(_heightPixels, 0, columns);
        }

        #endregion

        #region Вода

        private static void DrawInsteadOfWater(On_OverlayManager.orig_Draw orig, OverlayManager self, SpriteBatch sb, RenderLayers layer, bool beginSpriteBatch)
        {
            bool scene = ReferenceEquals(self, Overlays.Scene);
            if (scene && layer == RenderLayers.ForegroundWater)
                ShowVanillaWater();
            orig(self, sb, layer, beginSpriteBatch);
            if (scene && layer == RenderLayers.ForegroundWater && _count > 0)
                DrawFoam(sb);
            if (scene && layer == RenderLayers.Entities && _count > 0 && Main.waterTarget is { IsDisposed: false })
            {
                DrawWater(sb, Main.waterTarget);
                HideVanillaWater();
            }
        }

        private static void HideVanillaWater()
        {
            if (_empty == null || _empty.IsDisposed)
            {
                _empty = new RenderTarget2D(Main.graphics.GraphicsDevice, 1, 1);
                _empty.SetData(new[] { Color.Transparent });
            }
            _hidden = Main.waterTarget;
            Main.waterTarget = _empty;
        }

        private static void ShowVanillaWater()
        {
            if (_hidden == null)
                return;
            Main.waterTarget = _hidden;
            _hidden = null;
        }

        private static void DrawWater(SpriteBatch sb, Texture2D water)
        {
            int left = (int)Main.sceneWaterPos.X, top = (int)Main.sceneWaterPos.Y;
            int right = left + water.Width, bottom = top + water.Height;
            int mirror = _level - AboveMirrorPx;
            int bandTop = _level - (int)TideSwell.MaxRaisePx - AboveMirrorPx, bandBottom = _level + (int)StretchPx;

            Copy(sb, water, left, top, right, bandTop);
            Copy(sb, water, left, bandBottom, right, bottom);

            int x = left;
            for (int i = 0; i < _count; i++)
            {
                ref Strip strip = ref _strips[i];
                if (strip.Left > x)
                    Copy(sb, water, x, bandTop, strip.Left, bandBottom);
                x = strip.Left + strip.Width;

                int crest = strip.Top - AboveMirrorPx;
                if (strip.Land)
                {
                    Stretch(sb, water, strip, crest, strip.Floor, mirror, mirror + strip.Floor - crest);
                    Copy(sb, water, strip.Left, strip.Floor, x, bandBottom);
                    continue;
                }
                int still = _level + strip.Depth;
                Stretch(sb, water, strip, crest, still, mirror, still);
                Copy(sb, water, strip.Left, still, x, bandBottom);
            }
            Copy(sb, water, x, bandTop, right, bandBottom);
        }

        // Кусок воды как есть. Координаты — px мира
        private static void Copy(SpriteBatch sb, Texture2D water, int left, int top, int right, int bottom)
        {
            int originX = (int)Main.sceneWaterPos.X, originY = (int)Main.sceneWaterPos.Y;
            top = Math.Max(top, originY);
            bottom = Math.Min(bottom, originY + water.Height);
            if (right > left && bottom > top)
                sb.Draw(water, new Vector2(left, top) - Main.screenPosition, new Rectangle(left - originX, top - originY, right - left, bottom - top), Color.White);
        }

        private static void Stretch(SpriteBatch sb, Texture2D water, in Strip strip, int top, int bottom, int sourceTop, int sourceBottom)
        {
            if (bottom <= top || sourceBottom <= sourceTop)
                return;
            var source = new Rectangle(strip.Source - (int)Main.sceneWaterPos.X, sourceTop - (int)Main.sceneWaterPos.Y, strip.Width, sourceBottom - sourceTop);
            sb.Draw(water, new Vector2(strip.Left, top) - Main.screenPosition, source, Color.White, 0f, Vector2.Zero,
                new Vector2(1f, (bottom - top) / (float)source.Height), SpriteEffects.None, 0f);
        }

        #endregion

        #region Толща

        // Позади гребня: тот же цвет и тот же порт, что за водой у самого зеркала. Сначала дальняя череда:
        // видно её только там, где она выше ближней
        internal static void DrawMurk(SpriteBatch sb, Color murk, float presence)
        {
            Vector3 sky = Main.ColorOfTheSkies.ToVector3() * presence;
            Color body = new(FarTint * sky) { A = murk.A }, crest = new(FarCrestTint * sky) { A = murk.A };
            for (int i = 0; i < _count; i++)
            {
                ref Strip strip = ref _strips[i];
                if (strip.Far >= strip.Top)
                    continue;
                Fill(sb, strip.Left, strip.Far, strip.Width, strip.Top - strip.Far, body);
                Fill(sb, strip.Left, strip.Far, strip.Width, ColumnPx, crest);
            }

            for (int i = 0; i < _count; i++)
            {
                ref Strip strip = ref _strips[i];
                int floor = strip.Land ? strip.Floor : _level / ColumnPx * ColumnPx + ColumnPx;
                Fill(sb, strip.Left, strip.Top, strip.Width, floor - strip.Top, murk);
                if (SunkenPortBackdrop.Ready)
                    SunkenPortBackdrop.AddCrest(new Rectangle(strip.Left, strip.Top, strip.Width, floor - strip.Top), presence);
            }
        }

        private static void Fill(SpriteBatch sb, int left, int top, int width, int height, Color color)
            => sb.Draw(TextureAssets.MagicPixel.Value, new Rectangle(left - (int)Main.screenPosition.X, top - (int)Main.screenPosition.Y, width, height), color);

        #endregion

        #region Пена и брызги

        // Клочья едут вместе с валом и рвутся по шуму: сверху сплошь, ниже — реже. На гребне пена толще,
        // за гребнем тянется тонкий след. На суше белеет сама кромка воды
        private static void DrawFoam(SpriteBatch sb)
        {
            float ride = (float)(TideStorm.Clock * TideSwell.MainWaveSpeedPx % 65536.0) * NobodysShoreWorldData.InlandDir;
            float strength = TideStorm.Strength;
            int tile = int.MinValue;
            Color light = default;
            for (int i = 0; i < _count; i++)
            {
                Strip strip = _strips[i];
                for (int x = strip.Left; x < strip.Left + strip.Width; x += ColumnPx)
                {
                    if (x >> 4 != tile)
                    {
                        tile = x >> 4;
                        light = FoamLight(tile, strip.Top >> 4);
                    }

                    float crest = MathHelper.Clamp((_crests[(x - _from) / ColumnPx] - FoamFrom) / (FoamFull - FoamFrom), 0f, 1f) * strength;
                    float clump = Noise((x - ride) / FoamCellPx);
                    int rows = (int)(crest * (0.45f + clump) * FoamRowsMax + 0.25f);
                    if (strip.Land && strip.Floor - strip.Top <= SwashFoamPx)
                        rows = Math.Max(rows, (strip.Floor - strip.Top) / ColumnPx);
                    for (int row = 0; row < rows; row++)
                    {
                        // Нижние ряды — с просветами
                        if (row > 0 && Noise((x - ride) / 5f + row * 37f) < row * 0.24f)
                            continue;
                        Fill(sb, x, strip.Top + (row - 1) * ColumnPx, ColumnPx, ColumnPx, light * (FoamAlpha * (1f - 0.18f * row)));
                    }
                }
            }
        }

        private static Color FoamLight(int tileX, int tileY)
        {
            Vector3 light = Lighting.GetColor(tileX, tileY - 1).ToVector3();
            return new Color(FoamTint * Vector3.Max(light, new Vector3(MinFoamLight)));
        }

        // Гладкий шум 0..1
        private static float Noise(float at)
        {
            float cell = MathF.Floor(at), t = at - cell;
            return MathHelper.Lerp(Hash((int)cell), Hash((int)cell + 1), t * t * (3f - 2f * t));
        }

        private static float Hash(int n)
        {
            uint h = (uint)n * 2654435761u;
            h ^= h >> 15;
            h *= 2246822519u;
            return ((h ^ h >> 13) & 0xFFFF) / 65535f;
        }

        public override void PostUpdateDusts()
        {
            if (Main.dedServ || !Visible || Main.gamePaused)
                return;
            SprayFromCrests();
            HitWalls();
        }

        private static void SprayFromCrests()
        {
            float tries = SprayPerTick * TideStorm.Strength * TideStorm.Strength;
            for (; tries > 0f && Main.rand.NextFloat() < tries; tries--)
            {
                float x = Main.screenPosition.X + Main.rand.NextFloat(Main.screenWidth);
                if (TideSwell.CrestAt(x) < SprayFrom || !TideSwell.TryGetSurface(x, out float surface, out _))
                    continue;
                float wind = Main.windSpeedCurrent * SprayWindPx;
                for (int k = Main.rand.Next(2, 5); k > 0; k--)
                {
                    var velocity = new Vector2(wind * Main.rand.NextFloat(0.5f, 1.1f), -Main.rand.NextFloat(0.6f, 2.4f));
                    SoAParticles.SpawnDroplet(new Vector2(x + Main.rand.NextFloat(-10f, 10f), surface - 2f), velocity,
                        TideWaterFx.SprayColor * Main.rand.NextFloat(0.35f, 0.7f), life: Main.rand.Next(22, 44), gravity: 0.1f, drag: 0.985f);
                }
            }
        }

        // Вал дошёл до скалы: столб брызг вверх и назад, всплеск
        private static void HitWalls()
        {
            foreach (TideSwell.Wall wall in TideSwell.Walls)
            {
                float x = wall.X - wall.Side * 4f;
                if (Math.Abs(x - Main.screenPosition.X - Main.screenWidth / 2f) > WallHitFarPx)
                    continue;
                float now = TideSwell.CrestAt(x), before = TideSwell.CrestAt(x, -NextTick);
                if (before >= WallHitAt || now < WallHitAt || !TideSwell.TryGetSurface(x, out float surface, out _))
                    continue;

                float power = TideStorm.Strength;
                var at = new Vector2(x, surface);
                int drops = (int)(24 * power);
                for (int i = 0; i < drops; i++)
                {
                    var velocity = new Vector2(-wall.Side * Main.rand.NextFloat(-0.4f, 3f), -Main.rand.NextFloat(2f, 4f + 5f * power));
                    SoAParticles.SpawnStreak(at - new Vector2(wall.Side * Main.rand.NextFloat(12f), 0f), velocity, TideWaterFx.SprayColor * 0.8f,
                        Main.rand.NextFloat(1.4f, 2.6f), gravity: 0.26f, life: Main.rand.Next(24, 44), lengthPerSpeed: 2f);
                }
                SoAParticles.SpawnGlow(at, Vector2.Zero, TideWaterFx.SprayColor * (0.3f * power), 14f, 70f, 18);
                TideWaterFx.AddRipple(at, 0.6f * power);
                SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.55f, PitchVariance = 0.25f, Volume = 0.45f * power, MaxInstances = 3 }, at);
            }
        }

        #endregion
    }
}
