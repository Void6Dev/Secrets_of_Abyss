using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Content.Biomes;

namespace SoADev.Common.Graphics.Kelp
{
    // Глубина дальнего леса между слоями лозы: подводный хребет у горизонта, дымка, гряды дна с кустами,
    // плети со свода и тёмные стволы совсем рядом. Рисуется тем же проходом, что и лоза, в холст своего слоя.
    // Листы ForestDeep.png и ForestScenery.png — deep.py и scenery.py из ~/.cache/soa-art/black_forest, один тексель — один пиксель цели
    public sealed partial class KelpForestRenderer
    {
        private const string SceneryPath = "SoADev/Assets/Textures/Ambience/ForestScenery";
        private const string DeepPath = "SoADev/Assets/Textures/Ambience/ForestDeep";

        private static readonly Rectangle[] TrunkStrips = { new(0, 0, 56, 128), new(56, 0, 42, 128) };
        private static readonly Rectangle[] LianaStrips = { new(131, 0, 13, 64), new(144, 0, 10, 64) };
        private static readonly Rectangle[] Fronds = { new(155, 0, 33, 46), new(188, 0, 33, 46), new(221, 0, 33, 46) };
        private static readonly Rectangle SolidTexel = new(1, 301, 2, 2);     // сплошное тело гряд
        private static readonly Rectangle WhiteTexel = new(9, 301, 2, 2);

        // Подводный хребет: вода с дальними пиками, скалы с арками, тёмные скалы. Слои лежат на листе сверху вниз, середина слоя — на середине экрана
        private static readonly (float Parallax, float ParallaxY)[] DeepLayers = { (0.05f, 0.04f), (0.11f, 0.055f), (0.19f, 0.07f) };
        private static readonly Vector3 WaterTint = new(0.40f, 0.80f, 1f);

        private const float TrunkStep = 128f;              // px между точками ствола
        private const float TrunkFronds = 0.55f;           // доля точек с пучком листьев

        private const float NearParallax = 0.80f, NearParallaxY = 0.7f;
        private const float NearSpacing = 620f, NearDensity = 0.6f, NearShade = 0.12f;
        private const int NearSeed = 913;

        private const float LianaSpacing = 58f, LianaDensity = 0.42f;
        private const int RidgeTerraces = 6;               // уступов дна под гребнем гряды
        private const float RidgeTerraceShift = 0.41f, RidgeTerraceDrop = 0.62f, RidgeTerraceShade = 0.80f;    // в долях листа и яркости

        private static Asset<Texture2D> _scenery, _deep;
        private static Texture2D _scenerySheet;
        private static VertexPositionColorTexture[] _sceneryVerts = new VertexPositionColorTexture[1 << 12];
        private static int _sceneryQuads;
        private static Vector2 _strandUvScale;
        private static readonly Vector2[] _path = new Vector2[MaxPathPoints];
        private static readonly Color[] _pathColors = new Color[MaxPathPoints];
        private const int MaxPathPoints = 48;

        // Середина Чёрного леса по высоте: от неё слои расходятся вверх и вниз
        private static float ForestMiddleY => (NobodysShoreWorldData.ZoneBottomY[BackdropZone - 2] + NobodysShoreWorldData.ZoneBottomY[BackdropZone - 1]) * 8f;

        private static void BeginScenery() => BeginScenery(_scenery.Value);

        private static void BeginScenery(Texture2D sheet)
        {
            _sceneryQuads = 0;
            _strandUvScale = _uvScale;
            _scenerySheet = sheet;
            _uvScale = new Vector2(1f / sheet.Width, 1f / sheet.Height);
        }

        private static void FlushScenery(GraphicsDevice device)
        {
            _uvScale = _strandUvScale;
            DrawPass(device, _scenerySheet, _sceneryVerts, _sceneryQuads, BlendState.AlphaBlend, Vector2.Zero);
        }

        // Точка слоя в пикселях цели
        private static Vector2 ExactShift(float parallax, float parallaxY)
        {
            var camera = new Vector2(Main.screenPosition.X * (1f - parallax), Main.screenPosition.Y - (Main.screenPosition.Y + Main.screenHeight / 2f - ForestMiddleY) * parallaxY);
            return (camera - _origin) / Pixel;
        }

        // Она же на холсте слоя. Сдвиг целый: соседние куски одного рисунка не дрожат друг о друга
        private static Vector2 LayerShift(float parallax, float parallaxY)
        {
            Vector2 shift = ExactShift(parallax, parallaxY);
            return new Vector2(MathF.Round(shift.X), MathF.Round(shift.Y));
        }

