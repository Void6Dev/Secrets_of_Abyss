using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SoADev.Common.Systems
{
    // Зоны зрения: клетки мира, где темно всё, чего персонаж не видит по прямой
    // (корабль, дома деревни). Зоны приходят из построек (бит StateSightZone в .str),
    // в dev-сборке их рисует жезл построек.
    // В сейве и по сети зоны идут горизонтальными пробегами (y, x, длина):
    // зона — это помещения, пробегов в разы меньше, чем клеток.
    public class SightZoneSystem : ModSystem
    {
        // Пакет WorldData не больше 64 КБ, а зоны едут в нём. 6 байт на пробег —
        // это тысячи пробегов, с запасом на корабль и все дома деревни
        private const int MaxNetRuns = 8000;

        // Грубый индекс: квадраты ChunkSize x ChunkSize, где есть хоть одна клетка зоны.
        // По нему зрение за пару проверок понимает, есть ли зона рядом с экраном
        private const int ChunkSize = 32;

        private static readonly HashSet<Point> _cells = new();
        private static readonly HashSet<Point> _chunks = new();
        private static int _chunksVersion = -1;

        public static int Count => _cells.Count;

        // Растёт при любом изменении — по нему пересобирают кэши
        public static int Version { get; private set; }

        public static bool Contains(int x, int y) => _cells.Contains(new Point(x, y));

        // Есть ли клетки зоны в прямоугольнике (в тайлах). Проверка по квадратам —
        // может ответить «да» для квадрата, где зона чуть в стороне: для включения зрения это и нужно
        public static bool AnyNear(Rectangle area)
        {
            if (_cells.Count == 0)
                return false;
            if (_chunksVersion != Version)
                RebuildChunks();

            int left = Math.Max(0, area.Left) / ChunkSize, right = Math.Max(0, area.Right - 1) / ChunkSize;
            int top = Math.Max(0, area.Top) / ChunkSize, bottom = Math.Max(0, area.Bottom - 1) / ChunkSize;
            for (int cx = left; cx <= right; cx++)
                for (int cy = top; cy <= bottom; cy++)
                    if (_chunks.Contains(new Point(cx, cy)))
                        return true;
            return false;
        }

        private static void RebuildChunks()
        {
            _chunks.Clear();
            foreach (Point cell in _cells)
                _chunks.Add(new Point(cell.X / ChunkSize, cell.Y / ChunkSize));
            _chunksVersion = Version;
        }

        public static void Set(int x, int y, bool inZone)
        {
            var cell = new Point(x, y);
            if (inZone ? _cells.Add(cell) : _cells.Remove(cell))
                Version++;
        }

        public static void SetArea(Rectangle area, bool inZone)
        {
            for (int x = area.Left; x < area.Right; x++)
                for (int y = area.Top; y < area.Bottom; y++)
                    if (WorldGen.InWorld(x, y, 1))
                        Set(x, y, inZone);
        }

        // Клетки зоны внутри прямоугольника — для отмены
        public static HashSet<Point> Snapshot(Rectangle area)
        {
            var result = new HashSet<Point>();
            for (int x = area.Left; x < area.Right; x++)
                for (int y = area.Top; y < area.Bottom; y++)
                    if (_cells.Contains(new Point(x, y)))
                        result.Add(new Point(x, y));
            return result;
        }

        public static void Restore(Rectangle area, HashSet<Point> cells)
        {
            for (int x = area.Left; x < area.Right; x++)
                for (int y = area.Top; y < area.Bottom; y++)
                    Set(x, y, cells.Contains(new Point(x, y)));
        }

        // Вызывается и перед генерацией, и перед загрузкой мира
        public override void ClearWorld()
        {
            _cells.Clear();
            Version++;
        }

        public override void SaveWorldData(TagCompound tag)
        {
            if (_cells.Count == 0)
                return;

            List<(int Y, int X, int Length)> runs = BuildRuns();
            int[] ys = new int[runs.Count], xs = new int[runs.Count], lengths = new int[runs.Count];
            for (int i = 0; i < runs.Count; i++)
                (ys[i], xs[i], lengths[i]) = runs[i];

            tag["sightY"] = ys;
            tag["sightX"] = xs;
            tag["sightLen"] = lengths;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            int[] ys = tag.GetIntArray("sightY");
            int[] xs = tag.GetIntArray("sightX");
            int[] lengths = tag.GetIntArray("sightLen");
            if (ys.Length != xs.Length || ys.Length != lengths.Length)
                return;

            for (int i = 0; i < ys.Length; i++)
                AddRun(ys[i], xs[i], lengths[i]);
        }

        public override void NetSend(BinaryWriter writer)
        {
            List<(int Y, int X, int Length)> runs = BuildRuns();
            if (runs.Count > MaxNetRuns)
            {
                Mod.Logger.Warn($"Sight zones: {runs.Count} runs, only {MaxNetRuns} sent to clients");
                runs.RemoveRange(MaxNetRuns, runs.Count - MaxNetRuns);
            }

            writer.Write((ushort)runs.Count);
            foreach ((int y, int x, int length) in runs)
            {
                writer.Write((ushort)y);
                writer.Write((ushort)x);
                writer.Write((ushort)length);
            }
        }

        public override void NetReceive(BinaryReader reader)
        {
            _cells.Clear();
            int count = reader.ReadUInt16();
            for (int i = 0; i < count; i++)
                AddRun(reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16());
            Version++;
        }

        private static void AddRun(int y, int x, int length)
        {
            for (int i = 0; i < length; i++)
                _cells.Add(new Point(x + i, y));
            Version++;
        }

        private static List<(int Y, int X, int Length)> BuildRuns()
        {
            var sorted = new List<Point>(_cells);
            sorted.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));

            var runs = new List<(int, int, int)>();
            int i = 0;
            while (i < sorted.Count)
            {
                Point start = sorted[i];
                int length = 1;
                while (i + length < sorted.Count && sorted[i + length].Y == start.Y
                    && sorted[i + length].X == start.X + length)
                    length++;

                runs.Add((start.Y, start.X, length));
                i += length;
            }
            return runs;
        }
    }
}
