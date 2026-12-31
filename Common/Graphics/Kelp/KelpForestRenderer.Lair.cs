using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using SoADev.Common.Systems.BlackForest;

namespace SoADev.Common.Graphics.Kelp
{
    // Задник логова змея: вместо леса зал пещеры. В глубине светлеет вода, перед ней слой за слоем столбы, арки с остовом
    // и тёмная рама — каждый на своём параллаксе; змей лежит перед ними. От леса пещеру отделяет каменная арка
    // с зубьями у свода и дна (KelpForestRenderer.Rock). Лист LairBackdrop.png — ~/.cache/soa-art/black_forest/lair.py, слои сверху вниз
    public sealed partial class KelpForestRenderer
    {
        private const string LairRockPath = "SoADev/Assets/Textures/Ambience/LairBackdrop";
        private readonly record struct LairLayer(float Parallax, float ParallaxY);
        private static readonly LairLayer[] LairLayers = { new(0.10f, 0.12f), new(0.26f, 0.26f), new(0.46f, 0.42f), new(0.68f, 0.60f) };
        private const float LairSheetEdge = 1.5f;          // крайние строки слоя: дальше них выборка не идёт
        private const int LairMiddleReach = 4;             // срезов логова в каждую сторону: по ним сглажена его середина
        private const float LairShade = 1.15f;

        private const float LairNichePx = 10f * 16f;       // ниши в полу и своде логова — тоже пещера
        private const float LairWaves = 0.6f, LairWave = 12f;        // край у зева: размах и длина волн, тайлы
        private const float LairEdgeWaves = 0.4f;          // и насколько его двигают складки самой скалы
        private const float LairFoot = 3.5f;               // у дна край расходится в лес, тайлы
        private const float LairRimThin = 1.4f, LairRimThick = 6.5f;     // вал: посередине зева и у свода с дном
        private const float LairRimBlend = 4f;             // зубья растут из вала без щели, тайлы
        private const float LairTeethReach = 18f;          // вглубь логова зубья мельчают и сходят на нет
        private const float LairRoofTeeth = 1.3f, LairFloorTeeth = 0.6f;    // снизу они короче, чем сверху
        private const float LairTeethGap = 7f, LairTeethRoom = 4f;    // в проходе такой высоты зубьев нет, и настолько выше — они в полный рост
        private const int LairRoofSeed = 1009, LairFloorSeed = 1013;
        private const float LairRimShadow = 0.5f, LairRimShadowTiles = 6f;    // вал затеняет пещеру за собой

        private static Asset<Texture2D> _lairRock;
        private static float[] _lairMiddle = Array.Empty<float>();    // середина логова у каждой вершины, точки

        // Клетки, куда из логова можно доплыть: лес по ту сторону свода — уже не пещера
        private const int LairMargin = (int)(LairNichePx / 16f) + 2;
        private static Rectangle _lairArea;
        private static bool[] _lairWater = Array.Empty<bool>();
        private static readonly Queue<Point> _lairQueue = new();

        // Тайлов внутрь логова от его волнистого края; меньше нуля — снаружи
        private static float LairInset(float tileX, float tileY)
        {
            float inset = BlackForestSystem.LairInset(new Vector2(tileX, tileY) * 16f, LairNichePx) / 16f;
            // Далеко от края его форма ничего не решает
            if (Math.Abs(inset) > LairFoot + LairWaves + 1f)
                return inset;
            float foot = Math.Max(MouthAt(tileX, tileY), 0f);
            return inset + LairFoot * foot * foot + (RockNoise(tileX, tileY, LairWave, 981) - 0.5f) * 2f * LairWaves;
        }

        // Место между сводом зева (-1) и дном (1)
        private static float MouthAt(float tileX, float tileY)
        {
            BlackForestSystem.LairSpan(tileX * 16f, out float roof, out float floor);
            return Math.Clamp((tileY * 32f - roof - floor) / Math.Max(floor - roof, 16f), -1f, 1f);
        }

        private static void FloodLair(Rectangle view)
        {
            _lairArea = view;
            _lairArea.Inflate(LairMargin, LairMargin);
            int size = _lairArea.Width * _lairArea.Height;
            if (_lairWater.Length < size)
                _lairWater = new bool[size];
            Array.Clear(_lairWater, 0, size);
            _lairNear = BlackForestSystem.LairNearness(view.Center.X, view.Width) > 0f;
            if (!_lairNear)
                return;

            for (int y = _lairArea.Top; y < _lairArea.Bottom; y++)
            {
                for (int x = _lairArea.Left; x < _lairArea.Right; x++)
                {
                    if (BlackForestSystem.LairInset(new Vector2(x + 0.5f, y + 0.5f) * 16f, 0f) > 0f)
                        VisitLair(x, y);
                }
            }
            while (_lairQueue.TryDequeue(out Point at))
            {
                VisitLair(at.X - 1, at.Y);
                VisitLair(at.X + 1, at.Y);
                VisitLair(at.X, at.Y - 1);
                VisitLair(at.X, at.Y + 1);
            }
        }

        private static void VisitLair(int x, int y)
        {
            if (!_lairArea.Contains(x, y) || InLairWater(x, y) || IsRock(x, y) || LairInset(x + 0.5f, y + 0.5f) < -LairEdgeWaves - 1f)
                return;
            _lairWater[(y - _lairArea.Y) * _lairArea.Width + x - _lairArea.X] = true;
            _lairQueue.Enqueue(new Point(x, y));
        }

        private static bool InLairWater(int x, int y) => _lairWater[(y - _lairArea.Y) * _lairArea.Width + x - _lairArea.X];

        // Отступ от края и толщина вала по углам клеток. Логова рядом нет — отступ у всех меньше нуля
        private static float[] _inset = Array.Empty<float>(), _rim = Array.Empty<float>();
        private static bool _lairNear;

