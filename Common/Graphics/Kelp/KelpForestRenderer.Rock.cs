using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;

namespace SoADev.Common.Graphics.Kelp
{
    // Скала дальнего леса с чётким краем: позади настилов (где она есть — KelpForestRenderer.Slabs) и валом вокруг логова
    // (KelpForestRenderer.Lair). Рисунок ForestRock.png прибит к миру, край режется по точкам плавной волной: карта
    // ForestRock_Edge.png хранит высоту складок, и там, где скала выпукла, край выдаётся вперёд.
    // Оба листа рисует ~/.cache/soa-art/black_forest/rock.py
    public sealed partial class KelpForestRenderer
    {
        private const string RockPath = "SoADev/Assets/Textures/Ambience/ForestRock";
        private const int CellTexels = 16 / Pixel;

        private const int RockInterval = 45;               // тиков между обходами тайлов, пока камера в той же сетке
        private const float RockEdgeWaves = 0.28f;         // насколько складки рисунка двигают край, тайлы
        private const float RockSure = 0.6f;               // тайлов от края, за которыми нет и контура

        private const float RockShade = 1.08f;
        private const float RockUnderSlab = 0.42f, RockUnderSlabTiles = 7f;    // тень настила на скале под ним
        private const float RockRimShade = 0.80f, RockRimTiles = 2f;    // к краю скала темнее: выпуклая
        private const float RockShadow = 0.42f;            // тень скалы на лесу позади
        // Тёмный контур вдоль края: ширина полос в точках и их яркость
        private const float RimLineWidth = 2.1f, RimBandWidth = 4.6f;
        private const float RimLineShade = 0.10f, RimBandShade = 0.48f;
        private static readonly Vector2[] RockShadowShifts = { new(2f, 3f), new(5f, 7f) };

        private enum RockKind : byte
        {
            None,
            Rock,
            RimLine,                                       // самый край скалы
            RimBand,                                       // и полутень вдоль него
            Lair,
        }

        // Куски скалы в точках сетки: клетка целиком или ряд точек у края
        private struct RockPiece
        {
            public short X, Y, Width, Height;
            public float Shade;
        }

        private sealed class RockMesh
        {
            public RockPiece[] Pieces = new RockPiece[1 << 11];
            public VertexPositionColorTexture[] Vertices = new VertexPositionColorTexture[1 << 13];
            public int Count;

            public void Add(int x, int y, int width, int height, float shade)
            {
                if (Count == Pieces.Length)
                {
                    Array.Resize(ref Pieces, Count * 2);
                    Array.Resize(ref Vertices, Count * 8);
                }
                Pieces[Count++] = new RockPiece { X = (short)x, Y = (short)y, Width = (short)width, Height = (short)height, Shade = shade };
            }

            // Ряд точек под таким же рядом той же клетки: кусок просто становится выше. from — первый кусок клетки
            public void AddRow(int x, int y, int width, float shade, int from)
            {
                for (int i = Count - 1; i >= from; i--)
                {
                    ref RockPiece piece = ref Pieces[i];
                    if (piece.X != x || piece.Width != width || piece.Y + piece.Height != y || piece.Shade != shade)
                        continue;
                    piece.Height++;
                    return;
                }
                Add(x, y, width, 1, shade);
            }
        }

        private static Asset<Texture2D> _rock, _rockEdge;
        private static float[] _edgeWaves;                 // высота складок от -1 до 1
        private static Vector2[] _edgeSlopes;              // и её наклон, на точку
        private static int _edgeSize;
        private static readonly RockMesh _rockMesh = new(), _lairMesh = new();
        private static float[] _rockTone = Array.Empty<float>(), _lairTone = Array.Empty<float>();    // яркость по углам клеток
        private static Rectangle _rockArea;
        private static uint _rockTick, _rockLitTick;

        private static void ForgetRock() => _rockArea = Rectangle.Empty;

        // Сетка та же, что у клеток задника; форма меняется вместе с тайлами, свет — вместе с клетками
        private static void RefreshRock()
        {
            bool stale = _rockArea != _cellArea || Main.GameUpdateCount - _rockTick >= RockInterval;
            if (stale)
            {
                _rockArea = _cellArea;
                _rockTick = Main.GameUpdateCount;
                LoadEdge();
                MeasureSlabs(_rockArea);
                FloodLair(_rockArea);
                MeasureInset();
                CutRock();
                MeasureLairMiddle();
                MeasureTones();
            }
            if (!stale && _rockLitTick == _cellTick)
                return;
            _rockLitTick = _cellTick;
            LightRock(_rockMesh, _rockTone);
            LightRock(_lairMesh, _lairTone);
        }

