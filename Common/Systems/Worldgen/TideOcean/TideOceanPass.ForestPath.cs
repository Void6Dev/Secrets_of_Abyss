using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SoADev.Common.Systems.Verses;
using SoADev.Common.Utils;

namespace SoADev.Common.Systems.TideOcean
{
    // Гарантия прохода по Чёрному лесу. Свод, настилы, стволы, рёбра и лагеря ставятся независимо друг от
    // друга, и изредка вместе перекрывают зал: печать II, алтарь или раковина оставались за глухим камнем.
    // После лепки проверяем путь пловца от входа до каждого места, а где его нет, пробиваем ход
    // там, где камня меньше всего. Случай сюда не вмешивается: генератор мира не тратится, остальной
    // мир при том же зерне не меняется.
    public partial class TideOceanPass
    {
        private const int PathHalf = 2;                // путь считается путём, если в нём помещается 5x5
        private const int CrackPathHalf = 1;           // в щели логова тесно нарочно: 3x3, пловец занимает 2x3
        private const float PathRadius = 4.2f, CrackPathRadius = 2.8f;
        private const float PathRockCost = 14f;        // клетка камня стоит стольких клеток обхода по воде
        private const int PathReach = 5;               // дотянулись до места — уже дошли
        private const int PathRoofBite = 4;            // насколько ход может врезаться в свод зала

        private byte[] _pathRoom;                      // PathOpen, PathRock или PathShut
        private const byte PathOpen = 0, PathRock = 1, PathShut = 2;

        private Point ForestEntry => new(_forestEntryGx, DeepRoofGyAt(_forestEntryGx) + PathHalf + 3);

        private void EnsureForestPaths()
        {
            var opened = new List<string>();
            Point entry = ForestEntry;
            Point mouth = new(_lairMouthGx + 7, DeepFloorGyAt(_lairMouthGx + 7) - 9);

            // Логово обходим: чужой ход в его стене открыл бы его мимо зева и щели
            var targets = new List<(string Name, Point At)> { ("зев", mouth) };
            foreach (ForestSite site in _forestSites)
            {
                if (site.Structure == null && site.Trial != VerseTrial.Silence)
                    targets.Add((site.Trial?.ToString() ?? (site.Root ? "корень" : site.Tree ? "дерево" : "алтарь"), new Point(site.Gx, site.Gy - PathHalf - 2)));
            }
            targets.Add(("печать II", new Point(_forestExitGx, DeepFloorGyAt(_forestExitGx) - PathHalf - 3)));
            OpenPaths(entry, targets, PathHalf, PathRadius, gx => gx < _lairMouthGx ? LairTopGyAt(gx) : int.MaxValue, opened);

            ForestSite silence = SiteOf(VerseTrial.Silence);
            var toSilence = new List<(string, Point)> { ("Silence", new Point(silence.Gx, silence.Gy - PathHalf - 2)) };
            OpenPaths(mouth, toSilence, PathHalf, PathRadius, null, opened);

            // Щель — второй выход: проверяем её так, будто зев закрыт. Заперта и порода над зевом, до самого
            // пола верхнего яруса: иначе дешевле выходило срезать угол там, а щель оставалась узкой
            if (_hasCrack)
            {
                var toCrack = new List<(string, Point)> { ("щель", new Point(_lairCrackGx, LairRoofGyAt(_lairCrackGx) + 6)) };
                bool fromAbove = _hasLoft || _levels > 1;
                OpenPaths(entry, toCrack, CrackPathHalf, CrackPathRadius, gx => Math.Abs(gx - _lairMouthGx) > 2 ? int.MaxValue
                    : fromAbove ? LevelFloorGyAt(gx, LevelOverLair) : LairTopGyAt(gx), opened);
            }

            if (opened.Count > 0)
                Log($"чёрный лес: пробиты ходы — {string.Join("; ", opened)}");
        }

        private int LairTopGyAt(int gx) => LairRoofGyAt(Math.Clamp(gx, ShellThickness, _lairMouthGx)) - LairRockThickness;

