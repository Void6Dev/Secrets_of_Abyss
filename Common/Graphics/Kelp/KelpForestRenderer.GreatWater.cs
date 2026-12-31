using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Systems.BlackForest;

namespace SoADev.Common.Graphics.Kelp
{
    // Задник Большой воды: затопленная роща великанов уходит к светлому горизонту. Это не слои с рисунком, а пространство:
    // у всего есть место на дне и глубина p — доля хода камеры, она же масштаб (1 — плоскость мира). Дно рисуется строками,
    // у каждой своя глубина, поэтому оно раскрывается, когда камера поднимается, и сплющивается, когда она у самого дна.
    // Посреди рощи — просека с песчаным руслом, она петляет до горизонта, и вдоль неё лежит скелет кита.
    // Здесь — где роща видна, вода, дно и свет; сами растения — в GreatWater.Grove, живность и рёбра — в GreatWater.Life.
    // Сцена рисуется в свою цель и ложится на обычный дальний лес там, где Большая вода (BlackForestSystem.GreatWaterShare).
    // Рисунки сделаны под каждую глубину отдельно, пиксели везде одного размера: ~/.cache/soa-art/black_forest/nave
    public sealed partial class KelpForestRenderer
    {
        private const string GreatPath = AmbiencePath + "ForestGreat";

        private const float GreatLightFrom = 0.18f;        // свет мира достаёт только до ближних рядов

        // Камера: горизонт ниже середины кадра, когда она высоко, и выше, когда у дна. Пиксели цели
        private const float HorizonLow = -50f, HorizonHigh = 25f, HorizonRise = 800f;
        private const float EyeAbove = 70f, EyeMin = 20f;

        // Дно: 256 точек в узоре, под каждую дальность — свой уровень, смазанный в глубину
        private const int FloorTile = 256, FloorLevels = 6;
        private const float FloorDepth = 230f;             // точек узора до плоскости мира
        private const float FloorFrom = 0.045f, FloorTo = 1.2f;
        private const float FloorFar = 1f, FloorNear = 0.46f, FloorDarkAt = 0.6f;
        private const float SandHalf = 210f, SandLight = 1.05f;
        private const float CausticLight = 0.34f, CausticTo = 0.9f;       // блики на дне гаснут к камере

        private const int GreatHazePlanes = 6;             // между дальними рядами стоит дымка
        private const int Motes = 90;
        private static readonly Vector3 GreatHaze = new(0.10f, 0.38f, 0.45f), GreatCore = new(0.24f, 0.74f, 0.68f);      // дымка по бокам и у светлого ядра
        private static readonly Vector3 MoteTint = new(0.40f, 0.74f, 0.72f);
        private const float CoreParallax = 0.04f, CoreReach = 460f;       // светлое ядро на горизонте: ход и полуширина

        // К бокам Большой воды между рядами густеет муть цвета тёмного леса: первой тонет даль, ближние ряды остаются силуэтами.
        // Поэтому лес сменяет рощу уже в темноте, и два рисунка не просвечивают друг сквозь друга. Тайлы от края внутрь и наружу
        private const float GloomIn = 42f, GloomOut = 6f, GloomStrength = 0.46f;
        private const int GloomSteps = 8;
        private static readonly Vector3 GloomTint = new(0.03f, 0.09f, 0.14f);

        // Столбы света: после каких рядов стоят и какой силы
        private const float BeamSpacing = 210f, BeamSlope = 0.40f;
        private static readonly Vector3 BeamTint = new(0.16f, 0.62f, 0.60f);

