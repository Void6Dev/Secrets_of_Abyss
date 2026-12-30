using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Systems.BlackForest;
using SoADev.Content.Walls;
using SoADev.Content.Biomes;
using Strand = SoADev.Common.Systems.TideKelpPhysics.Strand;

namespace SoADev.Common.Graphics.Kelp
{
    // Дальний лес вместо стен II зоны (Чёрный лес). Вся вода зала заложена стенами биома;
    // там, где они стоят, вместо камня видна толща воды, а в ней слой за слоем: подводный хребет у горизонта,
    // две рощи силуэтов на грядах дна (атлас-дымка KelpAtlas_Haze), между ними муть, у самой камеры тёмные
    // стволы — всё на своём параллаксе (KelpForestRenderer.Scenery). Позади коротких настилов стоит тёмная скала
    // (KelpForestRenderer.Slabs и .Rock), а в логове змея вместо леса своя (KelpForestRenderer.Lair).
    // Ведёт себя как стена: освещается светом мира (но не темнее своего тления), лежит под блоками,
    // в клетках с блоками и без стен его нет, на границе зоны плавно переходит в обычную стену.
    // Стены игрока и построек не трогает — только стены биома
    public sealed partial class KelpForestRenderer
    {
        private readonly struct BackdropLayer
        {
            public float Parallax { get; init; }       // доля хода камеры по горизонтали: 0 — у горизонта
            public float ParallaxY { get; init; }      // то же по вертикали, слабее: гряды уезжают медленно
            public float Spacing { get; init; }        // px между стеблями слоя
            public float Density { get; init; }        // доля занятых мест в роще
            public float Clearing { get; init; }       // доля полян: на них сквозь слой видны дальние
            public float Brightness { get; init; }
            public float Glow { get; init; }           // яркость далёких плодов
            public int Seed { get; init; }
            public Rectangle Ridge { get; init; }      // гряда дна на листе ForestScenery
            public float RidgeAt { get; init; }        // её гребень, доля высоты экрана
            public float RidgeShade { get; init; }
        }

        // Дальний слой первым: ближний ложится поверх. Рощи — почти чёрные силуэты: светлее них только вода у горизонта
        // и плоды. Слой ещё умножается на свет мира, как стена
        private static readonly BackdropLayer[] BackdropLayers =
        {
            new() { Parallax = 0.30f, ParallaxY = 0.08f, Spacing = 30f, Density = 0.95f, Clearing = 0.56f, Brightness = 0.30f, Glow = 0.14f, Seed = 101,
                Ridge = new Rectangle(0, 128, 256, 72), RidgeAt = 0.76f, RidgeShade = 0.28f },
            new() { Parallax = 0.55f, ParallaxY = 0.16f, Spacing = 40f, Density = 0.72f, Clearing = 0.60f, Brightness = 0.34f, Glow = 0.18f, Seed = 202,
                Ridge = new Rectangle(0, 200, 256, 96), RidgeAt = 0.90f, RidgeShade = 0.28f },
        };
        private const float GroveStep = 7f;                // мест слоя на одну рощу или поляну
        private const float WakeLean = 0.10f;              // рад: на сколько клонит рощу вода за великаном
        private const float RootBelowRidge = 60f;          // комель прячется за грядой и в её ложбинах

        private const int BackdropZone = 2;                // Чёрный лес
        private const int BackdropMaxSegments = 100;
        private const float BackdropTintShare = 0.45f;     // насколько силуэты уходят в оттенок зоны
        // Свет не ниже этого: в Чёрном лесу мир почти не освещён, и честная стена была бы
        // чёрной — лес за ней тлеет сам, как и живой лес (SelfLight)
        private const float BackdropLightFloor = 0.46f;
        private const float BackdropEdgeFade = 0.12f;      // доля зоны по глубине на переход в стены

        private const float LairFadeTiles = 24f;           // от зева логова наружу

        private static RenderTarget2D _backTarget;
        private static bool _hasBackdrop;
        private static readonly Dictionary<long, Strand> _backdropStrands = new();

