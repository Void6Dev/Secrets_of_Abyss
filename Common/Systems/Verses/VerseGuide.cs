using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Content.Biomes;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Common.Systems.Verses
{
    // Песня разбуженной раковины уплывает к алтарю и ведёт за собой игрока. Из раковины выскальзывает косяк
    // светящихся рыбок, покружит над ней и идёт по воде: рядом с игроком спешит, отстал — ждёт и поёт строку
    // раковины. За ним остаётся пунктир, бегущий к алтарю, — по нему догоняют. Доплыл — над алтарём загорается
    // огонь этой раковины (VerseAltar_tile). ПКМ по проснувшейся раковине посылает косяк ещё раз.
    //
    // Дорогу ищет сервер, по живым тайлам: у клиента дальний край леса не загружен. Косяк у каждого свой
    public class VerseGuide : ModSystem
    {
        private const float StartRangePx = 130f * 16f;       // дальше от раковины сцену не показываем
        private const int GatherTicks = 80;                  // кружит над раковиной
        private const float NearPx = 16f * 16f, FarPx = 36f * 16f;
        private const float FastSpeed = 6.4f, SlowSpeed = 0.5f, AloneSpeed = 15f;    // px/тик
        private const int Patience = 25 * 60;                // столько всего ждёт, потом уходит один
        private const int TrailTicks = 30 * 60, TrailFade = 4 * 60;    // пунктир после прихода
        private const int LinePause = 90;
        private const float SongVolume = 0.75f;

        private const int FishCount = 9;
        private const float SchoolRadius = 34f;
        private const float TailPx = 420f, TailStep = 9f, TailWave = 9f;
        private const float DashStep = 26f, DashFlow = 150f, DashSpeed = 2.6f;
        private const float HeadLight = 0.8f;

        private sealed class Guide
        {
            public int Shell;
            public Vector2[] Path;
            public float[] Along;                            // px от начала до точки
            public float Head, Length;
            public int Age, Waited, SinceArrival;
            public int Note, NoteTimer;
            public Vector2 At;
            public readonly Vector2[] Fish = new Vector2[FishCount], Velocity = new Vector2[FishCount];
            public bool Arrived => Head >= Length;
        }

        private static readonly List<Guide> _guides = new();
        private static readonly Dictionary<int, List<Point>> _known = new();    // дороги, что уже прислал сервер

        public override void ClearWorld()
        {
            _guides.Clear();
            _known.Clear();
        }

        // Песня этой раковины ещё в пути: её огонь над алтарём не горит
        public static bool OnTheWay(int shell) => _guides.Exists(guide => guide.Shell == shell && !guide.Arrived);

        // ПКМ по раковине. Дорогу могли перекопать, но переспрашивать её каждый раз незачем
        internal static void Repeat(int shell)
        {
            if (_guides.Exists(guide => guide.Shell == shell && !guide.Arrived))
                return;
            if (_known.TryGetValue(shell, out List<Point> path))
                Start(shell, path);
            else if (Main.netMode == NetmodeID.MultiplayerClient)
                VerseSystem.AskGuide(shell);
            else
                Start(shell, FindPath(shell));
        }

        internal static void Start(int shell, List<Point> path)
        {
            if (Main.dedServ || shell < 0 || shell >= VerseSystem.Shells.Count)
                return;
            _known[shell] = path;
            _guides.RemoveAll(guide => guide.Shell == shell);
            Vector2 home = VerseSystem.Shells[shell].Center;
            if (path.Count < 2 || !Main.LocalPlayer.WithinRange(home, StartRangePx))
                return;

            var guide = new Guide { Shell = shell, Path = Smooth(path), At = home, NoteTimer = GatherTicks };
            guide.Along = new float[guide.Path.Length];
            for (int i = 1; i < guide.Path.Length; i++)
                guide.Along[i] = guide.Along[i - 1] + Vector2.Distance(guide.Path[i - 1], guide.Path[i]);
            guide.Length = guide.Along[^1];
            for (int i = 0; i < FishCount; i++)
                (guide.Fish[i], guide.Velocity[i]) = (home, -Vector2.UnitY.RotatedByRandom(1.2f) * Main.rand.NextFloat(2f, 5f));
            _guides.Add(guide);
        }

        #region Косяк

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;
            for (int i = _guides.Count - 1; i >= 0; i--)
            {
                Guide guide = _guides[i];
                if (guide.Arrived ? ++guide.SinceArrival > TrailTicks : guide.Shell >= VerseSystem.Shells.Count)
                {
                    _guides.RemoveAt(i);
                    continue;
                }
                guide.Age++;
                if (!guide.Arrived)
                    Lead(guide, Main.LocalPlayer);
                Swim(guide);
            }
        }

        private static void Lead(Guide guide, Player player)
        {
            if (guide.Age < GatherTicks)
            {
                float turn = guide.Age / (float)GatherTicks;
                Vector2 home = VerseSystem.Shells[guide.Shell].Center;
                guide.At = Vector2.Lerp(home, guide.Path[0] + new Vector2(MathF.Cos(turn * 9f) * 46f, MathF.Sin(turn * 9f) * 22f - 26f), SoAEasing.CubicOut(turn));
                return;
            }

            float distance = player.dead ? float.MaxValue : player.Distance(guide.At);
            float lag = MathHelper.Clamp((distance - NearPx) / (FarPx - NearPx), 0f, 1f);
            // Игрок обогнал и ждёт впереди — косяк его не дожидается
            if (lag > 0f && player.Distance(PathAt(guide, Math.Min(guide.Head + FarPx, guide.Length))) < distance)
                lag = 0f;
            if (lag >= 1f)
                guide.Waited++;
            float speed = guide.Waited > Patience ? AloneSpeed : MathHelper.Lerp(FastSpeed, SlowSpeed, lag);
            guide.Head = Math.Min(guide.Head + speed * Math.Min(1f, (guide.Age - GatherTicks) / 40f), guide.Length);
            guide.At = PathAt(guide, guide.Head);

            Sing(guide);
            Lighting.AddLight(guide.At, VerseSong.SongColor.ToVector3() * HeadLight);
            if (guide.Arrived)
                Arrive(guide.At);
        }

        private static void Sing(Guide guide)
        {
            if (--guide.NoteTimer > 0)
                return;
            ReadOnlySpan<VerseMelody.Note> line = VerseMelody.Line(VerseSystem.Shells[guide.Shell].Trial);
            if (guide.Note >= line.Length)
            {
                (guide.Note, guide.NoteTimer) = (0, LinePause);
                return;
            }
            VerseMelody.Note note = line[guide.Note++];
            guide.NoteTimer = note.Ticks;
            VerseSong.Voice(guide.At, note.Semitone, SongVolume);
            foreach (Vector2 fish in guide.Fish)
            {
                if (Main.rand.NextBool(3))
                    SoAParticles.SpawnBubble(fish, new Vector2(0f, -Main.rand.NextFloat(0.4f, 1.1f)), Main.rand.NextFloat(2f, 4f), VerseSong.SongColor, 60);
            }
        }

        private static void Arrive(Vector2 at)
        {
            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.2f, Volume = 0.55f }, at);
            SoAParticles.AddLight(at, VerseSong.SongColor, 0.45f, 50);
            for (int i = 0; i < 16; i++)
                SoAParticles.SpawnBubble(at + Main.rand.NextVector2Circular(16f, 10f), Main.rand.NextVector2Circular(2.2f, 1.8f), Main.rand.NextFloat(2.5f, 6f), VerseSong.SongColor, 110);
        }

        // Каждая рыбка держится своего места вокруг головы косяка и виляет
        private static void Swim(Guide guide)
        {
            for (int i = 0; i < FishCount; i++)
            {
                float phase = guide.Age * 0.045f + i * MathHelper.TwoPi / FishCount;
                float reach = SchoolRadius * (0.35f + 0.65f * (i % 3) / 2f);
                Vector2 wanted = guide.At + new Vector2(MathF.Cos(phase) * reach, MathF.Sin(phase * 1.7f) * reach * 0.5f);
                guide.Velocity[i] = Vector2.Lerp(guide.Velocity[i], (wanted - guide.Fish[i]) * 0.16f, 0.12f);
                guide.Fish[i] += guide.Velocity[i];
            }
        }

        private static Vector2 PathAt(Guide guide, float along)
        {
            int next = Array.BinarySearch(guide.Along, along);
            next = Math.Clamp(next < 0 ? ~next : next, 1, guide.Path.Length - 1);
            float from = guide.Along[next - 1], span = Math.Max(guide.Along[next] - from, 0.01f);
            return Vector2.Lerp(guide.Path[next - 1], guide.Path[next], MathHelper.Clamp((along - from) / span, 0f, 1f));
        }

        #endregion

        #region Рисунок

        public override void PostDrawTiles()
        {
            if (Main.gameMenu || _guides.Count == 0)
                return;
            Main.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None,
                Main.Rasterizer, null, Main.GameViewMatrix.TransformationMatrix);
            foreach (Guide guide in _guides)
            {
                DrawDashes(guide);
                if (guide.Arrived && guide.SinceArrival > TrailFade)
                    continue;
                DrawTail(guide);
                float shown = guide.Arrived ? 1f - guide.SinceArrival / (float)TrailFade : Math.Min(1f, guide.Age / 24f);
                VerseShell_tile.Glow(Main.spriteBatch, guide.At - Main.screenPosition, 150f, VerseSong.SongColor * (0.3f * shown));
                for (int i = 0; i < FishCount; i++)
                    DrawFish(guide.Fish[i], guide.Velocity[i], guide.Age + i * 7, i % 3 == 0, shown);
            }
            Main.spriteBatch.End();
        }

        // Пунктир по всей пройденной дороге: по нему одна за другой к алтарю бегут волны
        private static void DrawDashes(Guide guide)
        {
            float shown = guide.Arrived ? Math.Min(1f, (TrailTicks - guide.SinceArrival) / (float)TrailFade) : 1f;
            for (float along = 0f; along < guide.Head; along += DashStep)
            {
                Vector2 at = PathAt(guide, along);
                if (!OnScreen(at))
                    continue;
                float flow = MathF.Pow(0.5f + 0.5f * MathF.Sin((along - guide.Age * DashSpeed) / DashFlow * MathHelper.TwoPi), 3f);
                Color color = VerseSong.SongColor * ((0.3f + 0.7f * flow) * shown);
                Dot(at, color, 2);
                if (flow > 0.35f)
                    Dot(at + new Vector2(2f, 0f), color, 2);
            }
        }

        // Две нити за косяком свиваются, как стебли
        private static void DrawTail(Guide guide)
        {
            float faded = guide.Arrived ? 1f - guide.SinceArrival / (float)TrailFade : 1f;
            for (float back = 0f; back < Math.Min(TailPx, guide.Head); back += TailStep)
            {
                float along = guide.Head - back, fade = (1f - back / TailPx) * faded;
                Vector2 at = PathAt(guide, along), normal = (PathAt(guide, along + 6f) - PathAt(guide, along - 6f)).SafeNormalize(Vector2.UnitX).RotatedBy(MathHelper.PiOver2);
                if (!OnScreen(at))
                    continue;
                float wave = MathF.Sin(along * 0.045f) * TailWave * Math.Min(1f, back / 60f);
                Dot(at + normal * wave, VerseSong.SongColor * (0.95f * fade), 2);
                Dot(at - normal * wave, VerseSong.SongColor * (0.65f * fade), 2);
            }
        }

        // Рыбка в десяток точек 2x2: тело, глаз, хвост ходит туда-сюда
        private static void DrawFish(Vector2 at, Vector2 velocity, int age, bool big, float shown)
        {
            int ahead = velocity.X < 0f ? -2 : 2, flick = age / 5 % 2 == 0 ? 2 : -2;
            Color body = new Color(190, 255, 246) * shown, shade = new Color(74, 176, 182) * shown;
            for (int k = big ? -2 : -1; k <= 1; k++)
            {
                Dot(at + new Vector2(k * ahead, 0f), body, 2);
                Dot(at + new Vector2(k * ahead, 2f), shade, 2);
            }
            if (big)
                Dot(at + new Vector2(0f, -2f), shade, 2);
            Dot(at + new Vector2(2 * ahead, 0f), Color.White * shown, 2);
            float tail = (big ? -3 : -2) * ahead;
            Dot(at + new Vector2(tail, 0f), shade, 2);
            Dot(at + new Vector2(tail - ahead, flick), body, 2);
        }

        private static bool OnScreen(Vector2 at)
            => at.X > Main.screenPosition.X - 20f && at.X < Main.screenPosition.X + Main.screenWidth + 20f
                && at.Y > Main.screenPosition.Y - 20f && at.Y < Main.screenPosition.Y + Main.screenHeight + 20f;

        // На пиксельной сетке мира
        private static void Dot(Vector2 at, Color color, int size)
        {
            at = new Vector2(MathF.Round(at.X / 2f), MathF.Round(at.Y / 2f)) * 2f - Main.screenPosition;
            Main.spriteBatch.Draw(SoAVfx.Quad, new Rectangle((int)MathF.Round(at.X), (int)MathF.Round(at.Y), size, size), color);
        }

        #endregion

        #region Дорога

        private const int Clearance = 5;                     // от стен держится подальше: столько клеток, если есть где
        private const int PointStep = 7, MaxPoints = 220;    // одна точка на столько клеток дороги
        private const float WallPrice = 1.6f;
        private const int StraightReach = 90;                // дальше этого, клеток, дорогу не спрямляем
        private const float AboveShell = 5f, AboveAltar = 5f;    // тайлов

        // Дорога по открытой воде от раковины к алтарю, точками. Пусто — не доплыть
        internal static List<Point> FindPath(int shell)
        {
            int side = NobodysShoreWorldData.InlandDir, edge = NobodysShoreWorldData.EdgeX;
            Point from = (VerseSystem.Shells[shell].Center - new Vector2(0f, AboveShell * 16f)).ToTileCoordinates();
            Point to = (VerseSystem.AltarCenter - new Vector2(0f, AboveAltar * 16f)).ToTileCoordinates();
            int reach = Math.Max(Math.Abs(from.X - edge), Math.Abs(to.X - edge)) + 90;
            int left = Math.Max(side > 0 ? edge : edge - reach, 10), right = Math.Min(side > 0 ? edge + reach : edge, Main.maxTilesX - 10);
            int top = Math.Max(NobodysShoreWorldData.ZoneBottomY[0] - 4, 10), bottom = Math.Min(NobodysShoreWorldData.ZoneBottomY[1] + 4, Main.maxTilesY - 10);
            int width = right - left, height = bottom - top;
            if (width <= 0 || height <= 0)
                return [];

            byte[] room = MeasureRoom(left, top, width, height);
            if (!Settle(ref from) || !Settle(ref to))
                return [];

            var cost = new float[width * height];
            var cameFrom = new int[width * height];
            Array.Fill(cost, float.MaxValue);
            var queue = new PriorityQueue<int, float>();
            int start = Index(from), finish = Index(to);
            (cost[start], cameFrom[start]) = (0f, -1);
            queue.Enqueue(start, 0f);
            while (queue.TryDequeue(out int at, out float spent) && at != finish)
            {
                if (spent > cost[at])
                    continue;
                int x = at % width, y = at / width;
                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= width || ny >= height || room[ny * width + nx] < 2)
                            continue;
                        float total = spent + (dx != 0 && dy != 0 ? 1.41f : 1f) * (1f + (Clearance - room[ny * width + nx]) * WallPrice);
                        if (total >= cost[ny * width + nx])
                            continue;
                        (cost[ny * width + nx], cameFrom[ny * width + nx]) = (total, at);
                        queue.Enqueue(ny * width + nx, total);
                    }
                }
            }
            if (cost[finish] == float.MaxValue)
                return [];

            var cells = new List<Point>();
            for (int at = finish; at >= 0; at = cameFrom[at])
                cells.Add(new Point(at % width + left, at / width + top));
            cells.Reverse();
            cells = Straighten(cells, spot => room[Index(spot)]);
            var path = new List<Point>();
            int step = Math.Max(PointStep, cells.Count / MaxPoints + 1);
            for (int i = 0; i < cells.Count - 1; i += step)
                path.Add(cells[i]);
            path.Add(cells[^1]);
            return path;

            int Index(Point at) => (at.Y - top) * width + at.X - left;

            // Над самой раковиной мог встать блок: берём ближайшее свободное место
            bool Settle(ref Point at)
            {
                for (int reachOut = 0; reachOut <= 12; reachOut++)
                {
                    for (int dx = -reachOut; dx <= reachOut; dx++)
                    {
                        for (int dy = -reachOut; dy <= reachOut; dy++)
                        {
                            var spot = new Point(at.X + dx, at.Y + dy);
                            if (spot.X < left || spot.X >= right || spot.Y < top || spot.Y >= bottom || room[Index(spot)] < 2)
                                continue;
                            at = spot;
                            return true;
                        }
                    }
                }
                return false;
            }
        }

        // По клеткам дорога ломается ступенями: сперва вся вверх, потом вся вбок. Тянем её прямыми отрезками там,
        // где на прямой не теснее, чем было
        private static List<Point> Straighten(List<Point> cells, Func<Point, byte> room)
        {
            var straight = new List<Point> { cells[0] };
            for (int from = 0; from < cells.Count - 1;)
            {
                int to = Math.Min(from + StraightReach, cells.Count - 1);
                while (to > from + 1 && !Clear(from, to))
                    to = Math.Max(from + 1, to - 4);
                int length = Length(cells[from], cells[to]);
                for (int i = 1; i <= length; i++)
                    straight.Add(Along(cells[from], cells[to], i, length));
                from = to;
            }
            return straight;

            bool Clear(int from, int to)
            {
                int narrow = Clearance;
                for (int i = from; i <= to; i++)
                    narrow = Math.Min(narrow, room(cells[i]));
                int length = Length(cells[from], cells[to]);
                for (int i = 1; i < length; i++)
                {
                    if (room(Along(cells[from], cells[to], i, length)) < narrow)
                        return false;
                }
                return true;
            }

            static int Length(Point a, Point b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

            static Point Along(Point a, Point b, int i, int length)
                => new(a.X + (int)MathF.Round((b.X - a.X) * i / (float)length), a.Y + (int)MathF.Round((b.Y - a.Y) * i / (float)length));
        }

        // Сколько клеток до ближайшего камня, не больше Clearance. 0 — сам камень
        private static byte[] MeasureRoom(int left, int top, int width, int height)
        {
            var room = new byte[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    bool border = x == 0 || y == 0 || x == width - 1 || y == height - 1;
                    room[y * width + x] = border || WorldGen.SolidTile(left + x, top + y) ? (byte)0 : (byte)Clearance;
                }
            }
            for (int y = 1; y < height - 1; y++)
            {
                for (int x = 1; x < width - 1; x++)
                    room[y * width + x] = (byte)Math.Min(room[y * width + x], 1 + Math.Min(Math.Min(room[(y - 1) * width + x], room[y * width + x - 1]),
                        Math.Min(room[(y - 1) * width + x - 1], room[(y - 1) * width + x + 1])));
            }
            for (int y = height - 2; y > 0; y--)
            {
                for (int x = width - 2; x > 0; x--)
                    room[y * width + x] = (byte)Math.Min(room[y * width + x], 1 + Math.Min(Math.Min(room[(y + 1) * width + x], room[y * width + x + 1]),
                        Math.Min(room[(y + 1) * width + x + 1], room[(y + 1) * width + x - 1])));
            }
            return room;
        }

        // Углы срезаются: рыбы не ходят по клеткам
        private static Vector2[] Smooth(List<Point> path)
        {
            var points = path.ConvertAll(point => point.ToWorldCoordinates());
            for (int pass = 0; pass < 2; pass++)
            {
                var next = new List<Vector2> { points[0] };
                for (int i = 0; i < points.Count - 1; i++)
                {
                    next.Add(Vector2.Lerp(points[i], points[i + 1], 0.25f));
                    next.Add(Vector2.Lerp(points[i], points[i + 1], 0.75f));
                }
                next.Add(points[^1]);
                points = next;
            }
            return points.ToArray();
        }

        #endregion
    }
}
