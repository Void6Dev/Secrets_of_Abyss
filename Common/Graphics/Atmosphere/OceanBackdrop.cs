using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Content.Biomes;

namespace SoA.Common.Graphics.Atmosphere
{
    // Задник Прилива Теней: море до горизонта и три гряды на нём — дальние острова в дымке
    // (OceanHorizon), острова с джунглями (OceanIslands), рифы с обломками мачт (OceanReefs);
    // между островами и рифами — затонувший корабль (OceanShipwreck), он в мире один.
    // Море одно (DrawSea): от горизонта вниз светлеет и крупнеет, каждая его строка едет вбок
    // с той скоростью, что у гряды на этой высоте. Рисунок волн — OceanWater, полоса моря из
    // прежнего задника с выровненной по строкам яркостью: градиент даёт код. Объём: под каждой
    // грядой и кораблём — отражение (строки снизу вверх, гаснут вглубь, медленно колышутся), у
    // подножия — дымка цвета неба (вдали гуще); она же прячет переходы в рисунке моря.
    // Позади каждого тайла с водой — толща (DrawMurk): от цвета моря у поверхности океана (WaterTopY)
    // к темноте в глубине. Сквозь воду видна она, а не острова и даль; где воды нет — задник.
    // Ближние скалы (Docs/art_sources/Ocean/OceanRocks.aseprite) в игру не идут — закрывали собой море.
    // Исходники — Docs/art_sources/Ocean/*.aseprite, PNG собирает Docs/art_refs/ocean/build_ocean_layers.sh.
    // Ванильный стиль фона биома (TideOfShadowsBackgroundStyle) своих текстур не рисует — только
    // гасит чужие, небо остаётся ванильным. Цвет — как у ванильных задников, по времени суток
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
            new("OceanHorizon", 0.05f, -76f, 0.55f, 34f, 12f),
            new("OceanIslands", 0.10f, -62f, 0.34f, 44f, 16f),
            new("OceanReefs", 0.18f, -24f, 0.18f, 30f, 30f),
        };

        private const int ShipLayer = 2;                // корабль рисуется перед этим слоем (рифами)
        private const float ShipCloseness = 0.16f;
        private const float ShipBottomPx = -40f;
        private const int ShipFromEdgeTiles = 150;      // от края мира вглубь океана

        private const float ArtPx = 2f;
        private const float SeaOverlap = 2f;            // море заходит под подножие горизонта, без щели
        private const float SeaStripPx = 2f;            // море рисуется строками такой высоты
        private const float SeaFarLight = 0.85f;        // яркость моря у горизонта (дальше вниз — до 1)
        private const float SeaGradientPx = 260f;       // столько px от горизонта море светлеет
        private const float SeaCoarseBlendPx = 24f;     // мелкая вода (1x) переходит в крупную (2x) около подножия рифов, ± столько
        private const float SeaMaxCloseness = 0.4f;     // параллакс строк моря ниже рифов растёт до этого
        // Доля подъёма камеры, на которую опускается весь задник. Мало — настоящее море уезжает вниз,
        // а задник висит над ним; много — задник прилипает к миру и теряет даль
        private const float SceneClosenessY = 0.4f;
        private const int ReflectRows = 22;             // отражение: столько нижних арт-строк слоя
        private const float ReflectAlpha = 0.34f;       // у самой воды; вглубь гаснет до нуля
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

        public override void Load()
        {
            if (Main.dedServ)
                return;

            _layers = new Asset<Texture2D>[Layers.Length];
            for (int i = 0; i < Layers.Length; i++)
                _layers[i] = ModContent.Request<Texture2D>("SoA/Common/Backgrounds/Ocean/" + Layers[i].Texture);
            _water = ModContent.Request<Texture2D>("SoA/Common/Backgrounds/Ocean/OceanWater");
            _ship = ModContent.Request<Texture2D>("SoA/Common/Backgrounds/Ocean/OceanShipwreck");
            On_Main.DoDraw_WallsAndBlacks += DrawBeforeWalls;
        }

        public override void Unload()
        {
            _layers = null;
            _water = null;
            _ship = null;
        }

        public override void OnWorldLoad() => _presence = 0f;

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;
            bool inBiome = !Main.gameMenu && Main.LocalPlayer.active && Main.LocalPlayer.InModBiome<TideOfShadowsBiome>();
            float target = inBiome ? 1f : 0f;
            _presence = target > _presence ? Math.Min(_presence + PresenceStep, target) : Math.Max(_presence - PresenceStep, target);
        }

        private static void DrawBeforeWalls(On_Main.orig_DoDraw_WallsAndBlacks orig, Main self)
        {
            if (_presence > 0.001f && TideOfShadowsWorldData.OceanSide != 0 && Ready())
                DrawBackdrop(Main.spriteBatch);
            orig(self);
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
            float seaY = TideOfShadowsWorldData.WaterTopY * 16f;

            Rectangle previousScissor = device.ScissorRectangle;
            sb.End();
            device.ScissorRectangle = clip;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, ClipRasterizer, null, Main.Transform);

            DrawSea(sb, half, camera, seaY, color);

            Color mist = new(MistTint * Main.ColorOfTheSkies.ToVector3() * _presence) { A = (byte)(255 * _presence) };
            float time = Main.GlobalTimeWrappedHourly;

            for (int i = 0; i < Layers.Length; i++)
            {
                if (i == ShipLayer)
                    DrawShip(sb, half, camera, seaY, color, time);

                LayerInfo layer = Layers[i];
                Texture2D texture = _layers[i].Value;
                float bottom = LayerBottom(layer.BottomPx, half, camera, seaY);
                if (bottom - texture.Height * ArtPx > Main.screenHeight + ScreenMargin || bottom + ReflectRows * ArtPx < -ScreenMargin)
                    continue;
                DrawLayerTiles(sb, texture, layer.Closeness, bottom, camera, color, time, i * 1.7f);
                DrawMist(sb, bottom, layer.MistAlpha, layer.MistUpPx, layer.MistDownPx, mist);
            }

            DrawMurk(sb, seaY);

            sb.End();
            device.ScissorRectangle = previousScissor;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
        }

        // Толща воды: позади каждого тайла с водой, вровень с её уровнем в тайле. Цвет — по глубине
        // тайла под поверхностью океана; полные тайлы строки сливаются в один прямоугольник
        private static void DrawMurk(SpriteBatch sb, float seaY)
        {
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Vector3 sky = Main.ColorOfTheSkies.ToVector3() * _presence;
            byte alpha = (byte)(255 * _presence);
            int margin = (int)(ScreenMargin / 16f) + 1;
            int left = Math.Max((int)(Main.screenPosition.X / 16f) - margin, 0);
            int right = Math.Min((int)((Main.screenPosition.X + Main.screenWidth) / 16f) + margin, Main.maxTilesX - 1);
            int top = Math.Max((int)(Main.screenPosition.Y / 16f) - margin, 0);
            int bottom = Math.Min((int)((Main.screenPosition.Y + Main.screenHeight) / 16f) + margin, Main.maxTilesY - 1);

            for (int y = top; y <= bottom; y++)
            {
                float t = Math.Clamp((y * 16f - seaY) / MurkDepthPx, 0f, 1f);
                var c = new Color(Vector3.Lerp(MurkTop, MurkDeep, t) * sky) { A = alpha };
                float screenY = y * 16f - Main.screenPosition.Y;
                int runStart = -1;
                for (int x = left; x <= right + 1; x++)
                {
                    int amount = x <= right ? WaterAmount(Main.tile[x, y]) : 0;
                    if (amount == 255)
                    {
                        if (runStart < 0)
                            runStart = x;
                        continue;
                    }
                    if (runStart >= 0)
                    {
                        sb.Draw(pixel, new Rectangle((int)(runStart * 16f - Main.screenPosition.X), (int)screenY, (x - runStart) * 16, 16), c);
                        runStart = -1;
                    }
                    // Неполный тайл: вода стоит в нижней его части
                    if (amount > 0)
                    {
                        int h = Math.Max(1, amount * 16 / 255);
                        sb.Draw(pixel, new Rectangle((int)(x * 16f - Main.screenPosition.X), (int)screenY + 16 - h, 16, h), c);
                    }
                }
            }
        }

        private static int WaterAmount(Tile tile)
            => tile.LiquidType == LiquidID.Water ? tile.LiquidAmount : 0;

        // Гряда плитками на всю ширину кадра, под каждой плиткой — её отражение. Каждая вторая
        // плитка зеркальная: края слоя одной высоты, шва нет, а рисунок повторяется вдвое реже.
        // Чётность плитки привязана к миру — при ходьбе не мигает
        private static void DrawLayerTiles(SpriteBatch sb, Texture2D texture, float closeness, float bottom, Vector2 camera,
            Color color, float time, float phase)
        {
            float width = texture.Width * ArtPx;
            float top = bottom - texture.Height * ArtPx;
            float scroll = camera.X * closeness;
            long tile = (long)MathF.Floor(scroll / width);
            float x = Snap(-PositiveMod(scroll, width));
            for (; x > -ScreenMargin; x -= width)
                tile--;
            for (; x < Main.screenWidth + ScreenMargin; x += width, tile++)
            {
                SpriteEffects flip = (tile & 1) == 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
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
                float depth = y - yFar;
                float light = MathHelper.Lerp(SeaFarLight, 1f, Math.Min(depth / SeaGradientPx, 1f));
                Color tint = new(color.ToVector3() * light) { A = color.A };
                float closeness = Math.Min(far.Closeness + (near.Closeness - far.Closeness) * depth / nearDepth, SeaMaxCloseness);
                float scroll = camera.X * closeness;
                float coarse = MathHelper.Clamp((depth - (nearDepth - SeaCoarseBlendPx)) / (2f * SeaCoarseBlendPx), 0f, 1f);

                if (coarse < 1f)
                    DrawSeaStrip(sb, water, y, (int)depth, 1f, scroll, tint);
                // Крупная вода у подножия рифов берёт ту же строку картинки, что и мелкая, —
                // в переходе они не расходятся рисунком
                if (coarse > 0f)
                    DrawSeaStrip(sb, water, y, (int)((depth + nearDepth) / 2f), 2f, scroll, tint * coarse);
            }
        }

        // Одна строка моря: строка картинки row в масштабе px, плитками на всю ширину кадра
        private static void DrawSeaStrip(SpriteBatch sb, Texture2D water, float y, int row, float px, float scroll, Color tint)
        {
            int rows = Math.Max(1, (int)(SeaStripPx / px));
            var source = new Rectangle(0, Math.Min(row, water.Height - rows), water.Width, rows);
            float width = water.Width * px;
            float x = MathF.Floor(-PositiveMod(scroll, width) / px) * px;
            while (x > -ScreenMargin)
                x -= width;
            for (; x < Main.screenWidth + ScreenMargin; x += width)
                sb.Draw(water, new Vector2(x, y), source, tint, 0f, Vector2.Zero, px, SpriteEffects.None, 0f);
        }

        // Корабль стоит в одном месте мира: над океаном в ShipFromEdgeTiles от края
        private static void DrawShip(SpriteBatch sb, Vector2 half, Vector2 camera, float seaY, Color color, float time)
        {
            Texture2D ship = _ship.Value;
            float anchorX = (TideOfShadowsWorldData.EdgeX + TideOfShadowsWorldData.InlandDir * ShipFromEdgeTiles) * 16f;
            float centerX = half.X + (anchorX - camera.X) * ShipCloseness;
            float left = Snap(centerX - ship.Width * ArtPx / 2f);
            if (left > Main.screenWidth + ScreenMargin || left + ship.Width * ArtPx < -ScreenMargin)
                return;
            float bottom = LayerBottom(ShipBottomPx, half, camera, seaY);
            // Корабль смотрит носом в открытое море
            SpriteEffects flip = TideOfShadowsWorldData.OceanSide == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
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

        private static float Snap(float value) => MathF.Floor(value / ArtPx) * ArtPx;

        private static float PositiveMod(float value, float modulus) => (value % modulus + modulus) % modulus;
    }
}
