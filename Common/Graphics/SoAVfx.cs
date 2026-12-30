using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using SoADev.Common.Graphics.SandFormation;

namespace SoADev.Common.Graphics
{
    // Общие визуальные примитивы поверх готовых шейдеров мода (SoADev:CrabAura / SoADev:CrabRing)
    // и переиспользуемых текстур. Инкапсулируют свап спрайтбатча в Immediate+Additive и обратно,
    // чтобы вызывающие (босс, снаряды) не дублировали Begin/End-бойлерплейт.
    public static class SoAVfx
    {
        private static Asset<Texture2D> _blob;
        private static Asset<Texture2D> _noise;
        private static Asset<Texture2D> _softGlow;
        private static Asset<Texture2D> _softStreak;
        private static Asset<Texture2D> _trailNoise;
        private static bool _softGlowChecked;
        private static bool _softStreakChecked;
        private static bool _trailNoiseChecked;
        private static Texture2D _quad;

        // BeamDistortion.png — звезда-вспышка с лучами, а НЕ мягкое пятно. Раньше ею
        // рисовалось любое свечение, отсюда колючий вид эффектов. Теперь она нужна только
        // там, где вспышка задумана (аура SoADev:CrabAura крутит именно её, луч Sharded Spear)
        // и как запасной вариант, пока нет текстур из Docs/SpriteSpecs.md, раздел «VFX».
        public static Texture2D Blob =>
            (_blob ??= ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/BeamDistortion", AssetRequestMode.ImmediateLoad)).Value;

        // Мягкое круглое пятно — свечения, капли, ореолы (DrawTintedGlow)
        public static Texture2D SoftGlow =>
            LoadOptional(ref _softGlow, ref _softGlowChecked, "SoADev/Assets/Textures/Vfx/SoftGlow");

        // Мягкий вытянутый штрих — линии, блики, ореол древка, дуги (DrawTintedQuad, DrawTravellingArcs)
        public static Texture2D SoftStreak =>
            LoadOptional(ref _softStreak, ref _softStreakChecked, "SoADev/Assets/Textures/Vfx/SoftStreak");

        // Шум ленты SoATrail: горизонтальные струи, бесшовный. Серым по чёрному — шейдер
        // читает яркость. Без файла лента берёт общий WaveNoise
        public static Texture2D TrailNoise =>
            LoadOptional(ref _trailNoise, ref _trailNoiseChecked, "SoADev/Assets/Textures/Vfx/TrailNoise", Noise);

        // Белый квад для шейдеров с процедурной формой: они текстуру не читают, им нужна
        // только геометрия с uv 0..1 на всю площадь. Создаётся кодом — рисовать тут нечего.
        // MagicPixel не годится: у него uv не на всю текстуру (см. память про source rect)
        public static Texture2D Quad
        {
            get
            {
                if (_quad == null || _quad.IsDisposed)
                {
                    _quad = new Texture2D(Main.graphics.GraphicsDevice, 4, 4);
                    Color[] white = new Color[16];
                    System.Array.Fill(white, Color.White);
                    _quad.SetData(white);
                }
                return _quad;
            }
        }

        // Пузырь: тонкий светлый обод, едва заметная заливка и блик сверху-слева.
        // Рисуется кодом, как Quad: премультиплицированный белый, цвет задаёт вызывающий
        private const int BubbleSize = 32;
        private static Texture2D _bubble;
        public static Texture2D Bubble
        {
            get
            {
                if (_bubble == null || _bubble.IsDisposed)
                {
                    _bubble = new Texture2D(Main.graphics.GraphicsDevice, BubbleSize, BubbleSize);
                    Color[] pixels = new Color[BubbleSize * BubbleSize];
                    float radius = BubbleSize / 2f - 1f;
                    Vector2 center = new(BubbleSize / 2f - 0.5f);
                    Vector2 highlight = center + new Vector2(-0.38f, -0.38f) * radius;
                    for (int y = 0; y < BubbleSize; y++)
                    {
                        for (int x = 0; x < BubbleSize; x++)
                        {
                            Vector2 at = new(x, y);
                            float d = Vector2.Distance(at, center) / radius;          // 0 — центр, 1 — край
                            float rim = MathHelper.Clamp(1f - System.Math.Abs(d - 0.86f) / 0.14f, 0f, 1f);
                            float fill = d < 1f ? 0.12f : 0f;
                            float shine = MathHelper.Clamp(1f - Vector2.Distance(at, highlight) / (radius * 0.24f), 0f, 1f);
                            float alpha = MathHelper.Clamp(rim * rim * 0.9f + fill + shine * shine, 0f, 1f);
                            pixels[y * BubbleSize + x] = Color.White * alpha;
                        }
                    }
                    _bubble.SetData(pixels);
                }
                return _bubble;
            }
        }

        // Клуб пыли кадрами: 6 фаз жизни, 3 варианта, по 24×24 пикселя арта. Края рассыпаются
        // порогом по матрице Байера — пиксель либо есть, либо нет, как в спрайтах вокруг.
        // Создаётся кодом при первой отрисовке
        public const int PuffCell = 24;
        public const int PuffFrames = 6;
        public const int PuffVariants = 3;
        private static Texture2D _puffAtlas;
        private static readonly int[] Bayer4 = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

        public static Texture2D PuffAtlas
        {
            get
            {
                if (_puffAtlas == null || _puffAtlas.IsDisposed)
                    _puffAtlas = BuildPuffAtlas();
                return _puffAtlas;
            }
        }

        private static Texture2D BuildPuffAtlas()
        {
            int width = PuffCell * PuffFrames;
            int height = PuffCell * PuffVariants;
            Color[] pixels = new Color[width * height];
            System.Random random = new(20261109);

            for (int variant = 0; variant < PuffVariants; variant++)
            {
                float[] noise = new float[PuffCell * PuffCell];
                for (int i = 0; i < noise.Length; i++)
                    noise[i] = (float)random.NextDouble();
                SmoothNoise(noise, PuffCell, 2);

                for (int frame = 0; frame < PuffFrames; frame++)
                {
                    float age = frame / (PuffFrames - 1f);
                    float radius = MathHelper.Lerp(5.5f, 11.2f, (float)System.Math.Pow(age, 0.6f));
                    for (int y = 0; y < PuffCell; y++)
                    {
                        for (int x = 0; x < PuffCell; x++)
                        {
                            float dx = x - 11.5f;
                            float dy = y - 11.5f;
                            float distance = (float)System.Math.Sqrt(dx * dx + dy * dy) / radius;
                            float n = noise[y * PuffCell + x];
                            float density = 1f - distance + (n - 0.5f) * 1.5f;
                            float bayer = (Bayer4[(y & 3) * 4 + (x & 3)] + 0.5f) / 16f;
                            if (density <= 0.08f + age * 0.5f + age * bayer * 0.55f)
                                continue;

                            float shade = 0.5f + (-dy / radius) * 0.42f + (n - 0.5f) * 0.5f;
                            byte tone = (byte)(shade > 0.62f ? 255 : shade > 0.36f ? 205 : 150);
                            int px = frame * PuffCell + x;
                            int py = variant * PuffCell + y;
                            pixels[py * width + px] = new Color(tone, tone, tone, (byte)255);
                        }
                    }
                }
            }

            Texture2D atlas = new(Main.graphics.GraphicsDevice, width, height);
            atlas.SetData(pixels);
            return atlas;
        }

        // Клуб из круглых комьев: ком растёт, отплывает от середины и тает сам по себе. Два размера
        // с одним пикселем — крупный клуб не превращается в крупные квадраты
        public const int CloudVariants = 4;
        private const int CloudBlobs = 12;
        private static readonly Texture2D[] _clouds = new Texture2D[2];

        public static int CloudCell(bool large) => large ? PuffCell * 2 : PuffCell;

        public static Texture2D CloudAtlas(bool large)
        {
            ref Texture2D atlas = ref _clouds[large ? 1 : 0];
            if (atlas == null || atlas.IsDisposed)
                atlas = BuildCloudAtlas(CloudCell(large));
            return atlas;
        }

        private static Texture2D BuildCloudAtlas(int cell)
        {
            int width = cell * PuffFrames;
            int height = cell * CloudVariants;
            Color[] pixels = new Color[width * height];
            System.Random random = new(20261224);
            float middle = (cell - 1) * 0.5f;

            for (int variant = 0; variant < CloudVariants; variant++)
            {
                Vector2[] centers = new Vector2[CloudBlobs];
                float[] radii = new float[CloudBlobs];
                float[] lives = new float[CloudBlobs];
                for (int i = 0; i < CloudBlobs; i++)
                {
                    float angle = (i + (float)random.NextDouble() * 0.8f) / CloudBlobs * MathHelper.TwoPi;
                    float away = i == 0 ? 0f : 0.35f + 0.5f * (float)random.NextDouble();
                    centers[i] = new Vector2((float)System.Math.Cos(angle), (float)System.Math.Sin(angle) * 0.72f) * away;
                    radii[i] = i == 0 ? 0.36f : 0.15f + 0.19f * (float)random.NextDouble();
                    lives[i] = i == 0 ? 0.6f : 0.35f + 0.7f * (float)random.NextDouble();
                }

                for (int frame = 0; frame < PuffFrames; frame++)
                {
                    float age = (frame + 0.35f) / PuffFrames;
                    for (int i = CloudBlobs - 1; i >= 0; i--)
                    {
                        float own = age / lives[i];
                        if (own >= 1f)
                            continue;
                        float radius = radii[i] * middle * (0.7f + 0.55f * (float)System.Math.Sqrt(own)) * (float)System.Math.Sqrt(1f - own * own);
                        Vector2 center = new Vector2(middle) + centers[i] * middle * (0.5f + 0.42f * age);
                        center.Y -= age * middle * 0.12f;
                        StampBlob(pixels, width, new Rectangle(frame * cell, variant * cell, cell, cell), center, radius);
                    }
                }
            }

            Texture2D atlas = new(Main.graphics.GraphicsDevice, width, height);
            atlas.SetData(pixels);
            return atlas;
        }

        // Свет сверху слева, тень снизу справа — три тона, без полутонов
        private static void StampBlob(Color[] pixels, int width, Rectangle cell, Vector2 center, float radius)
        {
            if (radius < 0.8f)
                return;
            for (int y = 0; y < cell.Height; y++)
            {
                for (int x = 0; x < cell.Width; x++)
                {
                    float dx = (x - center.X) / radius;
                    float dy = (y - center.Y) / radius;
                    if (dx * dx + dy * dy > 1f)
                        continue;
                    float light = -dx * 0.45f - dy * 0.9f;
                    byte tone = (byte)(light > 0.42f ? 255 : light > -0.4f ? 208 : 158);
                    pixels[(cell.Y + y) * width + cell.X + x] = new Color(tone, tone, tone, (byte)255);
                }
            }
        }

        private static void SmoothNoise(float[] field, int size, int passes)
        {
            float[] copy = new float[field.Length];
            for (int pass = 0; pass < passes; pass++)
            {
                System.Array.Copy(field, copy, field.Length);
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        int left = (x + size - 1) % size;
                        int right = (x + 1) % size;
                        int up = (y + size - 1) % size;
                        int down = (y + 1) % size;
                        field[y * size + x] = (copy[y * size + x] * 2f + copy[y * size + left] + copy[y * size + right]
                            + copy[up * size + x] + copy[down * size + x]) / 6f;
                    }
                }
            }
            // Сглаживание сжимает разброс: растягиваем обратно на 0..1
            float min = 1f;
            float max = 0f;
            foreach (float v in field)
            {
                min = System.Math.Min(min, v);
                max = System.Math.Max(max, v);
            }
            float span = System.Math.Max(0.001f, max - min);
            for (int i = 0; i < field.Length; i++)
                field[i] = (field[i] - min) / span;
        }

