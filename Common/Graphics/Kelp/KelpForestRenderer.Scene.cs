using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using SoADev.Common.Graphics.Atmosphere;

namespace SoADev.Common.Graphics.Kelp
{
    // Сцена дальнего леса — в точках экрана и привязана к его углу. Каждый слой нарисован крупными пикселями на своём
    // холсте и ложится на неё целиком, в ближайшую точку экрана. Если округлять слои до пикселей мира, они дрожат: камера идёт
    // по одной сетке, слой со своим параллаксом — по другой, и он то отстаёт на пиксель, то догоняет
    public sealed partial class KelpForestRenderer
    {
        private const int GroveCanvas = 0, GlowCanvas = 2, TrunkCanvas = 4, BeastCanvas = 5, SceneCanvases = 6;     // рощи и их плоды — по холсту на слой
        private const uint CanvasKept = 900;               // тиков без дела, после которых холсты отдаются видеокарте

        private static RenderTarget2D _sceneTarget;
        private static RenderTarget2D[] _sceneCanvases = new RenderTarget2D[SceneCanvases];
        private static RenderTarget2D[] _whales = new RenderTarget2D[2];          // кит за рощами и кит между ними
        private static bool _whaleBehind, _whaleBetween;
        private static Vector2 _whaleAt;
        private static Vector2 _corner;                    // угол экрана в мире
        private static uint _sceneFrame;                   // когда её рисовали

        #region Кадр

        // false — на экране нет ни одной клетки дальнего леса
        private static bool RenderBackdrop(GraphicsDevice device)
        {
            Texture2D white = TextureAssets.MagicPixel.Value;
            Vector2 shift = -_origin / Pixel;
            RefreshCells(white);
            if (!_cellAny)
                return false;

            _corner = Main.screenPosition;
            _sceneFrame = Main.GameUpdateCount;
            bool groves = !_greatShown || !_greatOnly;
            RefreshWhales(device);
            if (_greatShown)
                RenderGreat(device);
            if (groves)
                RefreshGroves(device, BackdropTone());

            // Скала под настилами и валом у зева логова — перед лесом. Змей ближе неё и светит сам
            BeginCanvas(device, ref _backTarget);
            RefreshRock();
            DrawRock(device);
            DeepBeast.DrawInForest(_origin, behindKelp: false);

            EnsureTarget(device, ref _sceneTarget, Main.screenWidth, Main.screenHeight);
            device.SetRenderTarget(_sceneTarget);
            device.Clear(Color.Transparent);
            (_canvasFrom, _canvasSize) = ((_corner - _origin) / Pixel, CanvasSize);
            if (groves)
                DrawGroves(device, white, shift);
            // Большая вода ложится на экран сама, под эту сцену: здесь ей только освобождают место
            if (_greatShown)
                DrawPass(device, white, _greatCells.Vertices, _greatCells.Quads, EraseBlend, shift);
            DrawLairRock(device);
            LayCanvas(device, _backTarget, Vector2.Zero);
            // Где дальнего леса нет — стираем: там видна настоящая стена или блок
            DrawPass(device, white, _eraseCells.Vertices, _eraseCells.Quads, EraseBlend, shift);
            (_canvasFrom, _canvasSize) = (Vector2.Zero, Vector2.Zero);
            return true;
        }

        // Меши рощ — в пространстве слоя, слой сдвигается матрицей. За каждой рощей — своя гряда и муть
        private static void RefreshGroves(GraphicsDevice device, Vector3 tone)
        {
            for (int index = 0; index < BackdropLayers.Length; index++)
            {
                BackdropLayer layer = BackdropLayers[index];
                _layerShift[index] = LayerShift(layer.Parallax, layer.ParallaxY);
                CollectBackdropLayer(index, tone);

                BeginCanvas(device, ref _sceneCanvases[GroveCanvas + index]);
                DrawMeshes(device, _layerMeshes[index], _atlasHaze.Value, BlendState.AlphaBlend, _layerShift[index], false);
                BeginScenery();
                if (index > 0)
                    AddLianas(layer, tone);
                AddRidge(layer, tone);
                if (index == 0)
                    AddFog(0.60f, 1.10f, 0.18f, 0.45f, _layerShift[index].Y);
                FlushScenery(device);

                BeginCanvas(device, ref _sceneCanvases[GlowCanvas + index]);
                DrawMeshes(device, _layerMeshes[index], _atlasGlow.Value, EmissiveBlend, _layerShift[index], true);
            }

            // Стволы у самой камеры и ноги среди них. Свет берут по вершинам
            BeginCanvas(device, ref _sceneCanvases[TrunkCanvas]);
            BeginScenery();
            AddNearTrunks(tone);
            FlushScenery(device);
            DrawLegs(device, tone);

            // Змей вдали стоит в мире, как и скала
            BeginCanvas(device, ref _sceneCanvases[BeastCanvas]);
            DeepBeast.DrawInForest(_origin, behindKelp: true);
        }

