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
    // и охотится в его границах), воздух водолазных колоколов (TidePressurePlayer его не трогает) и лагеря.
    // Ставит их TideOceanPass. Форма логова хранится срезами: клиент ведёт по ней змея, а тайлы дальнего
    // конца к нему могли ещё не прийти
    public class BlackForestSystem : ModSystem
    {
        public const int ProfileStep = 6;       // тайлов между срезами

        private static Point _lairFrom;         // X — левый столбец; Y — с какой стороны зев: -1 или 1
        private static readonly List<Point> _profile = new();    // срез: X — первая пустая строка под сводом, Y — первая строка дна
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

        internal static void RegisterLair(int left, int mouthSide, List<Point> profile)
        {
            _lairFrom = new Point(left, mouthSide);
            _profile.Clear();
            _profile.AddRange(profile);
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
            float at = Math.Clamp((worldX / 16f - _lairFrom.X) / ProfileStep, 0f, _profile.Count - 1.001f);
            int i = (int)at;
            Vector2 span = Vector2.Lerp(_profile[i].ToVector2(), _profile[i + 1].ToVector2(), at - i) * 16f;
            roof = span.X;
            floor = span.Y;
        }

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

        public static bool InBell(Vector2 at)
        {
            Point tile = at.ToTileCoordinates();
            foreach (Rectangle bell in _bells)
            {
                if (bell.Contains(tile))
                    return true;
            }
            return false;
        }

        public override void ClearWorld()
        {
            _lairFrom = Point.Zero;
            _profile.Clear();
            _bells.Clear();
            _camps.Clear();
        }

        #region Сохранение и сеть

        public override void SaveWorldData(TagCompound tag)
        {
            if (HasLair)
            {
                tag["lair"] = PointTags.Pack([_lairFrom]);
                tag["lairProfile"] = PointTags.Pack(_profile);
            }
            if (_bells.Count > 0)
                tag["bells"] = PointTags.Pack(BellPoints());
            if (_camps.Count > 0)
                tag["camps"] = PointTags.Pack(_camps);
        }

        public override void LoadWorldData(TagCompound tag)
        {
            List<Point> lair = PointTags.Unpack(tag.GetList<int>("lair"));
            if (lair.Count > 0)
                RegisterLair(lair[0].X, lair[0].Y, PointTags.Unpack(tag.GetList<int>("lairProfile")));
            RegisterPlaces(BellRectangles(PointTags.Unpack(tag.GetList<int>("bells"))), PointTags.Unpack(tag.GetList<int>("camps")));
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.WritePoint(_lairFrom);
            writer.WritePoints(_profile);
            writer.WritePoints(BellPoints());
        }

        public override void NetReceive(BinaryReader reader)
        {
            _lairFrom = reader.ReadPoint();
            reader.ReadPoints(_profile);
            var bells = new List<Point>();
            reader.ReadPoints(bells);
            RegisterPlaces(BellRectangles(bells), []);
        }

        private static List<Point> BellPoints() => _bells.SelectMany(bell => new[] { bell.Location, new Point(bell.Width, bell.Height) }).ToList();

        private static List<Rectangle> BellRectangles(List<Point> points)
        {
            var bells = new List<Rectangle>();
            for (int i = 0; i + 1 < points.Count; i += 2)
                bells.Add(new Rectangle(points[i].X, points[i].Y, points[i + 1].X, points[i + 1].Y));
            return bells;
        }

        #endregion
    }
}