        // Ореолы дальних плодов не рисуются: мягкое пятно легло бы и на блоки
        private static readonly List<Bloom> _backBloomsDiscard = new();

        // Клетки экрана: доля дальнего леса (0 — обычная стена или блок) и свет по углам
        private static float[] _cellCover = Array.Empty<float>();
        private static Vector3[] _cornerLight = Array.Empty<Vector3>();
        private static Vector3[] _tileLight = Array.Empty<Vector3>();
        private static VertexPositionColorTexture[] _cells = Array.Empty<VertexPositionColorTexture>();
        private static int _cellQuads;

        // Клетки стоят в мире, и свет в них меняется плавно: пересчитываем раз в CellInterval тиков.
        // Сетка прибита к шагу CellSnap тайлов, с запасом в него же, — движение камеры её не сбивает
        private const int CellInterval = 4;
        private const int CellSnap = 4;
        private sealed class CellMesh
        {
            public VertexPositionColorTexture[] Vertices = new VertexPositionColorTexture[1 << 12];
            public int Quads;
        }
        private static readonly CellMesh _lightCells = new(), _eraseCells = new();
        private static Rectangle _cellArea;
        private static uint _cellTick;
        private static bool _cellAny;

        private static BlendState _multiplyBlend;
        private static BlendState _eraseBlend;

        // Свет умножает цвет и не трогает прозрачность — как свет на стене
        private static BlendState MultiplyBlend => _multiplyBlend ??= new BlendState
        {
            ColorSourceBlend = Blend.Zero,
            ColorDestinationBlend = Blend.SourceColor,
            AlphaSourceBlend = Blend.Zero,
            AlphaDestinationBlend = Blend.One,
        };

        // Стирает на долю альфы источника: там, где дальнего леса нет, видна настоящая стена
        private static BlendState EraseBlend => _eraseBlend ??= new BlendState
        {
            ColorSourceBlend = Blend.Zero,
            ColorDestinationBlend = Blend.InverseSourceAlpha,
            AlphaSourceBlend = Blend.Zero,
            AlphaDestinationBlend = Blend.InverseSourceAlpha,
        };

        private enum CellPass
        {
            Light,
            Erase,
        }

        // Дешёвая проверка до обхода клеток: камера в биоме у II зоны. «Фон: выкл.» в настройках
        // видео убирает дальний лес — на его месте обычные стены
        private static float BackdropAmount()
        {
            // Со смертью игрока TideAtmosphere гаснет, а камера остаётся в лесу: до возрождения он на месте
            bool dead = Main.LocalPlayer.dead;
            if (!Main.BackgroundEnabled || (!TideAtmosphere.IsActive && !dead) || !NobodysShoreWorldData.HasBounds)
                return 0f;
            float depth = TideAtmosphere.DepthLevel;
            if (depth <= BackdropZone - 1.6f || depth >= BackdropZone + 0.6f)
                return 0f;
            return dead ? 1f : TideAtmosphere.Presence;
        }

