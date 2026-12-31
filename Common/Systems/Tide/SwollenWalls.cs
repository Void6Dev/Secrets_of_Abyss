using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Common.Utils;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Systems.Tide
{
    // Вздутая порода (SwollenStone_tile) от струи жемчужины лопается вся разом, волной от места удара, а через
    // полминуты нарастает снова такой же — от краёв к пробоине. Пока в проёме игрок, ждёт.
    // Считает сервер. Недорощенные стены лежат в сохранении мира и при входе встают на место
    public class SwollenWalls : ModSystem
    {
        private const int RegrowTicks = 30 * 60;
        private const int WaveTicks = 2;            // волна идёт на клетку за столько тиков
        private const int MaxCells = 600;
        private const int ClearancePx = 3 * 16;     // ближе к проёму игрока — не нарастает

        private static readonly Point[] Sides = [new(0, 1), new(-1, 0), new(1, 0), new(0, -1)];

        private record struct Cell(int X, int Y, byte Shape, int Step);     // Shape: 0–4 — скос, 5 — полублок; Step — очередь в волне

        private sealed class Wall(List<Cell> cells)
        {
            public readonly List<Cell> Cells = cells;   // по порядку волны
            public int Popped, Standing, Age;           // Standing — сколько уже наросло, с конца списка
        }

        private const byte HalfShape = 5;
        private const int KillNoItemAction = 4;     // действие пакета TileManipulation

        private static readonly List<Wall> _walls = [];

        private static int Type => ModContent.TileType<SwollenStone_tile>();

        public override void ClearWorld() => _walls.Clear();

        // Струя достала до породы в этой точке? Лопает её сервер, а ответ нужен и клиенту: струя там кончается
        public static bool Burst(Vector2 at)
        {
            Point center = at.ToTileCoordinates();
            for (int x = center.X - 1; x <= center.X + 1; x++)
            {
                for (int y = center.Y - 1; y <= center.Y + 1; y++)
                {
                    if (!Swollen(x, y))
                        continue;
                    if (Main.netMode != NetmodeID.MultiplayerClient)
                        _walls.Add(new Wall(Connected(new Point(x, y))));
                    return true;
                }
            }
            return false;
        }

        private static bool Swollen(int x, int y)
            => WorldGen.InWorld(x, y, 3) && Main.tile[x, y].HasTile && Main.tile[x, y].TileType == Type;

        private static List<Cell> Connected(Point from)
        {
            var cells = new List<Cell>();
            var seen = new HashSet<Point> { from };
            var queue = new Queue<(Point At, int Step)>();
            queue.Enqueue((from, 0));
            while (queue.Count > 0 && cells.Count < MaxCells)
            {
                (Point at, int step) = queue.Dequeue();
                Tile tile = Main.tile[at.X, at.Y];
                cells.Add(new Cell(at.X, at.Y, tile.IsHalfBlock ? HalfShape : (byte)tile.Slope, step));
                foreach (Point side in Sides)
                {
                    Point next = at + side;
                    if (Swollen(next.X, next.Y) && seen.Add(next))
                        queue.Enqueue((next, step + 1));
                }
            }
            return cells;
        }

        public override void PostUpdateWorld()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            for (int i = _walls.Count - 1; i >= 0; i--)
            {
                Wall wall = _walls[i];
                if (wall.Popped < wall.Cells.Count)
                    Pop(wall);
                else if (wall.Age >= RegrowTicks && (wall.Standing > 0 || !Occupied(wall)))
                    Regrow(wall);
                wall.Age++;
                if (wall.Standing == wall.Cells.Count)
                    _walls.RemoveAt(i);
            }
        }

        private static void Pop(Wall wall)
        {
            while (wall.Popped < wall.Cells.Count && wall.Cells[wall.Popped].Step * WaveTicks <= wall.Age)
            {
                Cell cell = wall.Cells[wall.Popped++];
                if (!Swollen(cell.X, cell.Y))
                    continue;
                Break(cell, noItem: true);
            }
        }

        private static void Break(Cell cell, bool noItem)
        {
            WorldGen.KillTile(cell.X, cell.Y, noItem: noItem);
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.TileManipulation, -1, -1, null, noItem ? KillNoItemAction : 0, cell.X, cell.Y);
        }

        // Одно кольцо волны за WaveTicks, начиная с дальнего от пробоины
        private static void Regrow(Wall wall)
        {
            if (wall.Age % WaveTicks != 0)
                return;
            int step = wall.Cells[^(wall.Standing + 1)].Step;
            while (wall.Standing < wall.Cells.Count && wall.Cells[^(wall.Standing + 1)].Step == step)
            {
                Cell cell = wall.Cells[^(++wall.Standing)];
                // Водоросль или факел стену не удержат
                if (Main.tile[cell.X, cell.Y].HasTile && !Main.tileSolid[Main.tile[cell.X, cell.Y].TileType])
                    Break(cell, noItem: false);
                if (!Place(cell))
                    continue;
                WorldGen.SquareTileFrame(cell.X, cell.Y);
                SwollenStone_tile.SpawnGrowth(cell.X, cell.Y);
                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendTileSquare(-1, cell.X, cell.Y);
            }
        }

        // Место занято твёрдым чужим блоком — его и оставляем
        private static bool Place(Cell cell)
        {
            Tile tile = Main.tile[cell.X, cell.Y];
            if (tile.HasTile)
                return false;
            tile.HasTile = true;
            tile.TileType = (ushort)Type;
            tile.IsHalfBlock = cell.Shape == HalfShape;
            tile.Slope = cell.Shape == HalfShape ? SlopeType.Solid : (SlopeType)cell.Shape;
            tile.LiquidAmount = 0;
            return true;
        }

        private static bool Occupied(Wall wall)
        {
            foreach (Cell cell in wall.Cells)
                if (PlayerSpace.Occupied(new Rectangle(cell.X * 16, cell.Y * 16, 16, 16), ClearancePx))
                    return true;
            return false;
        }

        public override void SaveWorldData(TagCompound tag)
        {
            var cells = new List<int>();
            foreach (Wall wall in _walls)
                foreach (Cell cell in wall.Cells)
                    cells.AddRange([cell.X, cell.Y, cell.Shape]);
            if (cells.Count > 0)
                tag["swollenCells"] = cells;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            IList<int> cells = tag.GetList<int>("swollenCells");
            for (int i = 0; i + 2 < cells.Count; i += 3)
                if (WorldGen.InWorld(cells[i], cells[i + 1], 3))
                    Place(new Cell(cells[i], cells[i + 1], (byte)cells[i + 2], 0));
        }
    }
}