        // И на сцене: ближайшая точка экрана. С холста слой ложится со сдвигом на разницу между ними
        private static Vector2 SceneShift(float parallax, float parallaxY)
        {
            Vector2 shift = ExactShift(parallax, parallaxY);
            return new Vector2(SnapX(shift.X), SnapY(shift.Y));
        }

        private static (int First, int Last) SlotsInView(Vector2 shift, float spacing, float margin)
            => ((int)MathF.Floor((-shift.X * Pixel - margin) / spacing), (int)MathF.Ceiling(((TargetWidth - shift.X) * Pixel + margin) / spacing));

        #region Слои

        private static void AddDeepRange()
        {
            int width = _scenerySheet.Width, rows = _scenerySheet.Height / DeepLayers.Length;
            for (int layer = 0; layer < DeepLayers.Length; layer++)
            {
                Vector2 shift = SceneShift(DeepLayers[layer].Parallax, DeepLayers[layer].ParallaxY);
                float top = shift.Y + MathF.Round((Main.screenHeight / Pixel - rows) / 2f), bottom = top + rows;
                (int first, int last) = SlotsInView(shift, width * Pixel, 0f);
                for (int slot = first; slot < last; slot++)
                {
                    float x = shift.X + slot * width;
                    AddRows(x, top, bottom, new Rectangle(0, layer * rows, width, rows));
                    // Кадр выше листа: дальше тянутся его крайние строки
                    if (top > 0f)
                        AddRows(x, 0f, top, new Rectangle(0, layer * rows, width, 1));
                    if (bottom < TargetHeight)
                        AddRows(x, bottom, TargetHeight, new Rectangle(0, (layer + 1) * rows - 1, width, 1));
                }
            }
        }

        private static void AddRows(float x, float top, float bottom, Rectangle rect)
            => AddSprite(new Vector2(x, top), new Vector2(x + rect.Width, top), new Vector2(x + rect.Width, bottom), new Vector2(x, bottom), rect, Color.White);

        // Дымка между слоями: сгущается у дна, дальние стволы в ней тонут. y — верх слоя, к которому она прибита
        private static void AddFog(float from, float to, float shade, float strength, float y)
        {
            float top = y + from * Main.screenHeight / Pixel, bottom = y + to * Main.screenHeight / Pixel;
            Color dense = new Color(WaterTint * shade) * strength, clear = Color.Transparent;
            AddPlain(new Vector2(0f, top), new Vector2(TargetWidth, top), new Vector2(TargetWidth, bottom), new Vector2(0f, bottom), clear, clear, dense, dense);
            if (bottom < TargetHeight)
                AddPlain(new Vector2(0f, bottom), new Vector2(TargetWidth, bottom), new Vector2(TargetWidth, TargetHeight), new Vector2(0f, TargetHeight), dense, dense, dense, dense);
        }

        // Ствол с пучками листьев по бокам, свет мира берёт сам. Бесконечен: строится только то, что в кадре, по точкам, прибитым к слою
        private static void AddTrunk(int slot, int seed, float x, Vector2 shift, Color color)
        {
            Rectangle strip = TrunkStripOf(slot, seed);
            int first = (int)MathF.Floor(-shift.Y * Pixel / TrunkStep) - 1;
            int points = Math.Min(TargetHeight * Pixel / (int)TrunkStep + 4, MaxPathPoints);

            Vector2 At(float y) => shift + TrunkPoint(slot, seed, x, y) / Pixel;

            for (int i = first; i < first + points; i++)
            {
                int side = (i & 1) == 0 ? 1 : -1;
                Vector2 at = At((i + KelpLayout.Hash01(slot * 31 + i, seed + 5)) * TrunkStep);
                if (KelpLayout.Hash01(slot * 17 + i, seed + 7) < TrunkFronds)
                    AddFrond(at + new Vector2(side * strip.Width * 0.36f, 0f), side, slot * 7 + i, Lit(at, color));
            }
            for (int i = 0; i < points; i++)
            {
                _path[i] = At((first + i) * TrunkStep);
                _pathColors[i] = Lit(_path[i], color);
            }
            AddPath(points, strip, strip.Width, strip.Width, KelpLayout.Hash01(slot, seed + 6) * strip.Height + first * TrunkStep / Pixel);
        }

        private static Rectangle TrunkStripOf(int slot, int seed) => TrunkStrips[KelpLayout.Hash01(slot, seed + 2) < 0.5f ? 0 : 1];

        // Ось ствола в пространстве слоя, px
        private static Vector2 TrunkPoint(int slot, int seed, float x, float y)
        {
            float phase = KelpLayout.Hash01(slot, seed + 3) * MathF.Tau, lean = (KelpLayout.Hash01(slot, seed + 4) - 0.5f) * 0.14f;
            float bend = MathF.Sin(y * 0.0032f + phase) * 26f + 5f * MathF.Sin(_time * 0.17f + phase + y * 0.002f);
            return new Vector2(x + lean * (y - Main.screenHeight / 2f) + bend, y);
        }