        // Сетка ряда построена от его середины и дна: пока камера плывёт, она только сдвигается. Перестраиваются ряды по очереди
        private const int GreatInterval = 6;
        private const float GreatMargin = 56f;             // пикселей цели за кадром: столько ряд проедет без перестройки
        private sealed class GreatRow
        {
            public VertexPositionColorTexture[] Vertices = new VertexPositionColorTexture[1 << 12];
            public int Quads;
            public Vector2 BuiltAt;
            public Vector2 DrawnFrom;                      // место камеры, для которого нарисован холст
            public uint BuiltFrame;
            public RenderTarget2D Canvas;
        }
        private static GreatRow[] _greatRows;
        private static Vector2 _rowShift;                  // на сколько куст, который сейчас строят, отошёл от своего ряда: он ближе или дальше его
        private static Vector2 _rowAt;                     // где сейчас стоит ряд: столбец середины Большой воды и его дно

        private const float WhaleBehind = 0.15f, WhaleBetween = 0.40f;   // за какими рядами проходит кит

        // Кадр умножается сам на себя и прибавляется к себе же: чем светлее точка, тем сильнее
        private static readonly BlendState LiftBlend = new()
        {
            ColorSourceBlend = Blend.DestinationColor, ColorDestinationBlend = Blend.One,
            AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One
        };

        // Подсвеченная вода (SealstoneLight.GreatLight) ложится на задник ровной сиреневой дымкой. Большую её часть вычитаем заранее, краски остаются чистыми
        private static readonly BlendState HazeBlend = new()
        {
            ColorSourceBlend = Blend.BlendFactor, ColorDestinationBlend = Blend.One, ColorBlendFunction = BlendFunction.ReverseSubtract,
            AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One, BlendFactor = new Color(0.10f, 0.05f, 0.23f)
        };

        private static Asset<Texture2D> _great, _greatFloor, _greatWater;
        private static RenderTarget2D _greatTarget;
        private static readonly CellMesh _greatCells = new(), _greatView = new();    // доля Большой воды — и она же для выкладки на экран
        private static uint _greatFrame;                   // когда её рисовали
        private static float[] _greatShare = Array.Empty<float>();       // по углам клеток
        private static bool _greatShown, _greatOnly;       // видна; кроме неё, леса в кадре нет

        private static float _horizon, _eye;               // строка горизонта и высота камеры над дном
        private static float _greatX, _greatMiddle;        // камера от середины Большой воды; середина кадра

        #region Где она видна

        private static void MeasureGreat(Rectangle area)
        {
            _greatCells.Quads = _greatView.Quads = 0;
            _greatShown = _greatOnly = false;
            if (!BlackForestSystem.HasGreatWater)
                return;

            int stride = area.Width + 1, corners = stride * (area.Height + 1);
            if (_greatShare.Length < corners)
                _greatShare = new float[corners];
            for (int i = 0; i < corners; i++)
            {
                _greatShare[i] = BlackForestSystem.GreatWaterShare(area.X + i % stride, area.Y + i / stride);
                _greatShown |= _greatShare[i] > 0f;
            }
            if (!_greatShown)
                return;

            _greatOnly = true;
            _greatShown = false;
            for (int y = 0; y < area.Height; y++)
            {
                for (int x = 0; x < area.Width; x++)
                {
                    if (_cellCover[y * area.Width + x] <= 0f)
                        continue;
                    int at = y * stride + x;
                    float least = Math.Min(Math.Min(_greatShare[at], _greatShare[at + 1]), Math.Min(_greatShare[at + stride], _greatShare[at + stride + 1]));
                    float most = Math.Max(Math.Max(_greatShare[at], _greatShare[at + 1]), Math.Max(_greatShare[at + stride], _greatShare[at + stride + 1]));
                    _greatOnly &= least >= 1f;
                    _greatShown |= most > 0f;
                    if (most > 0f)
                        x = AddGreatRun(area, x, y, least >= 1f);
                }
            }
        }