        // Текстура, которую пользователь ещё может не нарисовать: пока файла нет, рисуем
        // старой звездой, чтобы эффект не пропал. Проверяем один раз за загрузку мода
        private static Texture2D LoadOptional(ref Asset<Texture2D> asset, ref bool checkedOnce, string path,
            Texture2D fallback = null)
        {
            if (!checkedOnce)
            {
                checkedOnce = true;
                ModContent.RequestIfExists(path, out asset, AssetRequestMode.ImmediateLoad);
            }
            return asset?.Value ?? fallback ?? Blob;
        }

        public static Texture2D Noise =>
            (_noise ??= ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/WaveNoise", AssetRequestMode.ImmediateLoad)).Value;

        // Настоящий аддитив для премультиплицированного цвета: источник * 1 + приёмник * 1.
        // Ванильный BlendState.Additive умножает источник на ЕГО ЖЕ альфу (SourceAlpha), поэтому
        // принятое в моде свечение «цвет с A = 0» в нём не рисовалось вообще: вспышки, телеграфы
        // (тень слэма, линия рывка, маркер приземления, столб бреши), глаза, аура ярости, тело
        // ударной волны, дуги броска копья — всё умножалось на ноль. Цвет с альфой здесь тоже
        // корректен: премультиплицированный rgb просто складывается с кадром.
        private static BlendState _glowBlend;
        public static BlendState GlowBlend => _glowBlend ??= new BlendState
        {
            ColorSourceBlend = Blend.One,
            AlphaSourceBlend = Blend.One,
            ColorDestinationBlend = Blend.One,
            AlphaDestinationBlend = Blend.One,
        };

        // Цвет с A = 0: в премультиплицированном AlphaBlend (батч сущностей и игрока) такой
        // цвет не перекрывает фон, а складывается с ним — свечение без смены батча
        public static Color Additive(Color color)
        {
            color.A = 0;
            return color;
        }

        // Добавить спрайт в слой отрисовки игрока (PlayerDrawLayer). pos — экранные координаты
        public static void AddPlayerDraw(ref PlayerDrawSet drawInfo, Texture2D tex, Vector2 pos, Color color,
            float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects = SpriteEffects.None, Rectangle? source = null)
        {
            drawInfo.DrawDataCache.Add(new DrawData(tex, pos, source, color, rotation, origin, scale, effects, 0));
        }

        // Экранная точка на сетке арт-пикселей героя: его спрайт начинается в целой точке экрана
        // (drawInfo.Position, сдвиг по ступенькам уже в нём) и идёт шагом в 2 px. Мелкий спрайт в руке,
        // поставленный сюда чётной точкой origin, без поворота совпадает с пикселями героя
        public static Vector2 OnPlayerGrid(Vector2 screen, Vector2 drawPosition)
        {
            Vector2 corner = (drawPosition - Main.screenPosition).Floor();
            Vector2 offset = screen - corner;
            return corner + new Vector2(MathF.Round(offset.X / 2f), MathF.Round(offset.Y / 2f)) * 2f;
        }

        // Локальное преобразование поверх камеры: все Begin/End этого класса его соблюдают, поэтому
        // эффекты, которые сами переключают батч посреди отрисовки сущности (глоу, аура), не
        // выпадают из него. Сейчас им пользуется разворот короля (силуэт раскрывается из узкого).
        // Экранные пиксели; по умолчанию Identity. Ставить и снимать только парой
        // BeginLocalTransform / EndLocalTransform
        private static Matrix _localTransform = Matrix.Identity;

        internal static Matrix WorldTransform => _localTransform * Main.GameViewMatrix.TransformationMatrix;

        public static void BeginLocalTransform(SpriteBatch sb, Matrix screenSpaceTransform)
        {
            sb.End();
            _localTransform = screenSpaceTransform;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, Main.Rasterizer, null, WorldTransform);
        }

