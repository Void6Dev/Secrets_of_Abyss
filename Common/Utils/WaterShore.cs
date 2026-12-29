using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;

namespace SoADev.Common.Utils
{
    // Берег: где открытая вода и куда из неё можно выбраться — на землю или на настил.
    // Нужен тварям, которые выходят из воды и уходят в неё (утонувшие жители, тягун, староста)
    public static class WaterShore
    {
        private const int SearchUp = 22;        // тайлов вверх и вниз от точки, где ищем поверхность
        private const int SearchDown = 30;
        private const int MinDepth = 3;         // лужа — не вода
        private const int LandReach = 10;       // до берега или мостков прыгают не дальше
        private const int LandAbove = 9;
        private const int LandBelow = 3;
        private const int OverWaterPenalty = 8; // мостки над водой хуже берега на столько тайлов
        private const int UnderfootTiles = 24;

        public struct Site
        {
            public Vector2 Water;   // точка на поверхности воды
            public Vector2 Land;    // куда встать: низ ног
        }

        public static bool IsWater(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            return tile.LiquidAmount > 0 && tile.LiquidType == LiquidID.Water;
        }

        public static bool BlocksFall(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            return tile.HasUnactuatedTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];
        }

        // Встать можно и на платформу
        public static bool Standable(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            return tile.HasUnactuatedTile && (Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType]);
        }

        // Открытая вода в столбце: над поверхностью не блок (иначе это карман под землёй),
        // глубина от minDepth. topY — тайл поверхности
        public static bool TryGetSurface(int x, int y0, int up, int down, out int topY, int minDepth = MinDepth)
        {
            int run = 0;
            bool open = false;
            topY = 0;
            for (int y = y0 - up; y <= y0 + down; y++)
            {
                if (!WorldGen.InWorld(x, y, 2) || !IsWater(x, y))
                {
                    run = 0;
                    continue;
                }
                if (run == 0)
                {
                    open = !BlocksFall(x, y - 1);
                    topY = y;
                }
                run++;
                if (open && run >= minDepth)
                    return true;
            }
            return false;
        }

        // Поверхность воды в мировых координатах с учётом уровня в верхнем тайле
        public static Vector2 SurfacePoint(int x, int topY)
            => new(x * 16f + 8f, topY * 16f + 16f - Main.tile[x, topY].LiquidAmount / 16f);

        // Ближайший к around столбец воды в minTiles..maxTiles по горизонтали
        public static bool TryFindWater(Vector2 around, int minTiles, int maxTiles, out Vector2 surface)
        {
            Point at = around.ToTileCoordinates();
            for (int d = minTiles; d <= maxTiles; d++)
            {
                int first = Main.rand.NextBool() ? 1 : -1;
                for (int k = 0; k < 2; k++)
                {
                    int x = at.X + (k == 0 ? first : -first) * d;
                    if (!TryGetSurface(x, at.Y, SearchUp, SearchDown, out int top))
                        continue;
                    surface = SurfacePoint(x, top);
                    return true;
                }
            }
            surface = default;
            return false;
        }

        // Столбец воды, рядом с которым есть куда выбраться телу width×height тайлов
        public static bool TryFindSite(Vector2 around, int minTiles, int maxTiles, int width, int height, out Site site)
        {
            Point at = around.ToTileCoordinates();
            int start = Main.rand.Next(minTiles, (minTiles + maxTiles) / 2 + 1);
            int span = maxTiles - minTiles + 1;
            for (int i = 0; i < span; i++)
            {
                int d = minTiles + (start - minTiles + i) % span;
                int first = Main.rand.NextBool() ? 1 : -1;
                for (int k = 0; k < 2; k++)
                {
                    int x = at.X + (k == 0 ? first : -first) * d;
                    if (TryGetSurface(x, at.Y, SearchUp, SearchDown, out int top)
                        && TryFindLand(x, top, at.X, minTiles / 2, width, height, out Vector2 land))
                    {
                        site = new Site { Water = SurfacePoint(x, top), Land = land };
                        return true;
                    }
                }
            }
            site = default;
            return false;
        }

        // Ближние столбцы и сторона, где цель; берег лучше мостков. Ближе gap тайлов к цели не встаёт
        private static bool TryFindLand(int waterX, int waterTop, int towardX, int gap, int width, int height, out Vector2 land)
        {
            int side = towardX >= waterX ? 1 : -1;
            int best = int.MaxValue;
            land = default;
            for (int d = 0; d <= LandReach && d < best; d++)
            {
                for (int k = 0; k < 2; k++)
                {
                    int x = waterX + (k == 0 ? side : -side) * d;
                    if (Math.Abs(x - towardX) < gap)
                        continue;
                    for (int y = waterTop - LandAbove; y <= waterTop + LandBelow; y++)
                    {
                        if (!Fits(x, y, width, height))
                            continue;
                        int score = d + (WaterUnder(x, y) ? OverWaterPenalty : 0);
                        if (score < best)
                        {
                            best = score;
                            land = new Vector2(x * 16f + 8f, y * 16f);
                        }
                        break;
                    }
                }
            }
            return best < int.MaxValue;
        }

        private static bool WaterUnder(int x, int floorY)
        {
            for (int y = floorY + 1; y < floorY + UnderfootTiles && WorldGen.InWorld(x, y, 2); y++)
            {
                if (IsWater(x, y))
                    return true;
                if (BlocksFall(x, y))
                    return false;
            }
            return false;
        }

        // Тело width×height тайлов стоит на тайле (x, floorY): пол есть, место над ним свободно и сухо
        public static bool Fits(int x, int floorY, int width, int height)
        {
            if (!WorldGen.InWorld(x, floorY, 10) || !Standable(x, floorY))
                return false;
            int left = x - width / 2;
            for (int i = left; i < left + width; i++)
            {
                for (int y = floorY - height; y < floorY; y++)
                {
                    if (BlocksFall(i, y))
                        return false;
                }
            }
            return Main.tile[x, floorY - 1].LiquidAmount == 0;
        }

        // Куда встать возле точки: ближайший по высоте подходящий пол. false — вокруг сплошной камень или пустота
        public static bool TryFindFloor(Vector2 around, int width, int height, int reachX, int up, int down, out Vector2 floor)
        {
            Point at = around.ToTileCoordinates();
            for (int dx = 0; dx <= reachX; dx++)
            {
                for (int k = 0; k < 2; k++)
                {
                    int x = at.X + (k == 0 ? dx : -dx);
                    for (int dy = 0; dy <= down + up; dy++)
                    {
                        int y = dy <= down ? at.Y + dy : at.Y - (dy - down);
                        if (!Fits(x, y, width, height))
                            continue;
                        floor = new Vector2(x * 16f + 8f, y * 16f);
                        return true;
                    }
                }
            }
            floor = default;
            return false;
        }
    }

    // Прыжок по заданной дуге: откуда, куда, за сколько тиков и на какую высоту. Одинаков у сервера
    // и клиентов, стен не замечает — выпрыгнуть из-под мостков или перелететь хижину можно всегда
    public struct ArcHop
    {
        public Vector2 From;    // низ ног
        public Vector2 To;
        public float Height;
        public int Ticks;

        public readonly Vector2 At(float tick)
        {
            float t = MathHelper.Clamp(tick / Ticks, 0f, 1f);
            Vector2 p = Vector2.Lerp(From, To, t);
            p.Y -= 4f * Height * t * (1f - t);
            return p;
        }

        // Поставить NPC в точку дуги. Скорость — для анимации и наклона, само движение делаем мы
        public readonly void Move(NPC npc, float tick)
        {
            Vector2 next = At(tick);
            npc.velocity = next - npc.Bottom;
            npc.Bottom = next;
            npc.position -= npc.velocity;   // ваниль после AI прибавит скорость
        }

        public readonly void Write(System.IO.BinaryWriter writer)
        {
            writer.WriteVector2(From);
            writer.WriteVector2(To);
            writer.Write(Height);
            writer.Write((byte)Ticks);
        }

        public static ArcHop Read(System.IO.BinaryReader reader) => new()
        {
            From = reader.ReadVector2(),
            To = reader.ReadVector2(),
            Height = reader.ReadSingle(),
            Ticks = reader.ReadByte()
        };
    }
}