        // Сплошные клетки подряд — одним куском. Возвращает последний его столбец
        private static int AddGreatRun(Rectangle area, int x, int y, bool full)
        {
            int stride = area.Width + 1, at = y * stride, last = x;
            float cover = _cellCover[y * area.Width + x];
            while (full && last + 1 < area.Width && _cellCover[y * area.Width + last + 1] == cover && _greatShare[at + last + 2] >= 1f && _greatShare[at + stride + last + 2] >= 1f)
                last++;
            float a = _greatShare[at + x], b = _greatShare[at + last + 1], c = _greatShare[at + stride + last + 1], d = _greatShare[at + stride + x];
            AddGreatCells(_greatCells, area.X + x, area.Y + y, last - x + 1, a, b, c, d);
            // Сверху ляжет обычный лес со своей долей, поэтому на экране сцена сплошная. Неполны только клетки у стен
            float View(float share) => cover >= 1f ? 1f : share * cover / (1f - cover + share * cover);
            AddGreatCells(_greatView, area.X + x, area.Y + y, last - x + 1, View(a), View(b), View(c), View(d));
            return last;
        }

        private static void AddGreatCells(CellMesh into, int x, int y, int count, float a, float b, float c, float d)
        {
            _cells = into.Vertices;
            _cellQuads = into.Quads;
            Vector2 from = ToTarget(new Vector2(x, y) * 16f), to = ToTarget(new Vector2(x + count, y + 1) * 16f);
            AddCell(from, new Vector2(to.X, from.Y), to, new Vector2(from.X, to.Y), Vector2.Zero, Color.White * a, Color.White * b, Color.White * c, Color.White * d);
            into.Vertices = _cells;
            into.Quads = _cellQuads;
        }

        // Прямо на экран, под холст остального леса: через него сцена прыгала бы по крупным пикселям мира
        private static void LayGreat(GraphicsDevice device)
        {
            if (_greatView.Quads == 0 || _greatTarget == null)
                return;
            Vector2 corner = _corner / Pixel, size = CanvasSize;
            for (int i = 0; i < _greatView.Quads * 4; i++)
            {
                Vector3 at = _greatView.Vertices[i].Position;
                _greatView.Vertices[i].TextureCoordinate = (new Vector2(at.X, at.Y) - corner) / size;
            }
            void Pass(Texture2D texture, BlendState blend)
            {
                ApplyEffect(device, texture, blend, Vector2.Zero);
                _effect.World = Matrix.CreateScale(Pixel, Pixel, 1f) * Matrix.CreateTranslation(-Main.screenPosition.X, -Main.screenPosition.Y, 0f);
                _effect.View = Main.Transform;
                _effect.Projection = Matrix.CreateOrthographicOffCenter(0, device.Viewport.Width, device.Viewport.Height, 0, -1, 1);
                _effect.DiffuseColor = new Vector3(ForestGloom.Light);
                _effect.CurrentTechnique.Passes[0].Apply();
                _effect.DiffuseColor = Vector3.One;
                DrawVertices(device, _greatView.Vertices, _greatView.Quads);
            }
            Pass(_greatTarget, BlendState.AlphaBlend);
            // Поверх задника игра кладёт тёмную воду, она съедает половину яркости. Света поднимаем её же мерой, тени остаются
            Pass(_greatTarget, LiftBlend);
            Pass(TextureAssets.MagicPixel.Value, HazeBlend);
        }

        private static void DropGreat()
        {
            DisposeGreat(_greatTarget, _greatRows);
            _greatTarget = null;
            _greatRows = null;
        }

        private static void DisposeGreat(RenderTarget2D scene, GreatRow[] rows)
        {
            scene?.Dispose();
            foreach (GreatRow row in rows ?? Array.Empty<GreatRow>())
                row?.Canvas?.Dispose();
        }

        #endregion

        #region Сцена