        // Цель уже выбрана и очищена. false — на экране нет ни одной клетки дальнего леса
        private static bool RenderBackdrop(GraphicsDevice device)
        {
            Texture2D white = TextureAssets.MagicPixel.Value;
            Vector3 tone = BackdropTone();
            Vector2 shift = -_origin / Pixel;
            RefreshCells(white);
            if (!_cellAny)
                return false;

            // 1. Хребет у горизонта. Рисуем на весь кадр: лишнее сотрёт последний проход
            BeginScenery(_deep.Value);
            AddDeepRange();
            FlushScenery(device);
            DrawGiantsBehind(device);
            BeginScenery();
            AddFog(0.45f, 1f, 0.20f, 0.25f, BackdropLayers[0].ParallaxY);
            FlushScenery(device);

            // 2. Рощи: меши в пространстве слоя, слой сдвигается матрицей. За каждой — своя гряда и муть
            for (int index = 0; index < BackdropLayers.Length; index++)
            {
                BackdropLayer layer = BackdropLayers[index];
                _layerShift[index] = LayerShift(layer.Parallax, layer.ParallaxY);
                CollectBackdropLayer(index, tone);
                DrawMeshes(device, _layerMeshes[index], _atlasHaze.Value, BlendState.AlphaBlend, _layerShift[index], false);

                BeginScenery();
                if (index > 0)
                    AddLianas(layer, tone);
                AddRidge(layer, tone);
                if (index == 0)
                    AddFog(0.60f, 1.10f, 0.18f, 0.45f, layer.ParallaxY);
                FlushScenery(device);
                if (index == 0)
                {
                    DrawGiantsBetween(device);
                    DeepBeast.DrawInForest(_origin, behindKelp: true);
                }
            }

            // 3. Свет мира — как на стене
            DrawPass(device, white, _lightCells.Vertices, _lightCells.Quads, MultiplyBlend, shift);

            // 4. Далёкие плоды тлеют сами, свет им не нужен
            for (int index = 0; index < BackdropLayers.Length; index++)
                DrawMeshes(device, _layerMeshes[index], _atlasGlow.Value, EmissiveBlend, _layerShift[index], true);

            // 5. То, что стоит ближе плодов: тёмные стволы у камеры и ноги среди них. Свет берут по вершинам
            BeginScenery();
            AddNearTrunks(tone);
            FlushScenery(device);
            DrawLegs(device, tone);

            // 6. Скала: в логове — вместо леса, под настилами и валом у зева — перед ним. Змей ближе неё и светит сам
            RefreshRock();
            DrawLairRock(device);
            DrawRock(device);
            DeepBeast.DrawInForest(_origin, behindKelp: false);

            // 7. Где дальнего леса нет — стираем: там видна настоящая стена или блок
            DrawPass(device, white, _eraseCells.Vertices, _eraseCells.Quads, EraseBlend, shift);
            return true;
        }

        private static void RefreshCells(Texture2D white)
        {
            int left = (int)MathF.Floor(_origin.X / (16f * CellSnap)) * CellSnap;
            int top = (int)MathF.Floor(_origin.Y / (16f * CellSnap)) * CellSnap;
            var area = new Rectangle(left, top, TargetWidth * Pixel / 16 + 2 + CellSnap, TargetHeight * Pixel / 16 + 2 + CellSnap);
            uint age = Main.GameUpdateCount - _cellTick;
            if (area == _cellArea && age < CellInterval)
                return;

            _cellArea = area;
            _cellTick = Main.GameUpdateCount;
            _cellAny = MeasureCells(area.X, area.Y, area.Width, area.Height);
            if (!_cellAny)
                return;
            BuildCells(_lightCells, area, CellPass.Light, white);
            BuildCells(_eraseCells, area, CellPass.Erase, white);
        }

        private static void BuildCells(CellMesh into, Rectangle area, CellPass pass, Texture2D white)
        {
            _cells = into.Vertices;
            BuildCells(area.X, area.Y, area.Width, area.Height, pass, white);
            into.Vertices = _cells;
            into.Quads = _cellQuads;
        }

        private static readonly List<StrandMesh>[] _layerMeshes = { new(), new() };
        private static readonly Vector2[] _layerShift = new Vector2[2];