        private static void LoadEdge()
        {
            if (_edgeWaves != null)
                return;
            Texture2D map = _rockEdge.Value;
            var texels = new Color[map.Width * map.Height];
            map.GetData(texels);
            _edgeSize = map.Width;
            _edgeWaves = Array.ConvertAll(texels, t => t.R / 127.5f - 1f);
            _edgeSlopes = new Vector2[texels.Length];
            for (int i = 0; i < texels.Length; i++)
            {
                int x = i % _edgeSize, y = i / _edgeSize;
                float At(int dx, int dy) => _edgeWaves[(y + dy + _edgeSize) % _edgeSize * _edgeSize + (x + dx + _edgeSize) % _edgeSize];
                _edgeSlopes[i] = new Vector2(At(1, 0) - At(-1, 0), At(0, 1) - At(0, -1)) / 2f;
            }
        }

        #region Форма

        private static void CutRock()
        {
            _rockMesh.Count = _lairMesh.Count = 0;
            int columns = _rockArea.Width, rows = _rockArea.Height;
            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < columns; x++)
                {
                    if (_cellCover[y * columns + x] <= 0f || IsRock(_rockArea.X + x, _rockArea.Y + y))
                        continue;
                    if (!WholeCell(x, y, out RockKind kind))
                        CutCell(x, y);
                    else if (kind != RockKind.None)
                        MeshOf(kind).Add(x * CellTexels, y * CellTexels, CellTexels, CellTexels, 1f);
                }
            }
        }

        // Клетка далеко от края вся одинаковая
        private static bool WholeCell(int x, int y, out RockKind kind)
        {
            float low = float.MaxValue, high = OpenWater;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    float inside = MassAt(_rockArea.X + x + dx, _rockArea.Y + y + dy);
                    low = Math.Min(low, inside);
                    high = Math.Max(high, inside);
                    _cellMass[(dy + 1) * 3 + dx + 1] = inside;
                }
            }

            kind = RockKind.None;
            if (InLairWater(_rockArea.X + x, _rockArea.Y + y))
            {
                int corner = y * (_rockArea.Width + 1) + x, below = corner + _rockArea.Width + 1;
                float behind = Math.Min(Math.Min(_inset[corner] - _rim[corner], _inset[corner + 1] - _rim[corner + 1]),
                    Math.Min(_inset[below] - _rim[below], _inset[below + 1] - _rim[below + 1]));
                float inside = Math.Max(Math.Max(_inset[corner], _inset[corner + 1]), Math.Max(_inset[below], _inset[below + 1]));
                if (behind > LairEdgeWaves)
                    kind = RockKind.Lair;
                if (inside > -LairEdgeWaves)
                    return kind == RockKind.Lair;
            }
            if (low > RockEdgeWaves + RockSure)
                kind = RockKind.Rock;
            return kind == RockKind.Rock || high < -RockEdgeWaves;
        }

        private static readonly float[] _cellMass = new float[9];    // отступ от края скалы в клетке и вокруг неё

        // Отступ от края скалы меняется плавно между серединами клеток, отступ от края логова — между углами
        private static void CutCell(int x, int y)
        {
            int left = _rockArea.X * CellTexels, top = _rockArea.Y * CellTexels, firstRock = _rockMesh.Count, firstLair = _lairMesh.Count;
            bool lair = InLairWater(_rockArea.X + x, _rockArea.Y + y);
            for (int row = 0; row < CellTexels; row++)
            {
                int from = 0, edgeRow = (top + y * CellTexels + row) % _edgeSize * _edgeSize;
                float down = (row + 0.5f) / CellTexels;
                RockKind run = RockKind.None;
                for (int column = 0; column <= CellTexels; column++)
                {
                    RockKind here = RockKind.None;
                    if (column < CellTexels)
                    {
                        int edge = edgeRow + (left + x * CellTexels + column) % _edgeSize;
                        here = KindAt(x, y, (column + 0.5f) / CellTexels, down, edge, lair);
                    }
                    if (here == run && column < CellTexels)
                        continue;
                    if (run != RockKind.None)
                        MeshOf(run).AddRow(x * CellTexels + from, y * CellTexels + row, column - from, ShadeOf(run), run == RockKind.Lair ? firstLair : firstRock);
                    from = column;
                    run = here;
                }
            }
        }

        private static RockKind KindAt(int x, int y, float right, float down, int edge, bool lair)
        {
            if (lair)
            {
                Vector3 inset = AtCorners(_inset, y * (_rockArea.Width + 1) + x, _rockArea.Width + 1, right, down);
                float outer = AboveEdge(inset, edge, LairEdgeWaves, out float fromForest);
                if (outer > 0f)
                {
                    Vector3 rim = AtCorners(_rim, y * (_rockArea.Width + 1) + x, _rockArea.Width + 1, right, down);
                    if (AboveEdge(rim - inset, edge, -LairEdgeWaves, out float fromLair) <= 0f)
                        return RockKind.Lair;
                    return RimAt(Math.Min(fromForest, fromLair));
                }
            }
            int column = right < 0.5f ? 0 : 1, row = down < 0.5f ? 0 : 1;
            Vector3 inside = AtCorners(_cellMass, row * 3 + column, 3, right + 0.5f - column, down + 0.5f - row);
            return AboveEdge(inside, edge, RockEdgeWaves, out float depth) > 0f ? RimAt(depth) : RockKind.None;
        }

        private static RockKind RimAt(float depth) => depth < RimLineWidth ? RockKind.RimLine : depth < RimBandWidth ? RockKind.RimBand : RockKind.Rock;

        // На сколько величина с её наклоном (Y, Z — на тайл) выше края с учётом складок; depth — сколько до него точек
        private static float AboveEdge(Vector3 value, int edge, float waves, out float depth)
        {
            float above = value.X + _edgeWaves[edge] * waves;
            Vector2 slope = new Vector2(value.Y, value.Z) / CellTexels + _edgeSlopes[edge] * waves;
            depth = above / Math.Max(slope.Length(), 0.001f);
            return above;
        }

        // Значение между углами клетки и его наклон по обеим осям
        private static Vector3 AtCorners(float[] corners, int at, int stride, float right, float down)
        {
            float a = corners[at], b = corners[at + 1], c = corners[at + stride], d = corners[at + stride + 1];
            float top = MathHelper.Lerp(a, b, right), bottom = MathHelper.Lerp(c, d, right);
            return new Vector3(MathHelper.Lerp(top, bottom, down), MathHelper.Lerp(b - a, d - c, down), bottom - top);
        }

        private static RockMesh MeshOf(RockKind kind) => kind == RockKind.Lair ? _lairMesh : _rockMesh;

        private static float ShadeOf(RockKind kind) => kind switch
        {
            RockKind.RimLine => RimLineShade,
            RockKind.RimBand => RimBandShade,
            _ => 1f,
        };

        private static float RockInsideAt(float x, float y)
        {
            int left = (int)MathF.Floor(x - 0.5f), top = (int)MathF.Floor(y - 0.5f);
            float right = x - 0.5f - left, down = y - 0.5f - top;
            return MathHelper.Lerp(MathHelper.Lerp(MassAt(left, top), MassAt(left + 1, top), right),
                MathHelper.Lerp(MassAt(left, top + 1), MassAt(left + 1, top + 1), right), down);
        }

        private static float MassAt(int tileX, int tileY)
        {
            int x = tileX - _slabArea.X, y = tileY - _slabArea.Y;
            if (x < 0 || y < 0 || x >= _slabArea.Width || y >= _slabArea.Height)
                return OpenWater;
            return _mass[x * _slabArea.Height + y];
        }

        // Плавный шум мира от 0 до 1: wave — тайлов на волну
        private static float RockNoise(float x, float y, float wave, int seed)
        {
            x /= wave;
            y /= wave;
            int left = (int)MathF.Floor(x), top = (int)MathF.Floor(y);
            float Corner(int dx, int dy) => KelpLayout.Hash01(left + dx + (top + dy) * 7919, seed);
            return MathHelper.Lerp(MathHelper.SmoothStep(Corner(0, 0), Corner(1, 0), x - left),
                MathHelper.SmoothStep(Corner(0, 1), Corner(1, 1), x - left), MathHelper.SmoothStep(0f, 1f, y - top));
        }

        #endregion

        #region Свет

        private static void MeasureTones()
        {
            int stride = _rockArea.Width + 1, corners = stride * (_rockArea.Height + 1);
            if (_rockTone.Length < corners)
            {
                _rockTone = new float[corners];
                _lairTone = new float[corners];
            }
            for (int y = 0; y <= _rockArea.Height; y++)
            {
                for (int x = 0; x < stride; x++)
                {
                    int tileX = _rockArea.X + x, tileY = _rockArea.Y + y;
                    float inset = _inset[y * stride + x];
                    float slab = 1f, share;
                    if (inset > 0f)
                    {
                        float rim = _rim[y * stride + x];
                        share = MathF.Min(inset, rim - inset) / RockRimTiles;
                        _lairTone[y * stride + x] = LairToneAt(inset - rim);
                    }
                    else
                    {
                        float inside = RockInsideAt(tileX, tileY);
                        share = inside / RockRimTiles;
                        if (inside > -1f)
                            slab = MathHelper.Lerp(RockUnderSlab, 1f, Math.Min(DropAt(tileX, tileY) / RockUnderSlabTiles, 1f));
                        _lairTone[y * stride + x] = LairToneAt(0f);
                    }
                    _rockTone[y * stride + x] = RockShade * slab * MathHelper.SmoothStep(RockRimShade, 1f, Math.Clamp(share, 0f, 1f));
                }
            }
        }

        // Глубина под настилом у угла клетки; там, где скала вышла за свои клетки, тени настила нет
        private static float DropAt(int tileX, int tileY)
        {
            float drop = RockUnderSlabTiles;
            for (int x = tileX - 1 - _slabArea.X; x <= tileX - _slabArea.X; x++)
            {
                for (int y = tileY - 1 - _slabArea.Y; y <= tileY - _slabArea.Y; y++)
                {
                    float here = _massDrop[x * _slabArea.Height + y];
                    if (here >= 0f)
                        drop = Math.Min(drop, here);
                }
            }
            return drop;
        }

        private static void LightRock(RockMesh mesh, float[] tones)
        {
            var origin = new Vector2(_rockArea.X, _rockArea.Y) * CellTexels;
            // Рисунок замкнут, поэтому отсчёт от целого листа: так координаты малы и точны
            var sheet = new Vector2(origin.X % _rock.Width(), origin.Y % _rock.Height());
            var size = new Vector2(_rock.Width(), _rock.Height());
            for (int i = 0; i < mesh.Count; i++)
            {
                RockPiece piece = mesh.Pieces[i];
                for (int corner = 0; corner < 4; corner++)
                {
                    int x = piece.X + (corner is 1 or 2 ? piece.Width : 0), y = piece.Y + (corner >= 2 ? piece.Height : 0);
                    var at = new Vector2(x, y);
                    mesh.Vertices[i * 4 + corner] = new VertexPositionColorTexture(new Vector3(origin + at, 0f), RockLight(x, y, tones, piece.Shade), (sheet + at) / size);
                }
            }
        }

        // Свет и яркость в точке сетки — между углами её клетки
        private static Color RockLight(int x, int y, float[] tones, float shade)
        {
            int stride = _rockArea.Width + 1, column = x / CellTexels, row = y / CellTexels;
            float right = x % CellTexels / (float)CellTexels, down = y % CellTexels / (float)CellTexels;
            Vector3 light = Vector3.Zero;
            for (int corner = 0; corner < 4; corner++)
            {
                int dx = corner & 1, dy = corner >> 1;
                float share = (dx == 0 ? 1f - right : right) * (dy == 0 ? 1f - down : down);
                if (share > 0f)
                    light += _cornerLight[(row + dy) * stride + column + dx] * (tones[(row + dy) * stride + column + dx] * share);
            }
            return new Color(Vector3.Min(light * shade, Vector3.One));
        }

        #endregion

        // Скала стоит ближе дальнего леса и логова: сперва её тень на них, затем она сама
        private static void DrawRock(GraphicsDevice device)
        {
            if (_rockMesh.Count == 0)
                return;
            Vector2 shift = -_origin / Pixel;
            foreach (Vector2 shadow in RockShadowShifts)
            {
                ApplyEffect(device, _rock.Value, BlendState.AlphaBlend, shift + shadow);
                _effect.DiffuseColor = Vector3.Zero;
                _effect.Alpha = RockShadow;
                _effect.CurrentTechnique.Passes[0].Apply();
                _effect.DiffuseColor = Vector3.One;
                _effect.Alpha = 1f;
                DrawWrapped(device, _rockMesh);
            }
            ApplyEffect(device, _rock.Value, BlendState.AlphaBlend, shift);
            DrawWrapped(device, _rockMesh);
        }

        private static void DrawWrapped(GraphicsDevice device, RockMesh mesh)
        {
            device.SamplerStates[0] = SamplerState.PointWrap;
            DrawVertices(device, mesh.Vertices, mesh.Count);
        }
    }
}