        private static void MeasureInset()
        {
            int stride = _rockArea.Width + 1, corners = stride * (_rockArea.Height + 1);
            if (_inset.Length < corners)
            {
                _inset = new float[corners];
                _rim = new float[corners];
            }
            if (!_lairNear)
            {
                Array.Fill(_inset, float.MinValue, 0, corners);
                return;
            }
            for (int i = 0; i < corners; i++)
            {
                int tileX = _rockArea.X + i % stride, tileY = _rockArea.Y + i / stride;
                _inset[i] = LairInset(tileX, tileY);
                _rim[i] = _inset[i] > -LairEdgeWaves - 1f ? LairRimAt(tileX, tileY, _inset[i]) : LairRimThin;
            }
        }

        private static float LairRimAt(int tileX, int tileY, float inset)
        {
            float rim = MathHelper.Lerp(LairRimThin, LairRimThick, MathF.Pow(Math.Abs(MouthAt(tileX, tileY)), 3f));
            float deep = inset / LairTeethReach, reach = 1f - deep * deep;
            if (reach <= 0f)
                return rim;
            float roof = GroundAt(tileX, tileY, -1), floor = GroundAt(tileX, tileY, 1);
            reach *= Math.Clamp((roof + floor - LairTeethGap) / LairTeethRoom, 0f, 1f);
            float teeth = inset + Math.Max(InTooth(tileX + 0.5f, roof, reach * LairRoofTeeth, LairRoofSeed),
                InTooth(tileX + 0.5f, floor, reach * LairFloorTeeth, LairFloorSeed));
            float blend = Math.Max(LairRimBlend - Math.Abs(rim - teeth), 0f);
            return Math.Max(rim, teeth) + blend * blend / (LairRimBlend * 4f);
        }

        // Тайлов от угла клетки до породы над ним или под ним, в среднем по трём столбцам: уступы свода зуб не ломают
        private static float GroundAt(int tileX, int tileY, int step)
        {
            int sum = 0;
            for (int x = tileX - 1; x <= tileX + 1; x++)
            {
                int y = step < 0 ? tileY - 1 : tileY, far = 0;
                while (far <= ToothMax * LairRoofTeeth && !IsRock(x, y + far * step))
                    far++;
                sum += far;
            }
            return sum / 3f;
        }

        private static float LairToneAt(float behindRim)
            => LairShade * MathHelper.SmoothStep(LairRimShadow, 1f, Math.Clamp(behindRim / LairRimShadowTiles, 0f, 1f));

        // Слои идут вслед за уклоном логова
        private static void MeasureLairMiddle()
        {
            if (_lairMiddle.Length < _lairMesh.Count * 4)
                _lairMiddle = new float[_lairMesh.Vertices.Length];
            if (_lairMesh.Count == 0)
                return;
            Span<float> columns = stackalloc float[_rockArea.Width + 2];
            for (int x = 0; x < columns.Length; x++)
                columns[x] = LairMiddle((_rockArea.X + x) * 16f) / Pixel;
            for (int i = 0; i < _lairMesh.Count * 4; i++)
            {
                RockPiece piece = _lairMesh.Pieces[i / 4];
                int x = piece.X + (i % 4 is 1 or 2 ? piece.Width : 0), column = x / CellTexels;
                _lairMiddle[i] = MathHelper.Lerp(columns[column], columns[column + 1], x % CellTexels / (float)CellTexels);
            }
        }

        // Сглажена: на уступах дна рисунок не ломается
        private static float LairMiddle(float worldX)
        {
            float sum = 0f;
            for (int i = -LairMiddleReach; i <= LairMiddleReach; i++)
            {
                BlackForestSystem.LairSpan(worldX + i * BlackForestSystem.ProfileStep * 16f, out float roof, out float floor);
                sum += (roof + floor) / 2f;
            }
            return sum / (LairMiddleReach * 2 + 1);
        }

        // Слои пещеры от дальнего к ближнему. Лист замкнут по ширине, а по высоте выше и ниже слоя тянется его крайняя строка:
        // там сплошной камень. Выборка едет вместе с камерой, поэтому ставится каждый кадр
        private static void DrawLairRock(GraphicsDevice device)
        {
            if (_lairMesh.Count == 0)
                return;
            Texture2D sheet = _lairRock.Value;
            float height = sheet.Height / (float)LairLayers.Length;
            Vector2 camera = Main.screenPosition + Main.ScreenSize.ToVector2() / 2f;
            Vector2 start = _origin / Pixel;
            float above = camera.Y - LairMiddle(camera.X);
            VertexPositionColorTexture[] vertices = _lairMesh.Vertices;
            for (int layer = 0; layer < LairLayers.Length; layer++)
            {
                // Слой отстаёт от камеры и вбок, и по высоте. Куски скалы стоят в мире, а рисунок на них — по точкам экрана
                float left = SnapX(camera.X * (1f - LairLayers[layer].Parallax) / Pixel - start.X) + start.X;
                float middle = above * (1f - LairLayers[layer].ParallaxY) / Pixel - height * (layer + 0.5f);
                float top = layer * height + LairSheetEdge, bottom = (layer + 1) * height - LairSheetEdge;
                for (int i = 0; i < _lairMesh.Count * 4; i++)
                {
                    Vector3 at = vertices[i].Position;
                    float row = Math.Clamp(at.Y - SnapY(_lairMiddle[i] + middle - start.Y) - start.Y, top, bottom);
                    vertices[i].TextureCoordinate = new Vector2((at.X - left) / sheet.Width, row / sheet.Height);
                }
                ApplyEffect(device, sheet, BlendState.AlphaBlend, -start);
                DrawWrapped(device, _lairMesh);
            }
        }
    }
}