        // Доля дальнего леса по клеткам и свет по углам клеток (среднее четырёх соседних
        // тайлов — плавно, как у стен). true — есть хоть одна клетка
        private static bool MeasureCells(int left, int top, int columns, int rows)
        {
            if (_cellCover.Length < columns * rows)
                _cellCover = new float[columns * rows];
            if (_cornerLight.Length < (columns + 1) * (rows + 1))
                _cornerLight = new Vector3[(columns + 1) * (rows + 1)];

            ushort stoneWall = (ushort)ModContent.WallType<Tidestone_wall>();
            ushort sandWall = (ushort)ModContent.WallType<Tidesand_wall>();
            ushort shellWall = (ushort)ModContent.WallType<Shellstone_wall>();   // у границы заходит в зону леса
            bool any = false;
            // Колонками: так тайлы лежат в памяти
            for (int x = 0; x < columns; x++)
            {
                for (int y = 0; y < rows; y++)
                {
                    float cover = CellCover(left + x, top + y, stoneWall, sandWall, shellWall);
                    _cellCover[y * columns + x] = cover;
                    any |= cover > 0f;
                }
            }
            if (!any)
                return false;

            // Свет тайлов — по разу на тайл (с рамкой в тайл справа и снизу), углы — среднее четырёх соседей
            int stride = columns + 1;
            if (_tileLight.Length < stride * (rows + 1))
                _tileLight = new Vector3[stride * (rows + 1)];
            for (int x = 0; x <= columns; x++)
            {
                for (int y = 0; y <= rows; y++)
                    _tileLight[y * stride + x] = Lighting.GetColor(left + x, top + y).ToVector3();
            }

            var floor = new Vector3(BackdropLightFloor);
            for (int y = 0; y <= rows; y++)
            {
                for (int x = 0; x <= columns; x++)
                {
                    int x0 = Math.Max(x - 1, 0), y0 = Math.Max(y - 1, 0);
                    Vector3 sum = _tileLight[y0 * stride + x0] + _tileLight[y0 * stride + x]
                        + _tileLight[y * stride + x0] + _tileLight[y * stride + x];
                    _cornerLight[y * stride + x] = Vector3.Max(sum * 0.25f, floor);
                }
            }
            return true;
        }

        private static float CellCover(int x, int y, ushort stoneWall, ushort sandWall, ushort shellWall)
        {
            if (!WorldGen.InWorld(x, y, 1))
                return 0f;
            Tile tile = Main.tile[x, y];
            if (tile.WallType != stoneWall && tile.WallType != sandWall && tile.WallType != shellWall)
                return 0f;
            if (tile.HasTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType])
                return 0f;

            float depth = NobodysShoreWorldData.DepthLevelAt(x, y);
            if (depth < BackdropZone - 1 || depth > BackdropZone)
                return 0f;
            float fraction = depth - (BackdropZone - 1);
            float below = MathHelper.SmoothStep(0f, 1f, Math.Min((1f - fraction) / BackdropEdgeFade, 1f));
            // Логово змея лежит у самого дна зоны, а его видно только в дальнем лесу: там он не тает
            if (below < 1f)
                below = Math.Max(below, BlackForestSystem.LairNearness(x, LairFadeTiles));
            return MathHelper.SmoothStep(0f, 1f, Math.Min(fraction / BackdropEdgeFade, 1f)) * below;
        }

