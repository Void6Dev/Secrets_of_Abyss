using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Тело чудовища: объёмная сетка, каждый кадр заново. Осевая линия идёт по следу головы, по ней бежит
    // волна; вокруг неё — кожа (развёртка DeepBeastSkin.png), к ней крепятся гребень на лучах, хвостовой
    // плавник, три пары ласт, огни в боковой линии, рачки, усы и обломки гарпунов в спине. Всё — в трёх
    // измерениях и только потом на экран, поэтому на повороте видно то спину, то брюхо, ласты раскрываются,
    // а хвост оказывается далеко позади. Кожу и палитру рисует генератор вне репозитория, палитру
    // (DeepBeastPalette.png: тон — столбец, материал — строка) можно править руками.
    public sealed partial class DeepBeast
    {
        private const int Rings = 120;                  // сечений тела
        private const int HalfSides = 8;                // граней на каждую сторону тела
        private const float RingStep = BodyLength / Rings;
        private const float WaveSpeed = 0.040f;         // волна тела на ходу поиска: ~2.6 с
        private const float WaveLength = 1080f;
        private const float WaveTail = 88f;             // размах у хвоста, px; у головы — ноль

        // Вид детали и её материал — строка палитры: DeepBeastMesh.fx
        private const float KindSkin = 0f, KindRod = 1f, KindWeb = 2f, KindPaddle = 3f, KindKnob = 4f;
        private const float Skin = 0f, Bone = 2f, Membrane = 3f, Wood = 4f, Shell = 5f, Wound = 6f;

        // Гребень: луч каждые столько px тела, поперёк перепонки столько клеток
        private const float RayFrom = 150f, RaySpacing = 64f;
        private const int RayJoints = 5, WebAcross = 4, WebAlong = 4;
        private const float TailFinFrom = 0.80f;

        private struct MeshVertex : IVertexType
        {
            public Vector3 Position;        // px цели и глубина 0..1
            public Vector3 Normal;
            public Vector3 Tangent;
            public Vector4 A;
            public Vector4 B;
            public float Front;

            public static readonly VertexDeclaration Declaration = new(
                new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
                new VertexElement(12, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),
                new VertexElement(24, VertexElementFormat.Vector3, VertexElementUsage.Tangent, 0),
                new VertexElement(36, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 0),
                new VertexElement(52, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 1),
                new VertexElement(68, VertexElementFormat.Single, VertexElementUsage.TextureCoordinate, 2));

            readonly VertexDeclaration IVertexType.VertexDeclaration => Declaration;
        }

        private const float LimbReach = 380f;           // дальше этого от оси тела не торчит ничего
        private static int _viewWidth, _viewHeight;     // кадр в пикселях цели

        private static MeshVertex[] _vertices = new MeshVertex[8192];
        private static int _vertexCount;
        private static short[] _indices = new short[32768];
        private static int _indexCount;
        private static int _solidVertices, _solidIndices;   // дальше в списках — огни: они рисуются вторым проходом

        private static readonly Vector3[] _ring = new Vector3[Rings + 1];       // осевая линия
        private static readonly Vector3[] _forward = new Vector3[Rings + 1];    // к голове
        private static readonly Vector3[] _up = new Vector3[Rings + 1];         // к спине
        private static readonly Vector3[] _side = new Vector3[Rings + 1];

        private static readonly Vector3[] _raw = new Vector3[Rings + 1];
        private static readonly Vector3[] _sway = new Vector3[Rings + 1];       // она же, но на перевороте спины сходит на нет: волна там не рвётся

        private static readonly Vector3[] _rayA = new Vector3[RayJoints], _rayB = new Vector3[RayJoints];

        private static void BuildMesh()
        {
            if (_girths[0] == 0f)
                MeasureBody();
            _vertexCount = 0;
            _indexCount = 0;
            _nearest = float.MaxValue;
            _limbDepth = null;
            BuildSpine();
            BuildSkin();
            BuildCrest();
            Flippers(20, 330f, 142f, 0f);
            Flippers(40, 262f, 112f, 1.0f);
            Flippers(58, 190f, 80f, 2.0f);
            BuildNape();
            BuildKnobs();
            BuildHarpoons();
            _solidVertices = _vertexCount;
            _solidIndices = _indexCount;
            BuildLights();
        }

        #region Тело

        // Толщина вдоль тела: шея, грудь, долгий хвост плетью
        private static float Girth(float t)
        {
            float neck = MathHelper.SmoothStep(0.60f, 1f, MathHelper.Clamp((t - 0.015f) / 0.17f, 0f, 1f));
            float tail = 1f - MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((t - 0.24f) / 0.80f, 0f, 1f));
            float lumps = 1f + 0.035f * MathF.Sin(t * 61f) + 0.02f * MathF.Sin(t * 143f + 1f);
            return BodyRadius * Math.Max(neck * (0.08f + 0.92f * tail), 0.05f) * lumps;
        }

        // Бока сжаты: у груди чуть, к хвосту — почти весло
        private static float Flatness(float t) => MathHelper.Lerp(0.90f, 0.46f, MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((t - 0.35f) / 0.5f, 0f, 1f)));

        // Толщина у сечений и повороты граней не меняются — считаны один раз
        private static readonly float[] _girths = new float[Rings + 1];
        private static readonly (float Sin, float Cos)[] _turns = new (float, float)[HalfSides + 1];

        private static void MeasureBody()
        {
            for (int i = 0; i <= Rings; i++)
                _girths[i] = Girth(i / (float)Rings);
            for (int k = 0; k <= HalfSides; k++)
                _turns[k] = MathF.SinCos(k * MathHelper.Pi / HalfSides);
        }

        private static float Hash(int n)
        {
            float s = MathF.Sin(n * 127.1f + 11.7f) * 43758.547f;
            return s - MathF.Floor(s);
        }

        private static Vector3 SafeUnit(Vector3 v, Vector3 fallback)
        {
            float length = v.Length();
            return length > 1e-4f ? v / length : fallback;
        }

        private static void BuildSpine()
        {
            for (int i = 0; i <= Rings; i++)
            {
                _ring[i] = PathPoint(_traveled - i * RingStep);
                _forward[i] = SafeUnit(PathPoint(_traveled - i * RingStep + 40f) - PathPoint(_traveled - i * RingStep - 40f), Vector3.UnitX);
            }
            Frames();
            for (int i = 0; i <= Rings; i++)
            {
                // Волна бежит от головы к хвосту и растёт: вверх-вниз и, с отставанием, вбок
                float wave = WaveTail * MathF.Pow(i / (float)Rings, 1.2f);
                float phase = i * RingStep / WaveLength * MathHelper.TwoPi - _wave;
                _ring[i] += _sway[i] * (MathF.Sin(phase) * wave) + Vector3.Cross(_forward[i], _sway[i]) * (MathF.Sin(phase - 1.1f) * wave * 0.8f);
            }
            for (int i = 0; i <= Rings; i++)
                _forward[i] = SafeUnit(_ring[Math.Max(i - 1, 0)] - _ring[Math.Min(i + 1, Rings)], Vector3.UnitX);
            Frames();
        }

        // Куда смотрит спина: к поверхности и чуть к зрителю. На отвесном участке пути она успела бы перевернуться
        // за одно сечение, и тело там переламывалось, — поэтому поворот расходится на соседей
        private static void Frames()
        {
            const int Spread = 7;
            Vector3 sky = new(0f, -1f, -0.22f);
            for (int i = 0; i <= Rings; i++)
            {
                Vector3 up = sky - _forward[i] * Vector3.Dot(sky, _forward[i]);
                _raw[i] = up.LengthSquared() > 1e-4f ? up : new Vector3(0f, 0f, -0.2f);
            }
            for (int i = 0; i <= Rings; i++)
            {
                Vector3 sum = Vector3.Zero;
                for (int n = -Spread; n <= Spread; n++)
                    sum += _raw[Math.Clamp(i + n, 0, Rings)] * (Spread + 1 - Math.Abs(n));
                _sway[i] = sum / ((Spread + 1) * (Spread + 1));
                _up[i] = SafeUnit(sum - _forward[i] * Vector3.Dot(sum, _forward[i]), new Vector3(0f, 0f, -1f));
                _side[i] = Vector3.Cross(_forward[i], _up[i]);
            }
        }

        // Место на теле между сечениями: at — px от шеи
        private static void Along(float at, out Vector3 center, out Vector3 forward, out Vector3 up, out Vector3 side, out float girth)
        {
            float f = MathHelper.Clamp(at / RingStep, 0f, Rings - 0.001f);
            int i = (int)f;
            float w = f - i;
            center = Vector3.Lerp(_ring[i], _ring[i + 1], w);
            forward = SafeUnit(Vector3.Lerp(_forward[i], _forward[i + 1], w), _forward[i]);
            up = SafeUnit(Vector3.Lerp(_up[i], _up[i + 1], w), _up[i]);
            side = SafeUnit(Vector3.Lerp(_side[i], _side[i + 1], w), _side[i]);
            girth = MathHelper.Lerp(_girths[i], _girths[i + 1], w);
        }

        // Точка кожи: around — 0 у хребта, 1 на середине брюха; s — сторона
        private static Vector3 OnSkin(float at, float around, int s, out Vector3 normal)
        {
            Along(at, out Vector3 center, out _, out Vector3 up, out Vector3 side, out float girth);
            return Skinned(center, up, side * s, girth, Flatness(at / BodyLength), MathF.SinCos(around * MathHelper.Pi), out normal);
        }

        private static Vector3 Skinned(Vector3 center, Vector3 up, Vector3 side, float girth, float flat, (float Sin, float Cos) turn, out Vector3 normal)
        {
            (float sin, float cos) = turn;
            normal = Vector3.Normalize(up * (cos * flat) + side * sin);
            float height = cos > 0f ? 1f + 0.10f * cos * cos * cos * cos : 0.94f;   // киль на спине, брюхо площе
            return center + up * (cos * height * girth) + side * (sin * flat * girth);
        }

        // Две половины кожи: на развёртке они одинаковы, поэтому шов — по хребту и по брюху
        private static void BuildSkin()
        {
            const int Row = HalfSides + 1;
            for (int s = -1; s <= 1; s += 2)
            {
                Reserve((Rings + 1) * Row, Rings * HalfSides * 6);
                int first = _vertexCount;
                for (int i = 0; i <= Rings; i++)
                {
                    float girth = _girths[i], flat = Flatness(i / (float)Rings);
                    float vis = VisAt(_ring[i]), front = Front(_ring[i]);
                    float half = girth * ScaleAt(_ring[i]) / Pixel;
                    Vector3 side = _side[i] * s, back = -_forward[i];
                    var b = new Vector4(vis, KindSkin, Skin, 0f);
                    for (int k = 0; k <= HalfSides; k++)
                    {
                        Vector3 at = Skinned(_ring[i], _up[i], side, girth, flat, _turns[k], out Vector3 normal);
                        Put(at, normal, back, new Vector4(i * RingStep, k / (float)HalfSides, half, -s), b, front);
                    }
                }
                for (int i = 0; i < Rings; i++)
                {
                    if (OutOfView(i) && OutOfView(i + 1))
                        continue;
                    for (int k = 0; k < HalfSides; k++)
                    {
                        int a = first + i * Row + k;
                        Quad(a, a + 1, a + Row, a + Row + 1);
                    }
                }
            }
            // Кончик хвоста — шип: трубка там кончается обрывом
            Spike(_ring[Rings], -_forward[Rings], 46f, _girths[Rings], 0f, Skin, 0.30f);
        }

        // Сечение за кадром вместе со всем, что из него торчит: не строим
        private static bool OutOfView(int ring)
        {
            Vector2 at = OnTarget(_ring[ring]);
            float reach = LimbReach * ScaleAt(_ring[ring]) / Pixel;
            return at.X < -reach || at.Y < -reach || at.X > _viewWidth + reach || at.Y > _viewHeight + reach;
        }

        #endregion

        #region Гребень и ласты

        // Длина лучей: грива за головой, по спине ниже, на хвосте — плавник
        private static float CrestHeight(float t)
        {
            float mane = 148f * MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((t - 0.05f) / 0.07f, 0f, 1f))
                * (1f - 0.46f * MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((t - 0.17f) / 0.28f, 0f, 1f)));
            return mane + TailFin(t) * 78f;
        }

        private static float TailFin(float t)
        {
            float q = MathHelper.Clamp((t - TailFinFrom) / (1f - TailFinFrom), 0f, 1f);
            return MathF.Sin(MathF.Pow(q, 0.8f) * MathHelper.Pi * 0.86f);
        }

        private static void BuildCrest()
        {
            int count = (int)((BodyLength - RayFrom) / RaySpacing);
            for (int side = 1; side >= -1; side -= 2)
            {
                bool open = false;
                for (int k = 0; k <= count; k++)
                {
                    float at = RayFrom + k * RaySpacing, t = at / BodyLength;
                    if (OutOfView((int)(at / RingStep)))
                    {
                        open = false;
                        continue;
                    }
                    // Снизу только хвостовой плавник: вместе с верхним он делает хвост веслом
                    float height = side > 0 ? CrestHeight(t) : TailFin(t) * 124f;
                    height *= 0.74f + 0.40f * Hash(k * 3 + (side > 0 ? 1 : 77));
                    if (height < 8f)
                    {
                        open = false;
                        continue;
                    }
                    Ray(_rayB, at, height, side, k);
                    _limbDepth = _ring[Math.Min((int)(at / RingStep), Rings)].Z;
                    if (open)
                        Web(at - RaySpacing, at, k);
                    Rod(_rayB, MathHelper.Lerp(6.5f, 3.6f, t), 1.4f, 0.16f, 0.62f, Bone);
                    _limbDepth = null;
                    Array.Copy(_rayB, _rayA, RayJoints);
                    open = true;
                }
            }
        }

        // Луч гнётся назад и колышется; ближе к кончику хвоста ложится по телу
        private static void Ray(Vector3[] into, float at, float height, int over, int k)
        {
            Along(at, out Vector3 center, out Vector3 forward, out Vector3 up, out Vector3 side, out float girth);
            float t = at / BodyLength;
            float ripple = MathF.Sin(at * 0.012f - _age * 0.045f + (over > 0 ? 0f : 1.7f));
            float lean = 0.62f + 0.55f * MathHelper.Clamp((t - 0.82f) / 0.18f, 0f, 1f) + 0.10f * (Hash(k + 31) - 0.5f);
            Vector3 point = center + up * (over * girth * 0.86f);
            float step = (height + girth * 0.14f) / (RayJoints - 1);
            for (int j = 0; j < RayJoints; j++)
            {
                into[j] = point;
                float q = j / (float)(RayJoints - 1);
                (float sin, float cos) = MathF.SinCos(lean + 0.42f * q);
                point += (up * (over * cos) - forward * sin + side * (ripple * 0.55f * q)) * step;
            }
        }

        // Перепонка между двумя лучами: край провисает, лучи торчат над ним
        private static void Web(float fromAt, float toAt, int k)
        {
            Reserve((WebAcross + 1) * (WebAlong + 1), WebAcross * WebAlong * 6);
            int first = _vertexCount;
            float height = Vector3.Distance(_rayA[0], _rayA[RayJoints - 1]) + Vector3.Distance(_rayB[0], _rayB[RayJoints - 1]);
            for (int x = 0; x <= WebAlong; x++)
            {
                float u = x / (float)WebAlong;
                float reach = 0.88f - 0.30f * MathF.Sin(u * MathHelper.Pi) * (0.8f + 0.4f * Hash(k + 55));
                for (int y = 0; y <= WebAcross; y++)
                {
                    float v = y / (float)WebAcross;
                    Vector3 a = OnRay(_rayA, v * reach), b = OnRay(_rayB, v * reach);
                    Vector3 at = Vector3.Lerp(a, b, u);
                    Vector3 rise = SafeUnit(OnRay(_rayA, 1f) - _rayA[0], Vector3.UnitY);
                    Vector3 normal = SafeUnit(Vector3.Cross(b - a, rise), Vector3.UnitZ);
                    float scale = ScaleAt(at) / Pixel;
                    // Чуть дальше от зрителя, чем лучи: они лежат поверх неё
                    Put(at, normal, rise, new Vector4(k + u, v, height * 0.5f * reach * scale, 1f), new Vector4(VisAt(at), KindWeb, Membrane, 0f), Front(at), 5f);
                }
            }
            const int Row = WebAcross + 1;
            for (int x = 0; x < WebAlong; x++)
                for (int y = 0; y < WebAcross; y++)
                {
                    int a = first + x * Row + y;
                    Quad(a, a + 1, a + Row, a + Row + 1);
                }
        }

        private static Vector3 OnRay(Vector3[] ray, float q)
        {
            float f = MathHelper.Clamp(q, 0f, 1f) * (RayJoints - 1);
            int i = Math.Min((int)f, RayJoints - 2);
            return Vector3.Lerp(ray[i], ray[i + 1], f - i);
        }

        // Пара ласт: долгий гребок, конец запаздывает за основанием и гнётся. Передний край — кость, за ним
        // перепонка на пальцах
        private static void Flippers(int ring, float length, float width, float lag)
        {
            const int Joints = 14, Across = 4, Row = Across + 1;
            if (OutOfView(ring))
                return;
            Vector3 forward = _forward[ring], up = _up[ring], side = _side[ring];
            float girth = _girths[ring], flat = Flatness(ring / (float)Rings);
            _limbDepth = _ring[ring].Z;
            Span<Vector3> lead = stackalloc Vector3[Joints + 1];
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 at = Skinned(_ring[ring], up, side * s, girth * 0.90f, flat, MathF.SinCos(0.70f * MathHelper.Pi), out _);
                Reserve((Joints + 1) * Row, Joints * Across * 6);
                int first = _vertexCount;
                for (int j = 0; j <= Joints; j++)
                {
                    float q = j / (float)Joints;
                    float beat = -0.42f + 0.62f * MathF.Sin(_wave * 0.85f - lag - q * 1.25f);
                    Vector3 reach = SafeUnit(side * (s * MathF.Cos(beat)) + up * MathF.Sin(beat) - forward * (0.28f + 1.15f * q * q), side);
                    if (j > 0)
                        at += reach * (length / Joints);
                    lead[j] = at;
                    // Плечо узкое, шире всего за локтем, к кончику серпом
                    float chord = width * (0.06f + 0.94f * MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp(q / 0.38f, 0f, 1f)))
                        * MathF.Pow(1f - 0.94f * q * q, 0.8f);
                    Vector3 across = SafeUnit(-forward * 0.92f - up * (0.42f * MathF.Cos(_wave * 0.85f - lag)) - reach * 0.18f, -forward);
                    Vector3 normal = SafeUnit(Vector3.Cross(reach, across), up);
                    float half = chord * 0.5f * ScaleAt(at) / Pixel;
                    for (int c = 0; c <= Across; c++)
                    {
                        float w = c / (float)Across;
                        Vector3 spot = at + across * (chord * w);
                        Put(spot, normal, across, new Vector4(q, w, half, 1f), new Vector4(VisAt(spot), KindPaddle, Membrane, 0f), Front(spot));
                    }
                }
                for (int j = 0; j < Joints; j++)
                    for (int c = 0; c < Across; c++)
                    {
                        int a = first + j * Row + c;
                        Quad(a, a + 1, a + Row, a + Row + 1);
                    }
                Rod(lead, width * 0.15f, 1.5f, 0.22f, 0.40f, Skin, nearer: 3f, swell: 0.22f);
            }
            _limbDepth = null;
        }

        #endregion

        #region Мелочи

        // Шипы на загривке и усы под горлом: закрывают стык спрайта головы с телом
        private static void BuildNape()
        {
            Vector3 forward = _forward[0], up = _up[0], side = _side[0];
            float neck = _girths[0];
            Vector3 joint = _ring[0];

            for (int k = 0; k < 5; k++)
            {
                float lift = 0.30f + 0.24f * k;
                float breathe = 0.05f * MathF.Sin(_age * 0.02f + k);
                Vector3 direction = -forward + up * (lift + breathe) + side * (0.35f * (k % 2 == 0 ? 1f : -1f));
                Spike(joint + forward * (neck * (-0.2f + 0.2f * k)) + up * (neck * 0.7f), direction, 104f - 9f * k, 8f, 0.55f, Bone, 0.14f);
            }

            Span<Vector3> whisker = stackalloc Vector3[19];
            for (int k = -1; k <= 1; k += 2)
            {
                Vector3 chin = joint + forward * 40f - up * (neck * 0.9f) + side * (k * neck * 0.2f);
                for (int j = 0; j <= 18; j++)
                {
                    // Корень под горлом, дальше ус ложится на поток под телом
                    float q = j / 18f;
                    float sway = MathF.Sin(q * 6.5f - _wave * 0.9f + k) * 30f * q;
                    Vector3 flow = _ring[j] - _up[j] * (_girths[j] + 34f + sway) + _side[j] * (k * (24f + 60f * q));
                    whisker[j] = Vector3.Lerp(chin - forward * (q * 160f), flow, MathHelper.SmoothStep(0f, 1f, Math.Min(q * 2.2f, 1f)));
                }
                Rod(whisker, 5f, 1.4f, 0.22f, 0.44f, Skin);
            }
        }

        // Рачки, как на голове: кучками, где кожа не гнётся
        private static readonly (float At, float Around, float Radius)[] Knobs =
        [
            (196f, 0.34f, 9f), (214f, 0.40f, 6f), (204f, 0.29f, 5f),
            (388f, 0.16f, 10f), (409f, 0.20f, 7f), (398f, 0.10f, 6f), (424f, 0.14f, 5f),
            (688f, 0.62f, 8f), (706f, 0.66f, 6f), (742f, 0.13f, 8f), (760f, 0.18f, 6f),
            (1088f, 0.36f, 9f), (1106f, 0.31f, 6f), (1112f, 0.41f, 5f),
            (1452f, 0.18f, 8f), (1470f, 0.23f, 5f), (1690f, 0.44f, 7f), (1704f, 0.39f, 5f),
        ];

        private static void BuildKnobs()
        {
            for (int n = 0; n < Knobs.Length; n++)
            {
                (float at, float around, float radius) = Knobs[n];
                if (OutOfView((int)(at / RingStep)))
                    continue;
                // С одной стороны их больше
                for (int s = -1; s <= 1; s += 2)
                {
                    if (s < 0 && n % 3 == 1)
                        continue;
                    Vector3 spot = OnSkin(at + (s < 0 ? 37f : 0f), around, s, out Vector3 normal);
                    if (normal.Z > -0.25f)
                        continue;
                    float half = Math.Max(radius * ScaleAt(spot) / Pixel, 1.2f);
                    Square(spot + normal * 2f, half, new Vector4(VisAt(spot), KindKnob, Shell, 1f), Front(spot), radius * 1.6f);
                }
            }
        }

        // Его уже пытались убить: три обломанных гарпуна в спине, за одним тянется канат
        private static void BuildHarpoons()
        {
            Harpoon(17, 104f, 0.5f, 0.35f);
            Harpoon(27, 132f, 0.75f, -0.3f);
            Harpoon(43, 92f, 0.35f, 0.2f);

            const int Ring = 27;
            Vector3 butt = HarpoonEnd(Ring, 118f, 0.75f, -0.3f);
            Span<Vector3> rope = stackalloc Vector3[27];
            for (int j = 0; j <= 26; j++)
            {
                // От конца древка канат стелется над спиной, повторяя её изгиб с отставанием
                float q = j / 26f;
                int ring = Ring + 4 + j;
                float sway = MathF.Sin(q * 8f - _age * 0.028f) * 24f * q;
                Vector3 flow = _ring[ring] + _up[ring] * (_girths[ring] + 92f - 46f * q + sway) - _side[ring] * (40f * q);
                rope[j] = Vector3.Lerp(butt, flow, MathHelper.SmoothStep(0f, 1f, Math.Min(q * 3f, 1f)));
            }
            Rod(rope, 3f, 2.2f, 0.34f, 0.46f, Wood);
        }

        private static Vector3 HarpoonEnd(int ring, float length, float lean, float aside)
        {
            Vector3 direction = SafeUnit(_up[ring] - _forward[ring] * lean + _side[ring] * aside, _up[ring]);
            return _ring[ring] + direction * (_girths[ring] + length);
        }

        private static void Harpoon(int ring, float length, float lean, float aside)
        {
            Vector3 end = HarpoonEnd(ring, length, lean, aside);
            Vector3 direction = SafeUnit(end - _ring[ring], _up[ring]);
            float girth = _girths[ring];
            _limbDepth = _ring[ring].Z;
            Vector3 skin = _ring[ring] + direction * (girth * 0.96f);
            Span<Vector3> shaft = [skin - direction * 20f, skin + direction * (length * 0.5f), end];
            Rod(shaft, 5.5f, 5f, 0.30f, 0.44f, Wood);
            Span<Vector3> sleeve = [skin - direction * 6f, skin + direction * 26f];
            Rod(sleeve, 8.5f, 6.5f, 0.34f, 0.30f, Shell, nearer: 8f);
            // Обломок: щепки в стороны
            Vector3 across = SafeUnit(Vector3.Cross(direction, Vector3.UnitZ), Vector3.UnitX);
            Spike(end - direction * 4f, direction + across * 0.28f, 22f, 4f, 0f, Wood, 0.52f);
            Spike(end - direction * 4f, direction - across * 0.34f, 13f, 4f, 0f, Wood, 0.46f);
            // Рубец вокруг раны
            Square(skin, Math.Max(13f * ScaleAt(skin) / Pixel, 2f), new Vector4(VisAt(skin), KindKnob, Wound, 0.9f), Front(skin), 2f);
            _limbDepth = null;
        }

        // Клетку воды, где света ровно ноль, игра закрашивает чёрным поверх задника — ночью и в глубине
        // тело обрывалось бы по краю клетки. Огни чуть подсвечивают воду вокруг: этого довольно
        private static void LightWater()
        {
            if (!_drawn)
                return;
            for (int i = 0; i <= Rings; i += 2)
            {
                Vector2 at = Apparent(_ring[i]);
                Vector2 screen = at - Main.screenPosition;
                if (screen.X < -64f || screen.X > Main.screenWidth + 64f || screen.Y < -64f || screen.Y > Main.screenHeight + 64f)
                    continue;
                Vector3 light = GlowColor * (WaterLight * VisAt(_ring[i]) * LairGlow);
                Lighting.AddLight(at, light.X, light.Y, light.Z);
            }
        }

        // Огни сидят в желобе под боковой линией — там же, где он прорезан на развёртке
        private const float LateralLine = 0.565f;

        private static void BuildLights()
        {
            int count = (int)(BodyLength * 0.94f / LightSpacing);
            float pulse = _age % PulseTicks / (float)PulseTicks * 1.35f - 0.15f;
            for (int k = 0; k < count; k++)
            {
                if (k % 5 == 3)
                    continue;   // не гирлянда: группы с пропусками
                float at = 70f + k * LightSpacing + 9f * Hash(k);
                if (OutOfView((int)(at / RingStep)))
                    continue;
                float t = at / BodyLength;
                float wave = (t - pulse) / 0.085f;
                float bright = (0.20f + 0.14f * Hash(k + 40) + 0.95f * MathF.Exp(-wave * wave)) * (1f - 0.35f * t);
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 spot = OnSkin(at, LateralLine, s, out Vector3 outward);
                    Spot(spot, outward, 5f + 3f * Hash(k + 90), bright);
                }
            }
        }

        #endregion

        #region Сетка

        private const float DepthSpan = 5200f, DepthNear = Focal * 0.4f + 300f;     // что попадает в буфер глубины

        private static Vector2 OnTarget(Vector3 p) => (Apparent(p) - _origin) / Pixel;

        // Плотность в точке: дымка по расстоянию, у самого зеркала воды тело растворяется
        private static float VisAt(Vector3 p)
        {
            float below = Apparent(p).Y - _surfaceY;
            return Visibility(p) * MathHelper.Clamp((below - 12f) / 70f, 0f, 1f);
        }

        // Насколько точка вышла из толщи к игроку: 1 — уже поверх мира
        private static float FrontWeight(Vector3 p)
            => _emerge * (1f - MathHelper.SmoothStep(0f, 1f, MathHelper.Clamp((p.Z - FrontNear) / (FrontFar - FrontNear), 0f, 1f)));

        private static float _nearest;

        // Ласты, гребень и древки выходят поверх мира вместе со своим куском тела: сами они торчат
        // к зрителю, и кончик повисал бы перед стеной, пока тело ещё за ней
        private static float? _limbDepth;

        private static float Front(Vector3 p)
        {
            if (_limbDepth.HasValue)
                p.Z = Math.Max(p.Z, _limbDepth.Value);
            _nearest = Math.Min(_nearest, p.Z);
            return FrontWeight(p);
        }

        // away — на сколько px дальше от зрителя считать точку: так детали не спорят за один пиксель
        private static void Put(Vector3 at, Vector3 normal, Vector3 tangent, Vector4 a, Vector4 b, float front, float away = 0f)
            => PutFlat(OnTarget(at), at.Z + away, normal, tangent, a, b, front);

        private static void PutFlat(Vector2 at, float z, Vector3 normal, Vector3 tangent, Vector4 a, Vector4 b, float front)
        {
            _vertices[_vertexCount++] = new MeshVertex
            {
                Position = new Vector3(at, MathHelper.Clamp((z + DepthNear) / DepthSpan, 0f, 0.999f)),
                Normal = normal,
                Tangent = tangent,
                A = a,
                B = b,
                Front = front,
            };
        }

        private static void Quad(int a, int b, int c, int d)
        {
            _indices[_indexCount++] = (short)a;
            _indices[_indexCount++] = (short)b;
            _indices[_indexCount++] = (short)c;
            _indices[_indexCount++] = (short)b;
            _indices[_indexCount++] = (short)d;
            _indices[_indexCount++] = (short)c;
        }

        // Лента по точкам, всегда лицом к зрителю и не тоньше арт-пикселя. Тон и толщина — от корня к концу;
        // swell — на какой доле длины она набирает толщину: плечо ласты вырастает из бока, а не приставлено к нему
        private static void Rod(ReadOnlySpan<Vector3> points, float radius, float endRadius, float tone, float endTone, float material,
            float nearer = 0f, float swell = 0f)
        {
            int last = points.Length - 1;
            Reserve(points.Length * 2, last * 6);
            int first = _vertexCount;
            Vector2 across = Vector2.Zero;
            for (int j = 0; j <= last; j++)
            {
                float q = j / (float)last;
                Vector3 at = points[j];
                Vector2 center = OnTarget(at);
                Vector2 along = OnTarget(points[Math.Min(j + 1, last)]) - OnTarget(points[Math.Max(j - 1, 0)]);
                if (along.LengthSquared() > 0.01f)
                {
                    Vector2 turned = Vector2.Normalize(new Vector2(-along.Y, along.X));
                    // Сторона не перескакивает от точки к точке — иначе лента перекрутится
                    across = across != Vector2.Zero && Vector2.Dot(turned, across) < 0f ? -turned : turned;
                }
                else if (across == Vector2.Zero)
                    across = Vector2.UnitY;
                float root = swell > 0f ? MathF.Sqrt(MathHelper.Clamp(q / swell, 0f, 1f)) : 1f;
                float half = Math.Max(MathHelper.Lerp(radius, endRadius, q) * root * ScaleAt(at) / Pixel, 0.55f);
                var normal = new Vector3(across, 0f);
                var b = new Vector4(VisAt(at), KindRod, material, MathHelper.Lerp(tone, endTone, q));
                float front = Front(at);
                PutFlat(center - across * half, at.Z - nearer, normal, Vector3.UnitX, new Vector4(q, -1f, half, 1f), b, front);
                PutFlat(center + across * half, at.Z - nearer, normal, Vector3.UnitX, new Vector4(q, 1f, half, 1f), b, front);
            }
            for (int j = 0; j < last; j++)
                Quad(first + j * 2, first + j * 2 + 1, first + j * 2 + 2, first + j * 2 + 3);
        }

        // Сужается к концу; bend — загиб по дуге. К острию светлеет
        private static void Spike(Vector3 root, Vector3 direction, float length, float radius, float bend, float material, float tone)
        {
            direction = SafeUnit(direction, Vector3.UnitX);
            Span<Vector3> points = stackalloc Vector3[5];
            for (int j = 0; j <= 4; j++)
            {
                float q = j / 4f;
                points[j] = root + direction * (length * q) + new Vector3(0f, bend * length * 0.25f * q * q, 0f);
            }
            Rod(points, radius, 0.6f, tone, material == Bone ? 0.58f : tone + 0.1f, material);
        }

        // Светящаяся точка на боку: гаснет, когда бок отворачивается от зрителя
        private static void Spot(Vector3 at, Vector3 outward, float radius, float strength)
        {
            float facing = MathHelper.Clamp(-outward.Z * 1.6f + 0.25f, 0f, 1f);
            float bright = strength * facing * MathF.Sqrt(VisAt(at));
            if (bright < 0.02f)
                return;
            float half = Math.Max(radius * ScaleAt(at) * 2.2f / Pixel, 3f);
            Square(at, half, new Vector4(0f, 0f, 0f, bright), Front(at), radius * 5f, snap: true);
        }

        // snap — центр в центре пикселя цели: ядро остаётся одной точкой, а не расплывается в четыре
        private static void Square(Vector3 at, float half, Vector4 b, float front, float nearer, bool snap = false)
        {
            Reserve(4, 6);
            int v = _vertexCount;
            Vector2 center = OnTarget(at);
            if (snap)
            {
                center = new Vector2(MathF.Floor(center.X) + 0.5f, MathF.Floor(center.Y) + 0.5f);
                b.X = front;
            }
            for (int k = 0; k < 4; k++)
            {
                float x = (k & 1) * 2f - 1f, y = (k >> 1) * 2f - 1f;
                PutFlat(center + new Vector2(x, y) * half, at.Z - nearer, -Vector3.UnitZ, Vector3.UnitX, new Vector4(x, y, half, 1f), b, front);
            }
            if (snap)
                v -= _solidVertices;
            Quad(v, v + 1, v + 2, v + 3);
        }

        private static void Reserve(int vertices, int indices)
        {
            if (_vertexCount + vertices > _vertices.Length)
                Array.Resize(ref _vertices, Math.Max(_vertices.Length * 2, _vertexCount + vertices));
            if (_indexCount + indices > _indices.Length)
                Array.Resize(ref _indices, Math.Max(_indices.Length * 2, _indexCount + indices));
        }

        #endregion
    }
}
