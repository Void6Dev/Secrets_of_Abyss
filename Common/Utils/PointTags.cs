using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;

namespace SoADev.Common.Utils
{
    // Точки мира (в тайлах) в сохранении и в пакете: в теге — плоский список чисел, по сети — пара short
    public static class PointTags
    {
        public static List<int> Pack(IEnumerable<Point> points)
        {
            var flat = new List<int>();
            foreach (Point point in points)
            {
                flat.Add(point.X);
                flat.Add(point.Y);
            }
            return flat;
        }

        public static List<Point> Unpack(IList<int> flat)
        {
            var points = new List<Point>();
            for (int i = 0; i + 1 < flat.Count; i += 2)
                points.Add(new Point(flat[i], flat[i + 1]));
            return points;
        }

        public static void WritePoint(this BinaryWriter writer, Point point)
        {
            writer.Write((short)point.X);
            writer.Write((short)point.Y);
        }

        public static Point ReadPoint(this BinaryReader reader) => new(reader.ReadInt16(), reader.ReadInt16());

        // Не больше 255 точек
        public static void WritePoints(this BinaryWriter writer, IReadOnlyCollection<Point> points)
        {
            writer.Write((byte)points.Count);
            foreach (Point point in points)
                writer.WritePoint(point);
        }

        public static void ReadPoints(this BinaryReader reader, List<Point> into)
        {
            into.Clear();
            for (int count = reader.ReadByte(); count > 0; count--)
                into.Add(reader.ReadPoint());
        }
    }
}