        private static void BuildCells(int left, int top, int columns, int rows, CellPass pass, Texture2D white)
        {
            _cellQuads = 0;
            var uv = new Vector2(0.5f / white.Width, 0.5f / white.Height);
            if (pass == CellPass.Erase)
            {
                BuildEraseRuns(left, top, columns, rows, uv);
                return;
            }

            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < columns; x++)
                {
                    // Свет — по углам клетки, плавно, как на стене
                    if (_cellCover[y * columns + x] <= 0f)
                        continue;
                    int stride = columns + 1;
                    var c0 = new Color(_cornerLight[y * stride + x]);
                    var c1 = new Color(_cornerLight[y * stride + x + 1]);
                    var c2 = new Color(_cornerLight[(y + 1) * stride + x + 1]);
                    var c3 = new Color(_cornerLight[(y + 1) * stride + x]);

                    var world = new Vector2((left + x) * 16f, (top + y) * 16f);
                    AddCell(ToTarget(world), ToTarget(world + new Vector2(16f, 0f)),
                        ToTarget(world + new Vector2(16f, 16f)), ToTarget(world + new Vector2(0f, 16f)), uv,
                        c0, c1, c2, c3);
                }
            }
        }

        // Стирание ровное — подряд идущие клетки с одной долей склеиваются в полосу:
        // квадов в десятки раз меньше, чем клеток
        private static void BuildEraseRuns(int left, int top, int columns, int rows, Vector2 uv)
        {
            for (int y = 0; y < rows; y++)
            {
                int x = 0;
                while (x < columns)
                {
                    float cover = _cellCover[y * columns + x];
                    int start = x;
                    while (x < columns && _cellCover[y * columns + x] == cover)
                        x++;
                    if (cover >= 1f)
                        continue;

                    var c = new Color(0, 0, 0, (int)((1f - cover) * 255f));
                    var world = new Vector2((left + start) * 16f, (top + y) * 16f);
                    float width = (x - start) * 16f;
                    AddCell(ToTarget(world), ToTarget(world + new Vector2(width, 0f)),
                        ToTarget(world + new Vector2(width, 16f)), ToTarget(world + new Vector2(0f, 16f)), uv,
                        c, c, c, c);
                }
            }
        }

        private static void AddCell(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Vector2 uv,
            Color ca, Color cb, Color cc, Color cd)
        {
            int v = _cellQuads * 4;
            if (v + 4 > _cells.Length)
                Array.Resize(ref _cells, _cells.Length * 2);
            _cells[v] = new VertexPositionColorTexture(new Vector3(a, 0f), ca, uv);
            _cells[v + 1] = new VertexPositionColorTexture(new Vector3(b, 0f), cb, uv);
            _cells[v + 2] = new VertexPositionColorTexture(new Vector3(c, 0f), cc, uv);
            _cells[v + 3] = new VertexPositionColorTexture(new Vector3(d, 0f), cd, uv);
            _cellQuads++;
        }

        // Оттенок зоны: силуэты и толща уходят в цвет воды
        private static Vector3 BackdropTone()
        {
            Vector3 tint = TideAtmosphere.Profile.Tint;
            float strongest = Math.Max(tint.X, Math.Max(tint.Y, tint.Z));
            return Vector3.Lerp(Vector3.One, strongest > 0f ? tint / strongest : Vector3.One, BackdropTintShare);
        }

        // Слой стоит дальше камеры: его пространство отстаёт от мира на долю хода камеры (LayerShift).
        // По высоте оно отсчитано от верха экрана, когда камера в середине леса. Меши строятся в нём и кэшируются
        private static void CollectBackdropLayer(int index, Vector3 tone)
        {
            BackdropLayer layer = BackdropLayers[index];
            List<StrandMesh> meshes = _layerMeshes[index];
            meshes.Clear();

            Rectangle view = ViewRect();
            Vector2 toLayer = _origin + _layerShift[index] * Pixel;
            view.Offset((int)-toLayer.X, (int)-toLayer.Y);

            int first = (int)MathF.Floor(view.Left / layer.Spacing);
            int last = (int)MathF.Ceiling(view.Right / layer.Spacing);
            for (int slot = first; slot <= last; slot++)
            {
                if (KelpLayout.Hash01(slot, layer.Seed) > layer.Density || OnClearing(layer, slot))
                    continue;

                long key = long.MinValue | ((long)index << 40) | (uint)slot;
                StrandMesh mesh = MeshOf(key);
                // Камера прыгнула по высоте (телепорт, падение) — меш обрезан не по тому кадру
                if (mesh.Layout == null || mesh.Due(BackdropInterval) || Math.Abs(view.Top - mesh.ViewTop) > CullMarginPx / 2f)
                {
                    mesh.ViewTop = view.Top;
                    _flat = true;
                    _flatColor = tone * layer.Brightness;
                    _flatAlpha = 1f;
                    // Плоды дальней рощи светят и сквозь тушу: за ней их гасит её тень
                    float shownX = _origin.X + _layerShift[index].X * Pixel + slot * layer.Spacing;
                    _glowScale = index == 0 ? layer.Glow * (1f - ForestGiants.ShadeAt(shownX)) : layer.Glow;
                    BeginMesh(mesh);
                    _bloomSink = _backBloomsDiscard;
                    try
                    {
                        KelpLayout layout = BuildBackdropStrand(layer, index, slot, view);
                        EndMesh(mesh, layout ?? mesh.Layout ?? EmptyLayout);
                    }
                    finally
                    {
                        _flat = false;
                        _glowScale = 1f;
                        _bloomSink = _blooms;
                        _backBloomsDiscard.Clear();
                    }
                }
                mesh.UsedFrame = _frame;
                if (mesh.ColorQuads > 0)
                    meshes.Add(mesh);
            }
        }

        // Рощи и поляны: плавный шум по местам слоя
        private static bool OnClearing(in BackdropLayer layer, int slot)
        {
            float at = slot / GroveStep;
            int cell = (int)MathF.Floor(at);
            return MathHelper.SmoothStep(KelpLayout.Hash01(cell, layer.Seed + 5), KelpLayout.Hash01(cell + 1, layer.Seed + 5), at - cell) < layer.Clearing;
        }

        // Пустой облик для мест слоя, где стебля в кадре нет: меш пустой, но помечен построенным
        private static readonly KelpLayout EmptyLayout = new() { Leaves = Array.Empty<KelpLeaf>(), Fruits = Array.Empty<KelpFruit>() };

        // Стебель слоя в пространстве слоя. null — в кадре его нет
        private static KelpLayout BuildBackdropStrand(in BackdropLayer layer, int layerIndex, int slot, Rectangle view)
        {
            float x = slot * layer.Spacing + (KelpLayout.Hash01(slot, layer.Seed + 1) - 0.5f) * layer.Spacing * 0.6f;

            // Комель за гребнем гряды, верхушка на своей высоте: часть стеблей уходит за верх кадра
            float root = layer.RidgeAt * Main.screenHeight + RootBelowRidge;
            float top = MathHelper.Lerp(-0.35f, 0.62f, KelpLayout.Hash01(slot, layer.Seed + 2)) * Main.screenHeight;
            int segments = Math.Min((int)((root - top) / SegmentLength), BackdropMaxSegments);
            if (top > view.Bottom || root < view.Top)
                return null;

            long key = long.MinValue | ((long)layerIndex << 40) | (uint)slot;
            if (!_backdropStrands.TryGetValue(key, out Strand strand) || strand.Height != segments)
            {
                strand = new Strand { X = slot, BaseY = layerIndex };
                strand.ResetToRest(segments);
                _backdropStrands[key] = strand;
                _layouts.Remove(key);
            }

            // Цепь от комля к верхушке; качание медленное и общее для слоя
            float phase = KelpLayout.Hash01(slot, layer.Seed + 3) * MathF.Tau;
            float shownX = _origin.X + _layerShift[layerIndex].X * Pixel + x;
            float lean = 0.012f * MathF.Sin(_time * 0.2f + phase) + WakeLean * ForestGiants.WakeAt(shownX);
            Vector2[] points = strand.Points;
            points[0] = new Vector2(x, root);
            for (int k = 0; k < segments; k++)
            {
                float angle = lean + 0.025f * MathF.Sin(_time * 0.45f + phase + k * 0.11f);
                strand.Angle[k] = angle;
                points[k + 1] = points[k] + new Vector2(MathF.Sin(angle), -MathF.Cos(angle)) * SegmentLength;
            }

            int species = KelpLayout.Hash01(slot, layer.Seed + 4) < 0.8f ? 0 : 1;
            if (!_layouts.TryGetValue(key, out KelpLayout layout))
            {
                layout = KelpLayout.Build(slot * 7919 + layer.Seed, layer.Seed, segments, species,
                    KelpLayout.PlanBack);
                _layouts[key] = layout;
            }
            layout.LastUsed = _frame;
            BuildStrand(strand, layout, view);
            return layout;
        }

        // Дальний лес ложится поверх стен (на их месте) и под блоки
        private static void DrawBackdropBehindWalls(On_Main.orig_DoDraw_WallsAndBlacks orig, Main self)
        {
            orig(self);
            if (!_hasBackdrop || _backTarget == null)
                return;

            SpriteBatch sb = Main.spriteBatch;
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
            sb.Draw(_backTarget, _origin - Main.screenPosition, null, Color.White, 0f, Vector2.Zero, Pixel,
                SpriteEffects.None, 0f);
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
        }
    }
}