        public static void EndLocalTransform(SpriteBatch sb)
        {
            sb.End();
            _localTransform = Matrix.Identity;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, Main.Rasterizer, null, WorldTransform);
        }

        // Сжатие по горизонтали вокруг точки мира: scaleX = 1 — без изменений
        public static Matrix HorizontalSquash(Vector2 worldCenter, float scaleX) => Squash(worldCenter, new Vector2(scaleX, 1f));

        // Сжатие по осям вокруг точки мира. (1, 0.3) кладёт круг «на землю» в перспективе
        public static Matrix Squash(Vector2 worldCenter, Vector2 scale)
        {
            Vector2 c = worldCenter - Main.screenPosition;
            return Matrix.CreateTranslation(-c.X, -c.Y, 0f) * Matrix.CreateScale(scale.X, scale.Y, 1f)
                * Matrix.CreateTranslation(c.X, c.Y, 0f);
        }

        // Свап в аддитивный Immediate-режим (для шейдеров/свечения) и обратно в обычную отрисовку.
        // Пара строго симметрична: на каждый BeginAdditive — свой EndAdditive.
        public static void BeginAdditive(SpriteBatch sb)
        {
            sb.End();
            sb.Begin(SpriteSortMode.Immediate, GlowBlend, null, null, ClipAwareRasterizer, null,
                WorldTransform);
        }

        public static void EndAdditive(SpriteBatch sb)
        {
            sb.End();
            // Сэмплер — как у ванильного батча сущностей: с линейным мылились и сам спрайт, и все, кто рисуется после него
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, ClipAwareRasterizer, null, WorldTransform);
        }

        // Внутри BeginClippedAbove батч перезапускают сами эффекты (шлейфы, ауры). Без этого
        // первый же такой перезапуск отключал обрезку, и туша вылезала сквозь грунт целиком
        private static bool _clipActive;
        // Без обрезки — ванильный: когда гравитация игрока перевёрнута, он отсекает другую сторону квадов, и с
        // обычным CullCounterClockwise эффекты пропадали
        internal static RasterizerState ClipAwareRasterizer => _clipActive ? ScissorRasterizer : Main.Rasterizer;

        // Свап в Immediate + обычный AlphaBlend — для шейдеров непрозрачной пыли/дыма,
        // где аддитив дал бы «свечение». Закрывать тем же EndAdditive (он восстанавливает Deferred).
        public static void BeginAlphaImmediate(SpriteBatch sb)
        {
            sb.End();
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, null, null, ClipAwareRasterizer, null,
                WorldTransform);
        }

        // То же самое, но с точечной фильтрацией и в паре с EndPixelBatch — для
        // пиксель-артных эффектов. Внутри обычной пары Begin/EndAdditive сэмплер
        // по умолчанию (линейный), от которого мелкие детали мылятся.
        public static void BeginPixelImmediate(SpriteBatch sb)
        {
            sb.End();
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, ClipAwareRasterizer, null,
                WorldTransform);
        }

        // То же для множества мелких пиксельных квадов без шейдера (PixelLightning, капли):
        // в Immediate каждый Draw — отдельный вызов отрисовки, сотни пикселей роняли кадр.
        // Закрывать EndPixelBatch или следующим Begin*
        public static void BeginPixelDeferred(SpriteBatch sb)
        {
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, ClipAwareRasterizer, null,
                WorldTransform);
        }

        // Возврат в состояние ванильного батча сущностей. insidePlayer — эффект рисуется из
        // прохода игрока (снаряд в heldProj): там батч Immediate, и в Deferred спрайт снаряда
        // ушёл бы в конец очереди — поверх руки, которая должна его держать
        public static void EndPixelBatch(SpriteBatch sb, bool insidePlayer = false)
        {
            sb.End();
            sb.Begin(insidePlayer ? SpriteSortMode.Immediate : SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, ClipAwareRasterizer, null,
                WorldTransform);
        }

        public static readonly Color DangerColor = new(255, 72, 26);
        public static readonly Color SafeColor = new(90, 230, 255);

        // Телеграфы боя свиты говорят на трёх языках: кто бьёт, видно по рисунку зоны
        public enum ZoneStyle { Plain, King, Knight, Mage }

        public static readonly Color KingZoneColor = new(255, 104, 34);
        public static readonly Color KnightZoneColor = new(255, 208, 84);
        public static readonly Color MageZoneColor = new(86, 214, 255);

        // Зона удара (SoADev:DangerZone): прямоугольник на грунте с рамкой, бегущими полосами и
        // заливкой-таймером. bottomCenter — точка на поверхности, progress 0..1 — доля
        // предупреждения до удара. safe — безопасная зона (голубая, без полос и мигания).
        //
        // ОПАСНОСТЬ ВСЕГДА СВЕРХУ: зона не рисуется на месте, а встаёт в очередь кадра и выводится
        // после частиц, пыли и брызг (SoAParticles → FlushDangerZones). Раньше зоны шли первым слоем
        // PreDraw короля и тонули под тушей, валом пыли и шлейфами. Звать можно из любого батча
        public static void DrawDangerZone(SpriteBatch sb, Vector2 bottomCenter, Vector2 sizePx, float progress,
            float opacity = 1f, bool safe = false, ZoneStyle style = ZoneStyle.Plain, float dir = 0f)
        {
            if (sizePx.X < 2f || sizePx.Y < 2f || opacity <= 0f || _zoneCount >= MaxZones)
                return;
            _zones[_zoneCount++] = new ZoneDraw
            {
                BottomCenter = bottomCenter,
                Size = sizePx,
                Progress = progress,
                Opacity = opacity,
                Safe = safe,
                Style = style,
                Dir = dir,
            };
        }

        private struct ZoneDraw
        {
            public Vector2 BottomCenter;
            public Vector2 Size;
            public float Progress;
            public float Opacity;
            public bool Safe;
            public ZoneStyle Style;
            public float Dir;
        }

        private const int MaxZones = 48;
        private static readonly ZoneDraw[] _zones = new ZoneDraw[MaxZones];
        private static int _zoneCount;

        // Вывод очереди зон: последним слоем мира, поверх частиц
        internal static void FlushDangerZones(SpriteBatch sb)
        {
            if (_zoneCount == 0)
                return;
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
            MiscShaderData shader = GameShaders.Misc["SoADev:DangerZone"];
            Texture2D tex = Quad;
            for (int i = 0; i < _zoneCount; i++)
            {
                ref ZoneDraw zone = ref _zones[i];
                shader.UseOpacity(zone.Opacity);
                shader.UseColor(zone.Safe ? SafeColor : zone.Style switch
                {
                    ZoneStyle.King => KingZoneColor,
                    ZoneStyle.Knight => KnightZoneColor,
                    ZoneStyle.Mage => MageZoneColor,
                    _ => DangerColor,
                });
                shader.Shader.Parameters["uProgress"]?.SetValue(MathHelper.Clamp(zone.Progress, 0f, 1f));
                shader.Shader.Parameters["uSizePx"]?.SetValue(zone.Size);
                shader.Shader.Parameters["uSafe"]?.SetValue(zone.Safe ? 1f : 0f);
                shader.Shader.Parameters["uStyle"]?.SetValue((float)zone.Style);
                shader.Shader.Parameters["uDir"]?.SetValue(zone.Dir);
                shader.Apply();
                Vector2 topLeft = zone.BottomCenter - new Vector2(zone.Size.X / 2f, zone.Size.Y);
                topLeft = new Vector2(MathF.Floor(topLeft.X / 2f) * 2f, MathF.Floor(topLeft.Y / 2f) * 2f);
                sb.Draw(tex, topLeft - Main.screenPosition, null, Color.White, 0f, Vector2.Zero,
                    zone.Size / tex.Size(), SpriteEffects.None, 0f);
            }
            sb.End();
            _zoneCount = 0;
        }

        // Электрическое поле (SoADev:ElectricField): круг диаметром diameterPx с искрящей кромкой
        // и трескучими нитями внутри. progress 0..1 — доля заряда до разряда: кромка смыкается,
        // нитей больше, в конце мигает. active — разряд идёт: поле целое и трещит без мигания.
        // Вызывать внутри BeginAlphaImmediate/EndAdditive
        public static void DrawElectricField(SpriteBatch sb, Vector2 center, float diameterPx, float progress,
            Color color, float opacity = 1f, bool active = false)
        {
            if (diameterPx < 2f || opacity <= 0f)
                return;
            MiscShaderData shader = GameShaders.Misc["SoADev:ElectricField"];
            shader.UseOpacity(opacity);
            shader.UseColor(color);
            shader.Shader.Parameters["uProgress"]?.SetValue(MathHelper.Clamp(progress, 0f, 1f));
            shader.Shader.Parameters["uSizePx"]?.SetValue(new Vector2(diameterPx));
            shader.Shader.Parameters["uActive"]?.SetValue(active ? 1f : 0f);
            shader.Apply();
            Texture2D tex = Quad;
            // Угол квада — на сетке арт-пикселей мира: пиксели поля не плавают относительно тайлов
            Vector2 topLeft = center - new Vector2(diameterPx / 2f);
            topLeft = new Vector2(MathF.Floor(topLeft.X / 2f) * 2f, MathF.Floor(topLeft.Y / 2f) * 2f);
            Main.EntitySpriteDraw(tex, topLeft - Main.screenPosition, null, Color.White, 0f, Vector2.Zero,
                new Vector2(diameterPx) / tex.Size(), SpriteEffects.None, 0);
        }

        private static readonly RasterizerState ScissorRasterizer = new()
        {
            CullMode = CullMode.None,
            ScissorTestEnable = true,
        };
        private static Rectangle _savedScissor;

        // Всё, что ниже мировой линии worldY, не рисуется. Нужен для того, что вылезает из
        // грунта: полностью тёмные тайлы игра не рисует вовсе, и спрятать часть «под землёй»
        // за ними не выходит — в темноте она висела бы на чёрном. Закрывать EndClipped
        public static void BeginClippedAbove(SpriteBatch sb, float worldY)
        {
            sb.End();
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            _savedScissor = device.ScissorRectangle;
            Viewport view = device.Viewport;
            float screenY = Vector2.Transform(new Vector2(0f, worldY) - Main.screenPosition, WorldTransform).Y;
            int bottom = (int)MathHelper.Clamp(screenY, 0f, view.Height);
            // Гравитация перевёрнута — «выше линии» на экране внизу
            device.ScissorRectangle = Main.GameViewMatrix.Effects.HasFlag(SpriteEffects.FlipVertically)
                ? new Rectangle(0, bottom, view.Width, view.Height - bottom)
                : new Rectangle(0, 0, view.Width, bottom);
            _clipActive = true;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, ScissorRasterizer, null, WorldTransform);
        }

        public static void EndClipped(SpriteBatch sb)
        {
            sb.End();
            Main.graphics.GraphicsDevice.ScissorRectangle = _savedScissor;
            _clipActive = false;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, Main.Rasterizer, null, WorldTransform);
        }

        // Столб воды (SoADev:CrabGeyser). bottomCenter — точка на грунте, sizePx — квад: столб занимает
        // 1/1.18 высоты и 0.38 ширины, остальное — гребень, брызги и юбка пены (см. CrabGeyser.fx),
        // rise и fall — 0..1, см. CrabGeyser.fx. Вызывать внутри BeginAlphaImmediate/EndAdditive
        public static void DrawGeyser(SpriteBatch sb, Vector2 bottomCenter, Vector2 sizePx, float rise, float fall, Color color, float opacity = 1f)
        {
            if (rise <= 0f || opacity <= 0f)
                return;
            MiscShaderData shader = GameShaders.Misc["SoADev:CrabGeyser"];
            shader.UseOpacity(opacity);
            shader.UseColor(color);
            shader.Shader.Parameters["uRise"]?.SetValue(MathHelper.Clamp(rise, 0f, 1f));
            shader.Shader.Parameters["uFall"]?.SetValue(MathHelper.Clamp(fall, 0f, 1f));
            shader.Shader.Parameters["uSizePx"]?.SetValue(sizePx);
            shader.Shader.Parameters["uWorldX"]?.SetValue(bottomCenter.X);
            shader.Apply();
            Texture2D tex = Quad;
            Vector2 topLeft = bottomCenter - new Vector2(sizePx.X / 2f, sizePx.Y);
            topLeft = new Vector2(MathF.Floor(topLeft.X / 2f) * 2f, MathF.Floor(topLeft.Y / 2f) * 2f);
            Main.EntitySpriteDraw(tex, topLeft - Main.screenPosition, null, Color.White, 0f, Vector2.Zero,
                sizePx / tex.Size(), SpriteEffects.None, 0);
        }

        // Приливная аура через SoADev:CrabAura (каустика расходящимися кольцами + пузыри).
        // sizePx — диаметр в мире. Вызывать внутри BeginAdditive/EndAdditive.
        // blend: 0 — холодная вода, 1 — мутный песок.
        public static void DrawGlow(SpriteBatch sb, Vector2 worldPos, float sizePx, float opacity, float blend = 0f)
        {
            MiscShaderData shader = GameShaders.Misc["SoADev:CrabAura"];
            shader.UseOpacity(opacity);
            shader.Shader.Parameters["uBlend"]?.SetValue(blend);
            shader.Apply();
            Texture2D tex = Blob;
            Main.EntitySpriteDraw(tex, worldPos - Main.screenPosition, null, Color.White, 0f,
                tex.Size() / 2f, new Vector2(sizePx / tex.Width, sizePx / tex.Height), SpriteEffects.None, 0);
        }

        // Плоский аддитивный блоб произвольного цвета (без шейдера) — для цветных аур
        // (напр. красный пульс «треснувшего панциря»). Вызывать внутри BeginAdditive/EndAdditive.
        public static void DrawTintedGlow(SpriteBatch sb, Vector2 worldPos, Vector2 sizePx, Color color)
        {
            Texture2D tex = SoftGlow;
            Main.EntitySpriteDraw(tex, worldPos - Main.screenPosition, null, color, 0f,
                tex.Size() / 2f, new Vector2(sizePx.X / tex.Width, sizePx.Y / tex.Height), SpriteEffects.None, 0);
        }

        // Плоский квад произвольного цвета С ПОВОРОТОМ — для вытянутых форм: трещин на грунте,
        // линии рывка, столба света. Рисовать можно в любом батче: цвет с альфой даёт
        // непрозрачную форму, цвет с A=0 — аддитивное свечение.
        public static void DrawTintedQuad(SpriteBatch sb, Vector2 worldPos, Vector2 sizePx, float rotation, Color color)
        {
            Texture2D tex = SoftStreak;
            Main.EntitySpriteDraw(tex, worldPos - Main.screenPosition, null, color, rotation,
                tex.Size() / 2f, new Vector2(sizePx.X / tex.Width, sizePx.Y / tex.Height), SpriteEffects.None, 0);
        }

        // Пиксельное облако грунта (SoADev:BurrowBurst). basePos — точка на поверхности, низ облака.
        // Рисовать внутри BeginAlphaImmediate/EndAdditive: пыль непрозрачная, не светится
        public static void DrawBurrowBurst(Vector2 basePos, float widthPx, float heightPx, float progress, Vector3 color)
        {
            MiscShaderData shader = GameShaders.Misc["SoADev:BurrowBurst"];
            shader.UseOpacity(0.85f);
            shader.UseColor(color); // uColor ставится в Apply из внутреннего поля
            shader.Shader.Parameters["uProgress"]?.SetValue(progress);
            shader.Shader.Parameters["uSizePx"]?.SetValue(new Vector2(widthPx, heightPx)); // пиксели облака 2x2
            shader.Apply();
            Texture2D noise = Noise;
            Main.EntitySpriteDraw(noise, basePos - Main.screenPosition, null, Color.White, 0f,
                new Vector2(noise.Width / 2f, noise.Height), new Vector2(widthPx / noise.Width, heightPx / noise.Height), SpriteEffects.None, 0);
        }

        // Свап в аддитивный Immediate-режим с наложенным SoADev:CrabRage. Шейдер остаётся
        // привязанным на весь батч, поэтому все части босса, нарисованные следом, горят
        // одинаково — одним Apply, без per-part настройки. Закрывать EndAdditive.
        public static void BeginRageOverlay(SpriteBatch sb, float intensity, float heartPulse = 0f)
        {
            BeginAdditive(sb);
            MiscShaderData shader = GameShaders.Misc["SoADev:CrabRage"];
            shader.UseOpacity(intensity);
            shader.Shader.Parameters["uPulse"]?.SetValue(heartPulse);
            shader.Apply();
        }

        // Ударная волна через SoADev:CrabRing: фронт с язычками песка, к концу расширения
        // рассыпается в крупинки. progress 0..1 = радиус фронта.
        // blend: 0 — пена, 1 — песок. Вызывать внутри BeginAdditive/EndAdditive.
        public static void DrawRing(SpriteBatch sb, Vector2 worldPos, float sizePx, float progress, float opacity, float blend = 0f)
        {
            MiscShaderData shader = GameShaders.Misc["SoADev:CrabRing"];
            shader.UseOpacity(opacity);
            shader.Shader.Parameters["uProgress"]?.SetValue(progress);
            shader.Shader.Parameters["uBlend"]?.SetValue(blend);
            shader.Apply();
            Texture2D tex = Quad; // RingPass текстуру не читает
            Main.EntitySpriteDraw(tex, worldPos - Main.screenPosition, null, Color.White, 0f,
                tex.Size() / 2f, new Vector2(sizePx / tex.Width, sizePx / tex.Height), SpriteEffects.None, 0);
        }

        // Шлейф скорости (SoADev:SpeedRush) — конус штрихов позади разогнанного снаряда.
        // worldPos — центр квада, rotation — направление движения (квад «остриём» вперёд),
        // lengthPx/widthPx — габариты шлейфа в мире, intensity 0..1 — превышение порога.
        // Вызывать внутри BeginAdditive/EndAdditive.
        public static void DrawSpeedRush(SpriteBatch sb, Vector2 worldPos, float rotation,
            float lengthPx, float widthPx, float intensity, float opacity)
        {
            MiscShaderData rush = GameShaders.Misc["SoADev:SpeedRush"];
            rush.UseOpacity(opacity);
            rush.Shader.Parameters["uProgress"]?.SetValue(intensity);
            rush.Apply();

            Texture2D tex = Quad; // RushPass текстуру не читает
            Main.EntitySpriteDraw(tex, worldPos - Main.screenPosition, null, Color.White, rotation,
                tex.Size() / 2f, new Vector2(lengthPx / tex.Width, widthPx / tex.Height),
                SpriteEffects.None, 0);
        }

        // Две дуги, бегущие вдоль оси: выгибаются в стороны от неё и несут по себе
        // светящуюся голову. Используется как «энергия скорости» на древке копья.
        // center — середина оси, rotation — её направление, lengthPx — длина,
        // bowPx — насколько дуги отходят вбок, phase 0..1 — положение бегущей головы.
        // Вызывать внутри BeginAdditive/EndAdditive.
        public static void DrawTravellingArcs(SpriteBatch sb, Vector2 center, float rotation,
            float lengthPx, float bowPx, float phase, Color color, float thickness = 5f)
        {
            const int Segments = 18;

            Vector2 axis = rotation.ToRotationVector2();
            Vector2 normal = new(-axis.Y, axis.X);
            Texture2D tex = SoftStreak;

            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 previous = Vector2.Zero;
                for (int i = 0; i <= Segments; i++)
                {
                    float t = i / (float)Segments;
                    float bow = (float)System.Math.Sin(t * MathHelper.Pi);
                    Vector2 point = center + axis * ((t - 0.5f) * lengthPx)
                        + normal * (side * bow * bowPx);

                    if (i == 0)
                    {
                        previous = point;
                        continue;
                    }

                    // Бегущая голова: яркое пятно едет от пятки к острию, хвост за ним тускнеет
                    float head = t - phase;
                    head -= (float)System.Math.Floor(head);
                    float glow = 0.25f + 0.75f * (float)System.Math.Pow(1f - head, 6f);

                    Vector2 step = point - previous;
                    float segmentLength = step.Length();
                    Vector2 mid = previous + step * 0.5f;
                    previous = point;

                    Main.EntitySpriteDraw(tex, mid - Main.screenPosition, null, color * (glow * bow),
                        step.ToRotation(), tex.Size() / 2f,
                        new Vector2((segmentLength + 2f) / tex.Width, thickness / tex.Height),
                        SpriteEffects.None, 0);
                }
            }
        }

        // Цвет приливного песка: тёплое зерно с холодным отливом, чтобы сборка читалась
        // как часть приливной темы, а не как обычная пустынная пыль
        public static readonly Color TideSand = new(214, 192, 142);

        // Спрайт, собирающийся из песка. progress: 0 — россыпь зёрен, 1 — цельный предмет.
        // Тот же вызов с убывающим progress рассыпает предмет обратно.
        //
        // Зёрна живут в SandFormationEffect: их тикает SandFormationSystem, здесь только
        // выдаётся прогресс и отрисовка. key — стабильный локальный идентификатор владельца
        // (обычно Projectile.whoAmI), seed — синхронное по сети число (Projectile.identity):
        // по нему клиенты собирают одинаковую россыпь, не пересылая ни одной частицы.
        // Батч не свапает: вызывать прямо из PreDraw.
        public static void DrawSandForged(SpriteBatch sb, Texture2D tex, Vector2 drawPos,
            Color color, float rotation, Vector2 origin, float scale, float progress,
            int key = 0, int seed = 0)
        {
            SandFormationEffect effect = SandFormationEffect.Attach(key, tex, seed);
            effect.FormationProgress = progress;
            effect.Draw(sb, drawPos, color, rotation, origin, scale);
        }

        // Шум в слот s1 с wrap-сэмплером. Ставится ПОСЛЕ Apply: шейдер сам слот не занимает,
        // но порядок повторяет FireTornadoProjectile — там это уже проверено в игре
        public static void BindNoise()
        {
            Main.graphics.GraphicsDevice.Textures[1] = Noise;
            Main.graphics.GraphicsDevice.SamplerStates[1] = SamplerState.LinearWrap;
        }
    }
}
