using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Что мешает драться здесь. Флаги, а не «да/нет»: по ним видно причину (/soacrab arena)
    [Flags]
    internal enum ArenaFlaw
    {
        None = 0,
        NoFloor = 1,        // под ногами нет пола (висит, тонет)
        Flooded = 2,        // пол под водой
        Narrow = 4,         // не хватает длины пола
        Cramped = 8,        // низкий потолок или стены над полом
        ThinGround = 16,    // под полом нет толщи: подкопу негде идти
        Uneven = 32,        // слишком большой перепад высот
        Hazard = 64,        // лава на площадке
        Galleon = 128,      // это затонувший галеон
    }

    internal readonly record struct ArenaReport(ArenaFlaw Flaws, int FloorX, int FloorY, int Left, int Right)
    {
        public bool Suitable => Flaws == ArenaFlaw.None;

        // Центр пола в мире, на уровне его поверхности
        public Vector2 FloorWorld => new(FloorX * 16f + 8f, FloorY * 16f);
    }

    // Годится ли площадка для боя с королём. Только чтение тайлов; вызывает сервер (или одиночная игра),
    // на клиенте карта известна не вся. Числа взяты из самих атак, а не на глаз:
    //   • туша 260×200 px (17×13 тайлов);
    //   • прыжок: 15²/(2·0.45) = 250 px вверх + высота туши = 450 px = 28 тайлов потолка в центре;
    //   • подкоп: 220 px вглубь = 14 тайлов толщи, иначе идти негде;
    //   • свита встаёт в ±200 px от короля и ещё ходит: 16 тайлов пола с короткой стороны;
    //   • приливная стена стартует за 760 px, рывок проходит 390 px, игроку нужно куда отступать:
    //     длинная сторона 48 тайлов, а всего не меньше 76.
    // Вода с короткой стороны — не беда: бой и так построен у берега (ярость гонит в море,
    // большая волна финала идёт с него), король плавает. Беда — это вода под ногами.
    internal static class CrabArena
    {
        internal const int MaxReach = 72;          // дальше по полу не ходим: хватит и этого
        private const int MinLongSide = 48;
        private const int MinShortSide = 16;
        private const int MinTotal = 76;
        private const int CoreHalfWidth = 20;      // в этих пределах потолок обязан быть полным
        private const int CoreHeadroom = 30;       // прыжок и вылет
        private const int FlankHeadroom = 12;      // по краям хватит на игрока и короткие волны
        private const int MaxFlankLowColumns = 4;  // столько низких столбцов по краям прощается (дерево, куст блоков)
        private const int GroundDepthRows = 20;    // сколько рядов под полом смотрим
        private const int GroundSolidRows = 13;    // из них твёрдых нужно столько
        private const int MaxStep = 3;             // перепад между соседними столбцами: дальше — это уже стена
        private const int MaxRelief = 18;          // по всей площадке
        private const int MaxPuddle = 3;           // столбцов воды подряд, через которые пол ещё считается общим
        private const int PlayerHeightTiles = 3;
        private const int FloorProbeRows = 30;     // как глубоко под ногами ищем пол

        private const int SearchStep = 6;
        internal const int SearchTiles = 1500;     // поиск суши: от края океана можно пройти почти весь Ничей берег
        private const int WorldMargin = 60;

        // ---------- ТАЙЛЫ ----------

        private static bool Blocking(int x, int y)
        {
            Tile t = Main.tile[x, y];
            return t.HasUnactuatedTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];
        }

        private static bool FloorTile(int x, int y)
        {
            Tile t = Main.tile[x, y];
            return t.HasUnactuatedTile && (Main.tileSolid[t.TileType] || Main.tileSolidTop[t.TileType]);
        }

        private static bool Standable(int x, int y)
        {
            if (!FloorTile(x, y))
                return false;
            for (int i = 1; i <= PlayerHeightTiles; i++)
            {
                if (Blocking(x, y - i))
                    return false;
            }
            return true;
        }

        private static bool Wet(int x, int y) => Main.tile[x, y].LiquidAmount >= 64;

        private static bool Lava(int x, int y)
        {
            Tile t = Main.tile[x, y];
            return t.LiquidAmount > 0 && t.LiquidType == LiquidID.Lava;
        }

        private static bool InWorld(int x, int y)
            => x >= WorldMargin && x < Main.maxTilesX - WorldMargin && y >= 10 && y < Main.maxTilesY - 10;

        // Пол в столбце рядом с соседним: сверху вниз в пределах шага
        internal static int FloorNear(int x, int fromY, int reach = MaxStep)
        {
            for (int y = fromY - reach; y <= fromY + reach; y++)
            {
                if (InWorld(x, y) && Standable(x, y))
                    return y;
            }
            return -1;
        }

        // Пол под игроком. Стоя на тайле, Bottom ровно на его верхней кромке
        internal static bool FloorUnder(Player player, out Point floor)
        {
            int x = (int)(player.Center.X / 16f);
            int top = (int)(player.Bottom.Y / 16f) - 1;
            for (int y = top; y <= top + FloorProbeRows; y++)
            {
                if (InWorld(x, y) && Standable(x, y))
                {
                    floor = new Point(x, y);
                    return true;
                }
            }
            floor = default;
            return false;
        }

        // Первый сверху пол в столбце (поверхность мира, без пещер)
        private static int SurfaceFloor(int x)
        {
            int bottom = Math.Min((int)Main.worldSurface + 40, Main.maxTilesY - 20);
            for (int y = 40; y < bottom; y++)
            {
                if (InWorld(x, y) && Standable(x, y))
                    return y;
            }
            return -1;
        }

        // ---------- ОЦЕНКА ----------

        internal static ArenaReport Evaluate(int floorX, int floorY)
        {
            ArenaFlaw flaws = ArenaFlaw.None;
            Span<int> floors = stackalloc int[MaxReach * 2 + 1];
            floors[MaxReach] = floorY;

            int left = Walk(floorX, floorY, -1, floors, ref flaws);
            int right = Walk(floorX, floorY, 1, floors, ref flaws);

            if (Wet(floorX, floorY - 1) || Wet(floorX, floorY - 3))
                flaws |= ArenaFlaw.Flooded;
            if (left + right < MinTotal || Math.Max(left, right) < MinLongSide || Math.Min(left, right) < MinShortSide)
                flaws |= ArenaFlaw.Narrow;

            int minFloor = floorY, maxFloor = floorY;
            int lowFlankColumns = 0;
            int depthSamples = 0, thinSamples = 0;
            for (int i = -left; i <= right; i++)
            {
                int y = floors[MaxReach + i];
                minFloor = Math.Min(minFloor, y);
                maxFloor = Math.Max(maxFloor, y);
                int x = floorX + i;

                bool core = Math.Abs(i) <= CoreHalfWidth;
                if (i % 3 == 0 || core)
                {
                    int needed = core ? CoreHeadroom : FlankHeadroom;
                    int clear = 0;
                    while (clear < needed && y - 1 - clear > 10 && !Blocking(x, y - 1 - clear))
                    {
                        if (Lava(x, y - 1 - clear))
                            flaws |= ArenaFlaw.Hazard;
                        clear++;
                    }
                    if (clear < needed)
                    {
                        if (core)
                            flaws |= ArenaFlaw.Cramped;
                        else
                            lowFlankColumns++;
                    }
                }

                if (i % 6 == 0)
                {
                    depthSamples++;
                    int solid = 0;
                    for (int row = 1; row <= GroundDepthRows && y + row < Main.maxTilesY - 10; row++)
                    {
                        if (Blocking(x, y + row))
                            solid++;
                    }
                    if (solid < GroundSolidRows)
                        thinSamples++;
                }
            }

            if (lowFlankColumns > MaxFlankLowColumns)
                flaws |= ArenaFlaw.Cramped;
            if (thinSamples * 3 > depthSamples)
                flaws |= ArenaFlaw.ThinGround;
            if (maxFloor - minFloor > MaxRelief)
                flaws |= ArenaFlaw.Uneven;

            return new ArenaReport(flaws, floorX, floorY, left, right);
        }

        // Идёт по полу от центра, пока он продолжается. Возвращает последний сухой столбец
        private static int Walk(int x, int y, int dir, Span<int> floors, ref ArenaFlaw flaws)
        {
            int lastDry = 0, wetRun = 0;
            for (int i = 1; i <= MaxReach; i++)
            {
                int nx = x + dir * i;
                int ny = FloorNear(nx, y);
                if (ny < 0)
                    break;
                if (Lava(nx, ny - 1))
                    flaws |= ArenaFlaw.Hazard;

                if (Wet(nx, ny - 1))
                {
                    if (++wetRun > MaxPuddle)
                        break;
                }
                else
                {
                    wetRun = 0;
                    lastDry = i;
                }
                floors[MaxReach + dir * i] = ny;
                y = ny;
            }
            return lastDry;
        }

        // ---------- ПОИСК ----------

        // Ближайшая годная суша по поверхности мира. Чаще всего это суша у края Ничьего берега
        internal static bool FindLand(Point origin, out ArenaReport site)
        {
            for (int d = 0; d <= SearchTiles; d += SearchStep)
            {
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    if (d == 0 && sign < 0)
                        continue;
                    int x = origin.X + sign * d;
                    if (x < WorldMargin || x >= Main.maxTilesX - WorldMargin)
                        continue;
                    int floor = SurfaceFloor(x);
                    if (floor < 0 || Wet(x, floor - 1))
                        continue;

                    ArenaReport report = Evaluate(x, floor);
                    if (!report.Suitable)
                        continue;
                    site = Recentre(report);
                    return true;
                }
            }
            site = default;
            return false;
        }

        // Найденный столбец может лежать у самого края площадки: ставим центр на её середину
        private static ArenaReport Recentre(ArenaReport report)
        {
            int shift = (report.Right - report.Left) / 2;
            if (shift == 0)
                return report;

            int x = report.FloorX + shift;
            int y = FloorAlong(report.FloorX, report.FloorY, shift);
            if (y < 0)
                return report;
            ArenaReport centred = Evaluate(x, y);
            return centred.Suitable ? centred : report;
        }

        // Пол на расстоянии shift столбцов от точки, идём шагами (пол может подниматься и падать)
        private static int FloorAlong(int x, int y, int shift)
        {
            int dir = Math.Sign(shift);
            for (int i = 1; i <= Math.Abs(shift); i++)
            {
                y = FloorNear(x + dir * i, y);
                if (y < 0)
                    return -1;
            }
            return y;
        }

        // Точка на полу в px: для персонажей, жемчужины и места выхода короля
        internal static bool PointOnFloor(ArenaReport site, float worldX, out Vector2 point)
        {
            int shift = (int)(worldX / 16f) - site.FloorX;
            int y = FloorAlong(site.FloorX, site.FloorY, Math.Clamp(shift, -site.Left, site.Right));
            if (y < 0)
            {
                point = default;
                return false;
            }
            point = new Vector2(worldX, y * 16f);
            return true;
        }

        // Сухой ли пол там, где король собирается выйти из-под земли
        internal static bool DryGroundAt(ArenaReport site, float worldX)
        {
            int tile = (int)(worldX / 16f);
            int shift = tile - site.FloorX;
            if (shift < -site.Left || shift > site.Right)
                return false;
            int y = FloorAlong(site.FloorX, site.FloorY, shift);
            return y >= 0 && !Wet(tile, y - 1);
        }

        // ---------- ГАЛЕОН ----------

        // Галеон стоит под водой и уже поэтому не годится. Отдельный признак нужен только ради
        // ответа «ты на корабле»: плотный корпус из его досок и обшивки, а не случайные брёвна и скалы
        private const int GalleonScanRadius = 14;
        private const int GalleonHullTiles = 40;

        internal static bool InGalleon(Point floor)
        {
            int count = 0;
            for (int x = floor.X - GalleonScanRadius; x <= floor.X + GalleonScanRadius; x++)
            {
                for (int y = floor.Y - GalleonScanRadius; y <= floor.Y + GalleonScanRadius; y++)
                {
                    if (!InWorld(x, y))
                        continue;
                    Tile t = Main.tile[x, y];
                    if (t.HasTile && (t.TileType is TileID.Cloud or TileID.RichMahogany or TileID.Shadewood or TileID.BorealWood)
                        && ++count >= GalleonHullTiles)
                        return true;
                }
            }
            return false;
        }
    }
}
