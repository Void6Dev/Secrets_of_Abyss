using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems.BlackForest;
using SoADev.Content.Biomes;

namespace SoADev.Common.Systems.Tide
{
    // Вода ниже первой печати стоит под давлением и занимает любую пустоту, до которой достаёт, — и вверх тоже.
    // Генератор заливает зоны II–V целиком, но объём воды в игре конечен: каждый выкопанный или взорванный блок
    // забирал её себе, и под сводами Чёрного леса навсегда оставались сухие купола. Здесь она прибывает: пустая
    // клетка рядом с полной наполняется, за ней соседняя — волной. Заживают и карманы в уже созданных мирах.
    //
    // Воздух колоколов не трогает. В пробитую стенку чаши море уходит, как и раньше: выше пробоины вода
    // не прибывает, иначе через одну дыру она затопила бы все пещеры мира.
    // Считает сервер. Клиент сам заливает только то, что вскопано на его глазах: ждать ответа сервера —
    // значит секунду смотреть на сухую дыру посреди моря
    public class DeepWater : ModSystem
    {
        private const int WaveTicks = 2;               // волна идёт на клетку за столько тиков
        private const int MaxWave = 3000;              // клеток за шаг волны
        private const int ScanHalfWidth = 110, ScanHalfHeight = 75;    // вокруг каждого игрока, с запасом за край кадра
        private const int ScanTicks = 30;              // за столько тиков область просматривается целиком
        private const int BreachTicks = 60;
        private const int BreachSearch = 3000;         // клеток от пробоины до воды
        private const byte Full = 255, SourceAmount = 250;
        private const float BubblePx = 1400f;
        private static readonly Color BubbleColor = new(150, 190, 205);

        private static readonly Point[] Sides = [new(0, 1), new(-1, 0), new(1, 0), new(0, -1)];

        private static List<Point> _wave = [], _next = [];
        private static int _breachY;                   // ниже этой строки вода прибывает; int.MinValue — стенка цела

        private static bool Works => NobodysShoreWorldData.HasBounds && NobodysShoreWorldData.HasExactFootprint;

        public override void ClearWorld()
        {
            _wave.Clear();
            _next.Clear();
            _breachY = int.MinValue;
        }

        public override void PostUpdateWorld()
        {
            if (Main.netMode != NetmodeID.MultiplayerClient)
                Update();
        }

        // На клиенте PostUpdateWorld не зовётся
        public override void PostUpdatePlayers()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                Update();
        }