        // shutFrom — с какой строки и ниже столбец заперт
        private void OpenPaths(Point from, List<(string Name, Point At)> targets, int half, float radius,
            Func<int, int> shutFrom, List<string> opened)
        {
            MapPathRoom(half, shutFrom);
            bool[] reached = FloodPaths(from);
            foreach ((string name, Point at) in targets)
            {
                if (ReachedNear(reached, at))
                    continue;

                List<Point> path = CheapestPath(at, reached);
                if (path == null)
                {
                    opened.Add($"{name}: НЕТ ХОДА");
                    continue;
                }
                int rock = CarvePath(path, half, radius);
                opened.Add($"{name}: {rock} кл. у {_grid.ToWorldX(path[0].X)},{_grid.ToWorldY(path[0].Y)}");
                MapPathRoom(half, shutFrom);
                reached = FloodPaths(from);
            }
        }

        #region Карта проходимости

        private void MapPathRoom(int half, Func<int, int> shutFrom)
        {
            int width = _grid.Width, height = _grid.Height;
            var room = new byte[width * height];
            for (int gx = 0; gx < width; gx++)
            {
                int shutFromGy = shutFrom?.Invoke(gx) ?? int.MaxValue;
                int rockFromGy = DeepRoofGyAt(gx) - PathRoofBite, rockToGy = DeepFloorGyAt(gx);
                for (int gy = _gPortBottom; gy <= _gForestBottom; gy++)
                {
                    byte cell = _grid.Get(gx, gy);
                    bool rock = TideGrid.IsSolid(cell);
                    bool shut = gy >= shutFromGy || rock && (cell == TideGrid.Untouched || gy < rockFromGy || gy > rockToGy || !CanCarve(gx, gy));
                    room[gy * width + gx] = shut ? PathShut : rock ? PathRock : PathOpen;
                }
            }

            foreach (ForestSite site in _forestSites)
                ShutSite(room, site);
            _pathRoom = Widen(room, half);
        }

        // Постройка со своими стенами — преграда целиком, а под раковиной и алтарём нельзя рыть только площадку
        private void ShutSite(byte[] room, ForestSite site)
        {
            int top = site.Structure == null ? site.Gy : site.Gy - site.Headroom;
            for (int gx = Math.Max(0, site.Gx - site.HalfWidth); gx <= Math.Min(_grid.Width - 1, site.Gx + site.HalfWidth); gx++)
            {
                for (int gy = Math.Max(_gPortBottom, top); gy < Math.Min(_gForestBottom, site.Gy + PadDepth); gy++)
                    room[gy * _grid.Width + gx] = PathShut;
            }
        }

        // Клетка годится центру пловца, если годятся все вокруг: берём худшую в квадрате, по строкам и по столбцам
        private byte[] Widen(byte[] room, int half)
        {
            int width = _grid.Width, height = _grid.Height;
            var rows = new byte[room.Length];
            var wide = new byte[room.Length];
            for (int gy = _gPortBottom; gy <= _gForestBottom; gy++)
            {
                for (int gx = 0; gx < width; gx++)
                {
                    byte worst = 0;
                    for (int d = -half; d <= half; d++)
                        worst = Math.Max(worst, gx + d < 0 || gx + d >= width ? PathShut : room[gy * width + gx + d]);
                    rows[gy * width + gx] = worst;
                }
            }
            for (int gy = 0; gy < height; gy++)
            {
                for (int gx = 0; gx < width; gx++)
                {
                    byte worst = gy < _gPortBottom || gy > _gForestBottom ? PathShut : (byte)0;
                    for (int d = -half; d <= half && worst != PathShut; d++)
                        worst = Math.Max(worst, gy + d < _gPortBottom || gy + d > _gForestBottom ? PathShut : rows[(gy + d) * width + gx]);
                    wide[gy * width + gx] = worst;
                }
            }
            return wide;
        }

        #endregion

        #region Поиск и лепка