        private static void RenderGreat(GraphicsDevice device)
        {
            Vector2 camera = Main.screenPosition + Main.ScreenSize.ToVector2() / 2f, middle = (camera - _origin) / Pixel;
            float height = Math.Max((BlackForestSystem.GreatFloorY - camera.Y) / Pixel, EyeMin);
            _greatFrame = Main.GameUpdateCount;
            _greatX = (camera.X - BlackForestSystem.GreatMiddleX) / Pixel;
            _greatMiddle = middle.X;
            _horizon = middle.Y + MathHelper.Lerp(HorizonLow, HorizonHigh, Math.Min(height / HorizonRise, 1f));
            _eye = height + EyeAbove;

            // Ряды и кит — крупными пикселями, каждый на своём холсте. Сцена — в точках экрана, холсты по ней едут плавно
            for (int plane = 0; plane < GreatDepths.Length; plane++)
                RefreshGreatRow(device, plane);

            EnsureTarget(device, ref _greatTarget, Main.screenWidth, Main.screenHeight);
            device.SetRenderTarget(_greatTarget);
            device.Clear(Color.Black);
            (_canvasFrom, _canvasSize) = ((_corner - _origin) / Pixel, CanvasSize);

            BeginScenery(_greatWater.Value);
            AddGreatWater();
            FlushScenery(device);
            DrawGreatFloor(device);

            BeginScenery(_great.Value);
            AddGreatVeil(FloorFrom, FloorFrom + 0.12f, 0.75f, 0f);
            AddGreatGloom();
            AddGreatLife(0f, GreatDepths[0]);
            FlushScenery(device);
            for (int plane = 0; plane < GreatDepths.Length; plane++)
            {
                float p = GreatDepths[plane];
                GreatRow row = _greatRows[plane];
                LayCanvas(device, row.Canvas, GreatFoot(p) - row.BuiltAt - new Vector2(GreatMargin));

                BeginScenery(_great.Value);
                if (plane < GreatHazePlanes)
                    AddGreatHaze(p, 0.18f - 0.026f * plane);
                if ((plane & 1) == 1)
                    AddGreatBeams(p, 0.52f - 0.045f * plane, plane);
                AddGreatLife(p, plane + 1 < GreatDepths.Length ? GreatDepths[plane + 1] : 1f);
                AddGreatGloom();
                FlushScenery(device);

                if (LastBefore(plane, WhaleBehind))
                    LayWhale(device, behind: true);
                else if (LastBefore(plane, WhaleBetween))
                    LayWhale(device, behind: false);
            }
            BeginScenery(_great.Value);
            AddMotes();
            FlushScenery(device);
            (_canvasFrom, _canvasSize) = (Vector2.Zero, Vector2.Zero);
        }

        private static bool LastBefore(int plane, float depth) => GreatDepths[plane] < depth && (plane + 1 == GreatDepths.Length || GreatDepths[plane + 1] >= depth);

        private static Color GreatColor(float shade) => new(new Vector3(Math.Min(shade, 1f)));

        // Прибавляется к тому, что под ним: цель складывает умноженные цвета, прозрачность ноль
        private static Color GreatLight(Vector3 tint, float strength) => new(new Vector4(tint * strength, 0f));

        // Где на экране середина Большой воды на этой глубине и дно под ней
        private static Vector2 GreatFoot(float p) => new(SnapX(_greatMiddle - _greatX * p), SnapY(_horizon + _eye * p));

        // Даль: светлое ядро в конце просеки и лес-тень по сторонам. Горизонт — на середине рисунка
        private static void AddGreatWater()
        {
            int width = _scenerySheet.Width, rows = _scenerySheet.Height;
            float x = GreatFoot(CoreParallax).X - width / 2 + width, top = SnapY(_horizon) - rows / 2;
            while (x > 0f)
                x -= width;
            for (; x < TargetWidth; x += width)
            {
                AddSprite(new Vector2(x, top), new Vector2(x + width, top), new Vector2(x + width, top + rows), new Vector2(x, top + rows), new Rectangle(0, 0, width, rows), Color.White);
                if (top > 0f)
                    AddSprite(new Vector2(x, 0f), new Vector2(x + width, 0f), new Vector2(x + width, top), new Vector2(x, top), new Rectangle(0, 0, width, 1), Color.White);
            }
        }

