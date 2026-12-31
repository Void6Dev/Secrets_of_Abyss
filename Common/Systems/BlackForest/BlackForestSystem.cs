using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Common.Utils;

namespace SoADev.Common.Systems.BlackForest
{
    // Места Чёрного леса, о которых игра должна знать после генерации: логово змея (DeepBeast спит в нём
    // и охотится в его границах), Большая вода (у неё свой задник, KelpForestRenderer.GreatWater), воздух
    // водолазных колоколов (TidePressurePlayer его не трогает), лагеря и навес раковины-молчуньи (SilenceTrial). Ставит их TideOceanPass. Форма логова и
    // Большой воды хранится срезами: тайлы дальнего конца к клиенту могли ещё не прийти
    public class BlackForestSystem : ModSystem
    {
        public const int ProfileStep = 6;       // тайлов между срезами

        private static Point _lairFrom;         // X — левый столбец; Y — с какой стороны зев: -1 или 1
        private static readonly List<Point> _profile = new();    // срез: X — первая пустая строка под сводом, Y — первая строка дна
        private static int _greatLeft;          // левый столбец Большой воды
        private static Point _descent;          // столбцы спуска в неё: здесь над водой нет камня
        private static readonly List<Point> _greatProfile = new();     // срезы, как у логова
        private static readonly List<Rectangle> _bells = new();
        private static readonly List<Point> _camps = new();

        public static bool HasLair => _profile.Count > 1;
        public static int LairLeft => _lairFrom.X;
        public static int LairRight => _lairFrom.X + (_profile.Count - 1) * ProfileStep;
        public static int MouthSide => _lairFrom.Y;
        public static float MouthX => (MouthSide > 0 ? LairRight : LairLeft) * 16f;
        public static float DeepEndX => (MouthSide > 0 ? LairLeft : LairRight) * 16f;

        // Тайлы воздуха под колоколами
        public static IReadOnlyList<Rectangle> Bells => _bells;
        // Середина лагеря на первой строке грунта
        public static IReadOnlyList<Point> Camps => _camps;

        // Каменный навес над раковиной-молчуньей, тайлы. Пусто — мир старше него
        public static Rectangle Shelter { get; internal set; }

        internal static void RegisterLair(int left, int mouthSide, List<Point> profile)
        {
            _lairFrom = new Point(left, mouthSide);
            _profile.Clear();
            _profile.AddRange(profile);
        }

        internal static void RegisterGreatWater(int left, Point descent, List<Point> profile)
        {
            _greatLeft = left;
            _descent = descent;
            _greatProfile.Clear();
            _greatProfile.AddRange(profile);
            GreatFloorY = profile.Count > 0 ? (float)profile.Average(span => span.Y) * 16f : 0f;
        }

        internal static void RegisterPlaces(List<Rectangle> bells, List<Point> camps)
        {
            _bells.Clear();
            _bells.AddRange(bells);
            _camps.Clear();
            _camps.AddRange(camps);
        }

        // Свод и дно логова над этой точкой, px мира. За краями — крайний срез
        public static void LairSpan(float worldX, out float roof, out float floor)
        {
            Vector2 span = SpanAt(_profile, worldX / 16f - _lairFrom.X) * 16f;
            roof = span.X;
            floor = span.Y;
        }

        private static Vector2 SpanAt(List<Point> profile, float column)
        {
            float at = Math.Clamp(column / ProfileStep, 0f, profile.Count - 1.001f);
            int i = (int)at;
            return Vector2.Lerp(profile[i].ToVector2(), profile[i + 1].ToVector2(), at - i);
        }

        #region Большая вода

        // Переход вбок, тайлов внутрь от края и наружу: светлый задник тонет в темноте леса не спеша, на коротком виден отвесный шов
        private const float GreatSideIn = 14f;
        public const float GreatSideOut = 22f;
        private const float GreatRoofSlack = 5f, GreatRoofFade = 8f;    // над водой камень, переход прячется в нём
        private const float GreatDescentFade = 30f;         // а в спуске его видно, он длиннее

        public static bool HasGreatWater => _greatProfile.Count > 1;
        public static float GreatLeftX => _greatLeft * 16f;
        public static float GreatRightX => (_greatLeft + (_greatProfile.Count - 1) * ProfileStep) * 16f;
        public static float GreatMiddleX => (GreatLeftX + GreatRightX) / 2f;

        // Среднее дно, px мира
        public static float GreatFloorY { get; private set; }

        // 1 — точка в Большой воде, 0 — в остальном лесу
        public static float GreatWaterShare(float tileX, float tileY)
        {
            if (!HasGreatWater)
                return 0f;
            float column = tileX - _greatLeft, inside = Math.Min(column, (_greatProfile.Count - 1) * ProfileStep - column) + GreatSideOut;
            if (inside <= 0f)
                return 0f;
            float roof = SpanAt(_greatProfile, column).X;
            float open = 1f - Math.Clamp(Math.Max(_descent.X - tileX, tileX - _descent.Y) / 4f, 0f, 1f);
            float over = (tileY - roof + GreatRoofSlack) / MathHelper.Lerp(GreatRoofFade, GreatDescentFade, open) + 1f;
            return MathHelper.SmoothStep(0f, 1f, Math.Clamp(over, 0f, 1f)) * MathHelper.SmoothStep(0f, 1f, Math.Min(inside / (GreatSideIn + GreatSideOut), 1f));
        }