        private static readonly Point[] PathSteps = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1), new(1, 1), new(1, -1), new(-1, 1), new(-1, -1)];

        private bool[] FloodPaths(Point from)
        {
            var reached = new bool[_pathRoom.Length];
            var queue = new Queue<Point>();
            for (int dx = -PathReach; dx <= PathReach; dx++)
            {
                for (int dy = -PathReach; dy <= PathReach; dy++)
                    Visit(from.X + dx, from.Y + dy);
            }
            while (queue.Count > 0)
            {
                Point at = queue.Dequeue();
                foreach (Point step in PathSteps)
                    Visit(at.X + step.X, at.Y + step.Y);
            }
            return reached;

            void Visit(int gx, int gy)
            {
                if (!_grid.InBounds(gx, gy) || reached[gy * _grid.Width + gx] || _pathRoom[gy * _grid.Width + gx] != PathOpen)
                    return;
                reached[gy * _grid.Width + gx] = true;
                queue.Enqueue(new Point(gx, gy));
            }
        }

        private bool ReachedNear(bool[] reached, Point at, int reach = PathReach)
        {
            for (int gx = at.X - reach; gx <= at.X + reach; gx++)
            {
                for (int gy = at.Y - reach; gy <= at.Y + reach; gy++)
                {
                    if (_grid.InBounds(gx, gy) && reached[gy * _grid.Width + gx])
                        return true;
                }
            }
            return false;
        }

        // От места до ближайшей воды, куда уже доплывают. Цена камня гуляет, поэтому ход выходит кривым
        private List<Point> CheapestPath(Point from, bool[] reached)
        {
            int width = _grid.Width;
            var cost = new float[_pathRoom.Length];
            var cameFrom = new int[_pathRoom.Length];
            Array.Fill(cost, float.MaxValue);
            var queue = new PriorityQueue<int, float>();
            int start = from.Y * width + from.X;
            if (!_grid.InBounds(from.X, from.Y))
                return null;
            cost[start] = 0f;
            cameFrom[start] = -1;
            queue.Enqueue(start, 0f);

            while (queue.TryDequeue(out int at, out float spent))
            {
                if (spent > cost[at])
                    continue;
                if (reached[at])
                {
                    var path = new List<Point>();
                    for (int i = at; i >= 0; i = cameFrom[i])
                        path.Add(new Point(i % width, i / width));
                    return path;
                }
                foreach (Point step in PathSteps)
                {
                    int gx = at % width + step.X, gy = at / width + step.Y;
                    if (!_grid.InBounds(gx, gy))
                        continue;
                    int next = gy * width + gx;
                    if (_pathRoom[next] == PathShut)
                        continue;
                    float price = _pathRoom[next] == PathOpen ? 1f : PathRockCost * (0.4f + 1.6f * TideNoise.Fbm(gx * 0.09f, gy * 0.09f, ChCanyon + 223, 2));
                    float total = spent + price * (step.X != 0 && step.Y != 0 ? 1.41f : 1f);
                    if (total >= cost[next])
                        continue;
                    cost[next] = total;
                    cameFrom[next] = at;
                    queue.Enqueue(next, total);
                }
            }
            return null;
        }

        // Возвращает, сколько клеток камня снято
        private int CarvePath(List<Point> path, int half, float radius)
        {
            int cleared = 0, span = (int)MathF.Ceiling(radius * 1.3f);
            foreach (Point at in path)
            {
                if (_pathRoom[at.Y * _grid.Width + at.X] != PathRock)
                    continue;
                for (int gx = at.X - span; gx <= at.X + span; gx++)
                {
                    for (int gy = at.Y - span; gy <= at.Y + span; gy++)
                    {
                        float reach = radius * (0.75f + 0.55f * TideNoise.Fbm(gx * 0.17f, gy * 0.17f, ChCanyon + 227, 2));
                        // Квадрат пловца чист всегда, рваные края — уже за ним
                        bool body = Math.Max(Math.Abs(gx - at.X), Math.Abs(gy - at.Y)) <= half;
                        if (!body && MathF.Sqrt((gx - at.X) * (gx - at.X) + (gy - at.Y) * (gy - at.Y)) > reach
                            || !TideGrid.IsSolid(_grid.Get(gx, gy)) || !CanCarve(gx, gy) || !body && UnderForestSite(gx, gy))
                            continue;
                        _grid.Set(gx, gy, TideGrid.Water);
                        cleared++;
                    }
                }
            }
            return cleared;
        }

        private bool UnderForestSite(int gx, int gy)
            => _forestSites.Exists(site => Math.Abs(gx - site.Gx) <= site.HalfWidth + 1 && gy >= site.Gy && gy < site.Gy + PadDepth);

        #endregion
    }
}