        // Строка дна — один отрезок: по ширине узор сжат во столько же раз, во сколько она дальше. Сдвиг целый, при ходе камеры точки не мерцают
        private static void DrawGreatFloor(GraphicsDevice device)
        {
            BeginScenery(_greatFloor.Value);
            float horizon = SnapY(_horizon);
            for (float y = horizon + Math.Max(MathF.Floor(-horizon), 0f); y < TargetHeight; y++)
            {
                float p = (y + 0.5f - horizon) / _eye;
                if (p < FloorFrom)
                    continue;
                float z = FloorDepth / p, step = FloorDepth / (p * p * _eye);
                int level = Math.Clamp((int)MathF.Round(MathF.Log2(Math.Max(Math.Max(step, 0.5f / p), 1f))), 0, FloorLevels - 1);
                float row = (int)z % FloorTile + level * FloorTile + 0.5f, shift = -SnapX(_greatMiddle - _greatX * p), scale = 1f / Math.Min(p, 1f);
                float shade = MathHelper.Lerp(FloorFar, FloorNear, MathF.Sqrt(Math.Min(p / FloorDarkAt, 1f)));
                // Ниже — уже порода самого мира
                float bottom = p > FloorTo ? TargetHeight : y + 1f;

                void Strip(float from, float to, float texture, Color light, float slide = 0f)
                    => AddQuad(ref _sceneryVerts, ref _sceneryQuads, new Vector2(from, y), new Vector2(to, y), new Vector2(to, bottom), new Vector2(from, bottom),
                        new Vector2((from + shift + slide) * scale, texture), new Vector2((to + shift + slide) * scale, texture), new Vector2((to + shift + slide) * scale, texture), new Vector2((from + shift + slide) * scale, texture),
                        light, light, light, light);

                Strip(0f, TargetWidth, row, GreatColor(shade));
                (float sandLeft, float sandRight) = SandAt(p);
                float left = Math.Max(MathF.Round(sandLeft * p) - shift, 0f), right = Math.Min(MathF.Round(sandRight * p) - shift, TargetWidth);
                if (left < right)
                    Strip(left, right, row + FloorTile * FloorLevels, GreatColor(shade * SandLight));
                // Блики ползут по дну навстречу друг другу и вспыхивают там, где сходятся
                if (p < CausticTo)
                {
                    float glint = CausticLight * MathF.Sqrt(1f - p / CausticTo);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float caustic = (int)Wrapped(z + _time * 7f * side, FloorTile) + (level + 2 * FloorLevels) * FloorTile + 0.5f;
                        Strip(0f, TargetWidth, caustic, GreatLight(BeamTint, glint), MathF.Round(5f * p * side * MathF.Sin(_time * 0.5f + z * 0.05f)));
                    }
                }
                if (bottom >= TargetHeight)
                    break;
            }
            _uvScale = _strandUvScale;
            if (_sceneryQuads == 0)
                return;
            ApplyEffect(device, _scenerySheet, BlendState.AlphaBlend, Vector2.Zero);
            device.SamplerStates[0] = SamplerState.PointWrap;
            DrawVertices(device, _sceneryVerts, _sceneryQuads);
        }

        // Середина просеки на этой глубине, от середины Большой воды
        private static float GladeAt(float p) => 250f * MathF.Sin(0.42f / p + 0.6f);

        // Края песчаной дороги там же. Они рваные: каждые несколько точек вглубь свои
        private static (float Left, float Right) SandAt(float p)
        {
            float z = FloorDepth / p, ragged = 44f * (KelpLayout.Hash01((int)(z / 9f), GreatSeed) - 0.5f) + 42f * MathF.Sin(z * 0.013f) + 22f * MathF.Sin(z * 0.031f + 2f);
            float center = GladeAt(p) - ragged * 0.4f, half = SandHalf + ragged;
            return (center - half, center + half);
        }

        private static float Wrapped(float value, float period) => (value % period + period) % period;