        private static void AddFrond(Vector2 root, int side, int seed, Color color)
        {
            Rectangle rect = Fronds[(int)(KelpLayout.Hash01(seed, 821) * Fronds.Length) % Fronds.Length];
            float sway = 0.05f * MathF.Sin(_time * 0.6f + seed), tilt = (KelpLayout.Hash01(seed, 822) - 0.35f) * 0.9f + sway;
            Vector2 across = new Vector2(1f, 0f).RotatedBy(tilt) * side, down = new Vector2(0f, 1f).RotatedBy(tilt * side);
            if (side < 0)
                across = new Vector2(-1f, 0f).RotatedBy(-tilt);
            Vector2 topLeft = root - across * 2f - down * (rect.Height - 8f);
            AddSprite(topLeft, topLeft + across * rect.Width, topLeft + across * rect.Width + down * rect.Height, topLeft + down * rect.Height, rect, color);
        }

        // Гряда дна слоя: лоза стоит на ней. Ниже уступами спускаются такие же, всё темнее, под последним — сплошное дно
        private static void AddRidge(in BackdropLayer layer, Vector3 tone)
        {
            Vector2 shift = LayerShift(layer.Parallax, layer.ParallaxY);
            Rectangle rect = layer.Ridge;
            (int first, int last) = SlotsInView(shift, rect.Width * Pixel, rect.Width * Pixel);
            float top = RidgeTopOf(layer) / Pixel + shift.Y, shade = layer.RidgeShade;
            for (int terrace = 0; terrace < RidgeTerraces && top < TargetHeight; terrace++)
            {
                var color = new Color(Vector3.Min(tone * shade, Vector3.One));
                float offset = MathF.Round(rect.Width * RidgeTerraceShift * terrace) + shift.X;
                for (int slot = first - 1; slot <= last; slot++)
                {
                    var a = new Vector2(slot * rect.Width + offset, top);
                    AddSprite(a, a + new Vector2(rect.Width, 0f), a + rect.Size(), a + new Vector2(0f, rect.Height), rect, color);
                }
                float bottom = top + rect.Height;
                AddQuad(ref _sceneryVerts, ref _sceneryQuads, new Vector2(0f, bottom), new Vector2(TargetWidth, bottom), new Vector2(TargetWidth, TargetHeight), new Vector2(0f, TargetHeight),
                    SolidTexel.TopLeft(), SolidTexel.TopRight(), SolidTexel.BottomRight(), SolidTexel.BottomLeft(), color, color, color, color);
                top += MathF.Round(rect.Height * RidgeTerraceDrop);
                shade *= RidgeTerraceShade;
            }
        }

        // Верх листа гряды в пространстве слоя, px
        private static float RidgeTopOf(in BackdropLayer layer) => layer.RidgeAt * Main.screenHeight - layer.Ridge.Height * Pixel * 0.5f;

        // Плети свисают со свода, у каждой своя длина
        private static void AddLianas(in BackdropLayer layer, Vector3 tone)
        {
            Vector2 shift = LayerShift(layer.Parallax, layer.ParallaxY);
            (int first, int last) = SlotsInView(shift, LianaSpacing, LianaSpacing);
            var color = new Color(Vector3.Min(tone * layer.Brightness * 0.8f, Vector3.One));
            for (int slot = first; slot <= last; slot++)
            {
                if (KelpLayout.Hash01(slot, layer.Seed + 41) > LianaDensity)
                    continue;
                Rectangle strip = LianaStrips[slot & 1];
                float x = (slot + KelpLayout.Hash01(slot, layer.Seed + 42)) * LianaSpacing;
                float length = MathHelper.Lerp(0.12f, 0.62f, MathF.Pow(KelpLayout.Hash01(slot, layer.Seed + 43), 2f)) * Main.screenHeight;
                float top = -0.45f * Main.screenHeight, phase = KelpLayout.Hash01(slot, layer.Seed + 44) * MathF.Tau;
                const int Points = 9;
                for (int i = 0; i < Points; i++)
                {
                    float share = i / (Points - 1f), down = share * (length - top);
                    _path[i] = shift + new Vector2(x + share * 9f * MathF.Sin(_time * 0.35f + phase + share * 2.4f), top + down) / Pixel;
                    _pathColors[i] = color;
                }
                AddPath(Points, strip, strip.Width, strip.Width, phase * 10f);
            }
        }