        private static void Update()
        {
            if (!Works)
                return;
            uint tick = Main.GameUpdateCount;
            if (tick % BreachTicks == 0)
                _breachY = FindBreach();
            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                foreach (Player player in Main.ActivePlayers)
                    Scan(player.Center.ToTileCoordinates(), (int)(tick % ScanTicks));
            }
            if (tick % WaveTicks == 0 && _next.Count > 0)
                Spread();
        }

        // Блок исчез: клетка наполнится на ближайшем шаге волны
        internal static void Opened(int x, int y)
        {
            if (Works && NobodysShoreWorldData.BelowPort(x, y))
                _next.Add(new Point(x, y));
        }

        private static void Scan(Point center, int part)
        {
            int top = center.Y - ScanHalfHeight, rows = ScanHalfHeight * 2 + 1;
            int left = Math.Max(center.X - ScanHalfWidth, 10), right = Math.Min(center.X + ScanHalfWidth, Main.maxTilesX - 11);
            int from = Math.Max(top + rows * part / ScanTicks, NobodysShoreWorldData.ZoneBottomY[0]);
            int to = Math.Min(top + rows * (part + 1) / ScanTicks, Main.maxTilesY - 10);
            for (int y = from; y < to; y++)
            {
                for (int x = left; x <= right; x++)
                {
                    if (Lacks(x, y) && HasSource(x, y))
                        _next.Add(new Point(x, y));
                }
            }
        }

        private static void Spread()
        {
            (_wave, _next) = (_next, _wave);
            _next.Clear();
            for (int i = 0; i < _wave.Count; i++)
            {
                (int x, int y) = (_wave[i].X, _wave[i].Y);
                if (!Lacks(x, y) || !HasSource(x, y))
                    continue;
                if (i >= MaxWave)
                {
                    _next.Add(_wave[i]);
                    continue;
                }
                Fill(x, y);
                foreach (Point side in Sides)
                {
                    if (Lacks(x + side.X, y + side.Y))
                        _next.Add(new Point(x + side.X, y + side.Y));
                }
            }
        }

        private static void Fill(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            bool wasDry = tile.LiquidAmount < Full / 2;
            tile.LiquidType = LiquidID.Water;
            tile.LiquidAmount = Full;
            if (Main.netMode == NetmodeID.Server)
                Liquid.NetSendLiquid(x, y);
            if (Main.dedServ || !wasDry || !Main.rand.NextBool(3))
                return;
            var at = new Vector2(x * 16f + 8f, y * 16f + 8f);
            if (Main.LocalPlayer.WithinRange(at, BubblePx))
                SoAParticles.SpawnBubble(at + Main.rand.NextVector2Circular(6f, 6f), new Vector2(Main.rand.NextFloatDirection() * 0.6f, -Main.rand.NextFloat(0.6f, 1.6f)),
                    Main.rand.NextFloat(3f, 6f), BubbleColor, 60);
        }

        // Пустая или обмелевшая клетка под печатью, где воде место
        private static bool Lacks(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            return tile.LiquidAmount < Full && y > _breachY && (tile.LiquidAmount == 0 || tile.LiquidType == LiquidID.Water) && IsOpen(tile)
                && NobodysShoreWorldData.BelowPort(x, y) && !BlackForestSystem.InBell(x, y);
        }

        private static bool HasSource(int x, int y)
        {
            foreach (Point side in Sides)
            {
                Tile tile = Main.tile[x + side.X, y + side.Y];
                if (tile.LiquidAmount >= SourceAmount && tile.LiquidType == LiquidID.Water && IsOpen(tile))
                    return true;
            }
            return false;
        }

        private static bool IsOpen(Tile tile)
            => !tile.HasUnactuatedTile || !Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType];

        #region Пробоина

        // Самая нижняя клетка, через которую море уходит за стенку чаши
        private static int FindBreach()
        {
            int top = NobodysShoreWorldData.ZoneBottomY[0] + 1, bottom = NobodysShoreWorldData.ZoneBottomY[^1] + 24;
            for (int y = Math.Min(bottom, Main.maxTilesY - 12); y >= top; y--)
            {
                int edge = EdgeAt(y), above = EdgeAt(y - 1);
                if (OpenAt(edge, y) && OpenAt(edge + 1, y) && Leaks(edge, y))
                    return y;
                // Стенка наклонная: наружу выходят и через потолок или пол строки
                for (int offset = Math.Min(edge, above) + 1; offset <= Math.Max(edge, above); offset++)
                {
                    if (OpenAt(offset, y) && OpenAt(offset, y - 1) && Leaks(offset, edge > above ? y : y - 1))
                        return y;
                }
            }
            return int.MinValue;
        }

        private static int EdgeAt(int y)
            => NobodysShoreWorldData.InlandEdge[Math.Clamp(y - NobodysShoreWorldData.InlandEdgeTopY, 0, NobodysShoreWorldData.InlandEdge.Length - 1)];

        private static int ToX(int offset) => NobodysShoreWorldData.EdgeX + offset * NobodysShoreWorldData.InlandDir;

        private static bool OpenAt(int offset, int y)
        {
            int x = ToX(offset);
            return WorldGen.InWorld(x, y, 10) && IsOpen(Main.tile[x, y]);
        }

        // Есть ли от этой клетки ход к воде. Сухой ход, который до моря не дошёл, — не пробоина
        private static bool Leaks(int offset, int y)
        {
            var from = new Point(ToX(offset), y);
            var seen = new HashSet<Point> { from };
            var queue = new Queue<Point>();
            queue.Enqueue(from);
            while (queue.Count > 0)
            {
                Point at = queue.Dequeue();
                if (Main.tile[at.X, at.Y].LiquidAmount > 0 || seen.Count > BreachSearch)
                    return true;
                foreach (Point side in Sides)
                {
                    var next = new Point(at.X + side.X, at.Y + side.Y);
                    if (WorldGen.InWorld(next.X, next.Y, 10) && NobodysShoreWorldData.BelowPort(next.X, next.Y) && IsOpen(Main.tile[next.X, next.Y]) && seen.Add(next))
                        queue.Enqueue(next);
                }
            }
            return false;
        }

        #endregion
    }

    public class DeepWaterTiles : GlobalTile
    {
        public override void KillTile(int i, int j, int type, ref bool fail, ref bool effectOnly, ref bool noItem)
        {
            if (!fail && !effectOnly && !WorldGen.gen && Main.tileSolid[type])
                DeepWater.Opened(i, j);
        }
    }
}