        private static void DrawGroves(GraphicsDevice device, Texture2D white, Vector2 shift)
        {
            Vector2 LayerOffset(float parallax, float parallaxY) => SceneShift(parallax, parallaxY) - LayerShift(parallax, parallaxY);

            // 1. Хребет у горизонта. Рисуем на весь кадр: лишнее сотрёт последний проход
            BeginScenery(_deep.Value);
            AddDeepRange();
            FlushScenery(device);
            LayWhale(device, behind: true);
            BeginScenery();
            AddFog(0.45f, 1f, 0.20f, 0.25f, SceneShift(1f, BackdropLayers[0].ParallaxY).Y);
            FlushScenery(device);

            // 2. Рощи
            for (int index = 0; index < BackdropLayers.Length; index++)
            {
                LayCanvas(device, _sceneCanvases[GroveCanvas + index], LayerOffset(BackdropLayers[index].Parallax, BackdropLayers[index].ParallaxY));
                if (index == 0)
                {
                    LayWhale(device, behind: false);
                    LayCanvas(device, _sceneCanvases[BeastCanvas], Vector2.Zero);
                }
            }

            // 3. Свет мира — как на стене
            DrawPass(device, white, _lightCells.Vertices, _lightCells.Quads, MultiplyBlend, shift);

            // 4. Далёкие плоды тлеют сами, свет им не нужен. На холсте у них нет прозрачности, и он прибавляется
            for (int index = 0; index < BackdropLayers.Length; index++)
                LayCanvas(device, _sceneCanvases[GlowCanvas + index], LayerOffset(BackdropLayers[index].Parallax, BackdropLayers[index].ParallaxY));

            // 5. То, что стоит ближе плодов
            LayCanvas(device, _sceneCanvases[TrunkCanvas], LayerOffset(NearParallax, NearParallaxY));
        }

        #endregion

        #region Холсты

        private static Vector2 CanvasSize => new(Main.screenWidth / (float)Pixel, Main.screenHeight / (float)Pixel);

        // Ближайшая точка экрана, в пикселях цели
        private static float SnapX(float x) => Snap(x, (_corner.X - _origin.X) / Pixel);

        private static float SnapY(float y) => Snap(y, (_corner.Y - _origin.Y) / Pixel);

        private static float Snap(float value, float edge) => MathF.Round((value - edge) * Pixel) / Pixel + edge;

        private static void BeginCanvas(GraphicsDevice device, ref RenderTarget2D canvas)
        {
            EnsureTarget(device, ref canvas);
            device.SetRenderTarget(canvas);
            device.Clear(Color.Transparent);
        }

        private static void LayCanvas(GraphicsDevice device, Texture2D canvas, Vector2 at)
        {
            BeginScenery(canvas);
            Vector2 size = canvas.Size();
            AddSprite(at, at + new Vector2(size.X, 0f), at + size, at + new Vector2(0f, size.Y), canvas.Bounds, Color.White);
            FlushScenery(device);
        }

        private static void RefreshWhales(GraphicsDevice device)
        {
            _whaleBehind = ForestGiants.Glow > 0f || ForestGiants.Current is ForestGiants.Scene.Far or ForestGiants.Scene.Gulp;
            _whaleBetween = ForestGiants.Current is ForestGiants.Scene.Near or ForestGiants.Scene.Above;
            if (!_whaleBehind && !_whaleBetween)
                return;

            // Кит целится в пиксели холста, поэтому начало холста на это время тоже привязано к экрану
            Vector2 origin = _origin, from = _corner - new Vector2(TargetPadding * Pixel);
            _whaleAt = (from - origin) / Pixel;
            _origin = from;
            if (_whaleBehind)
            {
                BeginCanvas(device, ref _whales[0]);
                DrawGiantsBehind(device);
            }
            if (_whaleBetween)
            {
                BeginCanvas(device, ref _whales[1]);
                DrawGiantsBetween(device);
            }
            _origin = origin;
        }

        private static void LayWhale(GraphicsDevice device, bool behind)
        {
            if (behind ? _whaleBehind : _whaleBetween)
                LayCanvas(device, _whales[behind ? 0 : 1], _whaleAt);
        }

        private static void DropScene()
        {
            DisposeScene(_sceneTarget, _sceneCanvases, _whales);
            _sceneTarget = null;
            _sceneCanvases = new RenderTarget2D[SceneCanvases];
            _whales = new RenderTarget2D[2];
        }

        private static void DisposeScene(RenderTarget2D scene, RenderTarget2D[] canvases, RenderTarget2D[] whales)
        {
            scene?.Dispose();
            foreach (RenderTarget2D canvas in canvases)
                canvas?.Dispose();
            foreach (RenderTarget2D whale in whales)
                whale?.Dispose();
        }

        #endregion
    }
}