        // Стволы у самой камеры: проплывают мимо тёмными силуэтами. Свет мира берут сами — рисуются после него
        private static void AddNearTrunks(Vector3 tone)
        {
            Vector2 shift = LayerShift(NearParallax, NearParallaxY);
            (int first, int last) = SlotsInView(shift, NearSpacing, NearSpacing);
            if (ForestGiants.Current == ForestGiants.Scene.Step)
                _goneTrunks.Add(ForestGiants.Trunk);
            if (_goneTrunks.Count > 0)
                ForgetGoneTrunks(first, last);
            for (int slot = first; slot <= last; slot++)
            {
                if (HasTrunk(slot))
                    AddTrunk(slot, NearSeed, TrunkX(slot), shift, new Color(tone * NearShade));
            }
        }

        private static void ForgetGoneTrunks(int first, int last) => _goneTrunks.RemoveWhere(slot => slot < first || slot > last);

        private static bool HasTrunk(int slot) => KelpLayout.Hash01(slot, NearSeed - 2) <= NearDensity && !_goneTrunks.Contains(slot);

        private static float TrunkX(int slot) => (slot + KelpLayout.Hash01(slot, NearSeed - 1) * 0.8f) * NearSpacing;

        #endregion

        #region Кирпичики

        // Свет мира в точке цели, не темнее тления задника
        private static Color Lit(Vector2 target, Color color)
        {
            Vector2 world = _origin + target * Pixel;
            Vector3 light = Vector3.Max(Lighting.GetColor((int)(world.X / 16f), (int)(world.Y / 16f)).ToVector3(), new Vector3(LightFloor));
            return new Color(color.ToVector3() * light) { A = color.A };
        }

        private static void AddPlain(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color ca, Color cb, Color cc, Color cd)
        {
            Vector2 white = WhiteTexel.Center.ToVector2();
            AddQuad(ref _sceneryVerts, ref _sceneryQuads, a, b, c, d, white, white, white, white, ca, cb, cc, cd);
        }

        private static void AddSprite(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Rectangle rect, Color color)
            => AddQuad(ref _sceneryVerts, ref _sceneryQuads, a, b, c, d, rect.TopLeft(), rect.TopRight(), rect.BottomRight(), rect.BottomLeft(), color, color, color, color);

        // Лента по точкам _path: полоса листа повторяется вдоль неё, ширина меняется от начала к концу
        private static void AddPath(int points, Rectangle strip, float widthFrom, float widthTo, float phase)
        {
            float along = (phase % strip.Height + strip.Height) % strip.Height;
            Vector2 leftFrom = default, rightFrom = default;
            for (int i = 0; i < points; i++)
            {
                Vector2 tangent = _path[Math.Min(i + 1, points - 1)] - _path[Math.Max(i - 1, 0)];
                tangent = tangent.SafeNormalize(Vector2.UnitY);
                Vector2 half = new Vector2(tangent.Y, -tangent.X) * (MathHelper.Lerp(widthFrom, widthTo, i / (points - 1f)) / 2f);
                Vector2 left = _path[i] + half, right = _path[i] - half;
                if (tangent.Y < 0f)
                    (left, right) = (right, left);
                if (i > 0)
                    along = AddPathPiece(leftFrom, rightFrom, left, right, strip, along, Vector2.Distance(_path[i - 1], _path[i]), _pathColors[i - 1], _pathColors[i]);
                leftFrom = left;
                rightFrom = right;
            }
        }

        // Кусок ленты режется там, где кончается полоса листа. Возвращает, на какой строке полосы остановились
        private static float AddPathPiece(Vector2 leftFrom, Vector2 rightFrom, Vector2 leftTo, Vector2 rightTo, Rectangle strip, float along, float length,
            Color from, Color to)
        {
            float done = 0f;
            while (done < length - 0.01f)
            {
                float piece = Math.Min(length - done, strip.Height - along);
                float a = done / length, b = (done + piece) / length;
                Color ca = Color.Lerp(from, to, a), cb = Color.Lerp(from, to, b);
                AddQuad(ref _sceneryVerts, ref _sceneryQuads, Vector2.Lerp(leftFrom, leftTo, a), Vector2.Lerp(rightFrom, rightTo, a), Vector2.Lerp(rightFrom, rightTo, b),
                    Vector2.Lerp(leftFrom, leftTo, b), new Vector2(strip.Left, strip.Top + along), new Vector2(strip.Right, strip.Top + along),
                    new Vector2(strip.Right, strip.Top + along + piece), new Vector2(strip.Left, strip.Top + along + piece), ca, ca, cb, cb);
                done += piece;
                along += piece;
                if (along >= strip.Height - 0.01f)
                    along = 0f;
            }
            return along;
        }

        #endregion
    }
}