        #endregion

        // slack — на сколько px дальше стен логова ещё считается логовом
        public static bool InLair(Vector2 at, float slack = 0f)
        {
            if (!HasLair || at.X < LairLeft * 16f - slack || at.X > LairRight * 16f + slack)
                return false;
            LairSpan(at.X, out float roof, out float floor);
            return at.Y > roof - 16f - slack && at.Y < floor + 16f + slack;
        }

        // 1 — над столбцами логова, дальше спадает до 0 за fade тайлов
        public static float LairNearness(int tileX, float fade)
            => HasLair ? Math.Clamp(1f - Math.Max(LairLeft - tileX, tileX - LairRight) / fade, 0f, 1f) : 0f;

        // На сколько px точка внутри логова: от зева, свода, дна или дальнего конца — что ближе. Меньше нуля — снаружи.
        // Ниши в полу и своде срез не помнит — их добирает slack; у зева он сходит на нет, там сверху уже лес
        public static float LairInset(Vector2 at, float slack)
        {
            if (!HasLair)
                return float.MinValue;
            LairSpan(at.X, out float roof, out float floor);
            float mouth = (MouthX - at.X) * MouthSide, end = (at.X - DeepEndX) * MouthSide + slack;
            return Math.Min(Math.Min(mouth, end), Math.Min(at.Y - roof, floor - at.Y) + Math.Clamp(mouth, 0f, slack));
        }

        public static bool InBell(Vector2 at) => InBell((int)(at.X / 16f), (int)(at.Y / 16f));

        public static bool InBell(int tileX, int tileY)
        {
            foreach (Rectangle bell in _bells)
            {
                if (bell.Contains(tileX, tileY))
                    return true;
            }
            return false;
        }

        public override void ClearWorld()
        {
            _lairFrom = Point.Zero;
            _profile.Clear();
            RegisterGreatWater(0, Point.Zero, []);
            _bells.Clear();
            _camps.Clear();
            Shelter = Rectangle.Empty;
        }

        #region Сохранение и сеть

        public override void SaveWorldData(TagCompound tag)
        {
            if (HasLair)
            {
                tag["lair"] = PointTags.Pack([_lairFrom]);
                tag["lairProfile"] = PointTags.Pack(_profile);
            }
            if (HasGreatWater)
            {
                tag["greatWater"] = PointTags.Pack([new Point(_greatLeft, 0), _descent]);
                tag["greatWaterProfile"] = PointTags.Pack(_greatProfile);
            }
            if (_bells.Count > 0)
                tag["bells"] = PointTags.Pack(Corners(_bells));
            if (_camps.Count > 0)
                tag["camps"] = PointTags.Pack(_camps);
            if (!Shelter.IsEmpty)
                tag["shelter"] = PointTags.Pack(Corners([Shelter]));
        }

        public override void LoadWorldData(TagCompound tag)
        {
            List<Point> lair = PointTags.Unpack(tag.GetList<int>("lair"));
            if (lair.Count > 0)
                RegisterLair(lair[0].X, lair[0].Y, PointTags.Unpack(tag.GetList<int>("lairProfile")));
            List<Point> great = PointTags.Unpack(tag.GetList<int>("greatWater"));
            if (great.Count > 1)
                RegisterGreatWater(great[0].X, great[1], PointTags.Unpack(tag.GetList<int>("greatWaterProfile")));
            RegisterPlaces(Rectangles(PointTags.Unpack(tag.GetList<int>("bells"))), PointTags.Unpack(tag.GetList<int>("camps")));
            Shelter = Rectangles(PointTags.Unpack(tag.GetList<int>("shelter"))).FirstOrDefault();
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.WritePoint(_lairFrom);
            writer.WritePoints(_profile);
            writer.WritePoint(new Point(_greatLeft, 0));
            writer.WritePoint(_descent);
            writer.WritePoints(_greatProfile);
            writer.WritePoints(Corners(_bells));
            writer.WritePoints(Corners([Shelter]));
        }

        public override void NetReceive(BinaryReader reader)
        {
            _lairFrom = reader.ReadPoint();
            reader.ReadPoints(_profile);
            Point great = reader.ReadPoint(), descent = reader.ReadPoint();
            var span = new List<Point>();
            reader.ReadPoints(span);
            RegisterGreatWater(great.X, descent, span);
            var bells = new List<Point>();
            reader.ReadPoints(bells);
            RegisterPlaces(Rectangles(bells), []);
            var shelter = new List<Point>();
            reader.ReadPoints(shelter);
            Shelter = Rectangles(shelter).FirstOrDefault();
        }

        private static List<Point> Corners(List<Rectangle> places) => places.SelectMany(place => new[] { place.Location, new Point(place.Width, place.Height) }).ToList();

        private static List<Rectangle> Rectangles(List<Point> points)
        {
            var places = new List<Rectangle>();
            for (int i = 0; i + 1 < points.Count; i += 2)
                places.Add(new Rectangle(points[i].X, points[i].Y, points[i + 1].X, points[i + 1].Y));
            return places;
        }

        #endregion
    }
}