        // Полоса во весь кадр, в середине — цвет светлого ядра
        private static void AddGreatGlow(float top, float bottom, float above, float below, float core)
        {
            float middle = GreatFoot(CoreParallax).X;
            Color Side(float strength) => new Color(GreatHaze) * strength;
            Color Core(float strength) => new Color(Vector3.Lerp(GreatHaze, GreatCore, core)) * strength;
            var white = new Vector2(2f);
            void Piece(float from, float to, Color a, Color b, Color c, Color d)
                => AddQuad(ref _sceneryVerts, ref _sceneryQuads, new Vector2(from, top), new Vector2(to, top), new Vector2(to, bottom), new Vector2(from, bottom), white, white, white, white, a, b, c, d);
            Piece(Math.Min(0f, middle - CoreReach), middle - CoreReach, Side(above), Side(above), Side(below), Side(below));
            Piece(middle - CoreReach, middle, Side(above), Core(above), Core(below), Side(below));
            Piece(middle, middle + CoreReach, Core(above), Side(above), Side(below), Core(below));
            Piece(middle + CoreReach, Math.Max(TargetWidth, middle + CoreReach), Side(above), Side(above), Side(below), Side(below));
        }

        // Дальний край дна тонет в воде
        private static void AddGreatVeil(float from, float to, float alphaFrom, float alphaTo)
        {
            AddGreatGlow(_horizon, _horizon + from * _eye, alphaFrom, alphaFrom, 0.9f);
            AddGreatGlow(_horizon + from * _eye, _horizon + to * _eye, alphaFrom, alphaTo, 0.9f);
        }

        private static void AddGreatHaze(float p, float strength)
        {
            float reach = 60f + 300f * p, half = strength * 0.5f;
            AddGreatGlow(_horizon - reach, _horizon - reach * 0.35f, 0f, half, 0.5f);
            AddGreatGlow(_horizon - reach * 0.35f, _horizon, half, strength, 0.5f);
            AddGreatGlow(_horizon, _horizon + reach * 0.35f, strength, half, 0.5f);
            AddGreatGlow(_horizon + reach * 0.35f, _horizon + reach, half, 0f, 0.5f);
        }

        // Стоит в мире, у самых краёв: ряды за ней едут каждый своим ходом
        private static void AddGreatGloom()
        {
            var white = new Vector2(2f);
            // Слоёв много, и вместе они темнеют быстро: начало у каждого пологое
            static Color Shade(float share) => new Color(GloomTint) * (GloomStrength * share * MathHelper.SmoothStep(0f, 1f, share));
            void Side(float edge, int outward)
            {
                float from = (edge - _origin.X) / Pixel - outward * GloomIn * CellTexels, step = outward * (GloomIn + GloomOut) * CellTexels / GloomSteps;
                for (int i = 0; i <= GloomSteps; i++)
                {
                    // Последний кусок ровный и кончается там, где рощу уже не видно
                    float a = from + step * i, b = a + (i < GloomSteps ? step : outward * (BlackForestSystem.GreatSideOut - GloomOut + 1f) * CellTexels);
                    if (Math.Max(a, b) <= 0f || Math.Min(a, b) >= TargetWidth)
                        continue;
                    Color near = Shade(i / (float)GloomSteps), far = Shade(Math.Min((i + 1f) / GloomSteps, 1f));
                    AddQuad(ref _sceneryVerts, ref _sceneryQuads, new Vector2(a, 0f), new Vector2(b, 0f), new Vector2(b, TargetHeight), new Vector2(a, TargetHeight),
                        white, white, white, white, near, far, far, near);
                }
            }
            Side(BlackForestSystem.GreatLeftX, -1);
            Side(BlackForestSystem.GreatRightX, 1);
        }

        // Столбы света: стоят в воде на своей глубине, каждый дышит в своём ритме и гаснет ко дну. Ближе к ядру они ярче
        private static void AddGreatBeams(float p, float strength, int salt)
        {
            Vector2 foot = GreatFoot(p);
            Rectangle rect = MarkRect(MarkBeam);
            float height = foot.Y + 12f, slant = height * BeamSlope, middle = GreatFoot(CoreParallax).X;
            int first = (int)MathF.Floor((-slant - 80f - foot.X) / BeamSpacing), last = (int)MathF.Ceiling((TargetWidth + 80f - foot.X) / BeamSpacing);
            for (int slot = first; slot <= last; slot++)
            {
                float hash = KelpLayout.Hash01(slot, GreatSeed + 40 + salt), breath = 0.5f + 0.5f * MathF.Sin(_time * (0.16f + 0.14f * hash) + hash * 40f);
                float x = foot.X + (slot + KelpLayout.Hash01(slot, GreatSeed + 50 + salt)) * BeamSpacing, wide = MathF.Round(MathHelper.Lerp(18f, 74f, KelpLayout.Hash01(slot, GreatSeed + 60 + salt)));
                float near = Math.Clamp(1f - Math.Abs(x + slant * 0.6f - middle) / 900f, 0.25f, 1f);
                x = SnapX(x + 14f * MathF.Sin(_time * 0.07f + slot * 2.3f));
                Color above = GreatLight(BeamTint, strength * breath * near), under = GreatLight(BeamTint, strength * breath * near * 0.45f);
                float bend = height * 0.62f;
                AddQuad(ref _sceneryVerts, ref _sceneryQuads, new Vector2(x, 0f), new Vector2(x + wide, 0f), new Vector2(x + wide + bend * BeamSlope, bend), new Vector2(x + bend * BeamSlope, bend),
                    rect.TopLeft(), rect.TopRight(), rect.BottomRight(), rect.BottomLeft(), above, above, under, under);
                AddQuad(ref _sceneryVerts, ref _sceneryQuads, new Vector2(x + bend * BeamSlope, bend), new Vector2(x + wide + bend * BeamSlope, bend), new Vector2(x + wide + slant, height), new Vector2(x + slant, height),
                    rect.TopLeft(), rect.TopRight(), rect.BottomRight(), rect.BottomLeft(), under, under, Color.Transparent, Color.Transparent);
            }
        }

        private static Rectangle MarkRect(int mark) => new(GreatMarks[mark * 6], GreatMarks[mark * 6 + 1], GreatMarks[mark * 6 + 2], GreatMarks[mark * 6 + 3]);

        private static void AddHalo(Vector2 at, float radius, Color light)
        {
            var reach = new Vector2(MathF.Round(radius));
            // На холсте ряда — по его пикселям, в сцене — по точкам экрана
            at = _canvasSize == Vector2.Zero ? Snapped(at) : new Vector2(SnapX(at.X), SnapY(at.Y));
            AddSprite(at - reach, at + new Vector2(reach.X, -reach.Y), at + reach, at + new Vector2(-reach.X, reach.Y), MarkRect(MarkHalo), light);
        }

        // Взвесь в толще: у каждой пылинки своя глубина
        private static void AddMotes()
        {
            float width = TargetWidth + 8f, height = TargetHeight + 8f;
            for (int i = 0; i < Motes; i++)
            {
                float p = MathHelper.Lerp(0.2f, 1.1f, KelpLayout.Hash01(i, GreatSeed + 1)), size = p > 0.8f ? 2f : 1f;
                float x = KelpLayout.Hash01(i, GreatSeed + 2) * width - _greatX * p + _time * 5f * p + 7f * MathF.Sin(_time * 0.3f + i);
                float y = KelpLayout.Hash01(i, GreatSeed + 3) * height + _eye * p + _time * 3f * p;
                var at = new Vector2(SnapX(_canvasFrom.X + Wrapped(x, width) - 4f), SnapY(_canvasFrom.Y + Wrapped(y, height) - 4f));
                Color color = new Color(MoteTint) * (0.10f + 0.16f * KelpLayout.Hash01(i, GreatSeed + 4));
                var white = new Vector2(2f);
                AddQuad(ref _sceneryVerts, ref _sceneryQuads, at, at + new Vector2(size, 0f), at + new Vector2(size), at + new Vector2(0f, size), white, white, white, white, color, color, color, color);
            }
        }

        #endregion
    }
}
