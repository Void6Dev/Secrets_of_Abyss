using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using Terraria.ModLoader;
using Terraria.WorldBuilding;
using SoADev.Common.Utils;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Common.Systems
{
    // Комната с проклятым черепом: отдельный зал сбоку от данжа, из того же кирпича.
    // Из ванильного коридора к нему ведёт ход с дверью, посередине ступенчатый помост.
    //
    // Комната строится сразу после ванильного данжа: дальше игра сама обходит её стороной,
    // как и остальной данж, и раскидывает по ней горшки. Череп ставит SkullPlacePass в конце,
    // чтобы его не сломали поздние пассы
    public class SkullRoomPass : GenPass
    {
        private const int HalfWidth = 21;
        private const int Height = 18;
        private const int CornerCut = 6;              // верхние углы зала срезаны ступеньками
        private const int ShellThickness = 5;

        private const int CorridorHeight = 4;
        private const int CorridorShell = 4;
        private const int MinCorridor = 8;
        private const int MaxCorridor = 60;
        private const int CorridorStep = 2;
        private const int HallScan = 45;              // сколько идти по ванильному коридору до его стены
        private const int FloorScan = 30;

        private const int Tries = 30000;
        private const int EnoughSites = 60;
        private const int SpikyRounds = 4;            // сколько раз искать место среди шипов
        private const int SpikeReach = 3;             // шипы торчат из стены не дальше
        private const float DeepShare = 0.5f;         // сначала ищем в нижней половине данжа
        private const float ShallowCost = 30f;        // во сколько тайлов хода обходится место у самого верха
        private const int BelowSurface = 20;
        private const int AboveUnderworld = 220;
        private const int AboveArchive = 380;         // ниже этой строки Calamity ставит в данж свой архив и чужих построек не обходит
        private const int EdgeMargin = 60;

        private const int DungeonDoorStyle = 13;
        private const int ChandelierOffset = 11;
        private const int PillarFrom = 14, PillarTo = 15;
        private const int NicheHalfWidth = 4, NicheHeight = 12;
        private static readonly int[] DaisHalfWidths = [8, 5, 2];

        private static int LowestRow => Main.maxTilesY - (ModLoader.HasMod("CalamityMod") ? AboveArchive : AboveUnderworld);

        // Кирпич данжа этого мира и стены к нему
        private readonly record struct Masonry(ushort Brick, ushort Wall, ushort Slab, ushort Tile, int Chandelier);

        // Ход начинается в столбце MouthX и идёт в сторону Dir, FloorY — общий пол хода и зала
        private readonly record struct Site(int MouthX, int FloorY, int Dir, int CorridorLength)
        {
            public int CenterX => MouthX + Dir * (CorridorLength + HalfWidth);
            public Rectangle Inner => new(CenterX - HalfWidth, FloorY - Height, HalfWidth * 2 + 1, Height);
        }

        public SkullRoomPass(string name, float loadWeight) : base(name, loadWeight)
        {
        }

        protected override void ApplyPass(GenerationProgress progress, GameConfiguration configuration)
        {
            progress.Message = Terraria.Localization.Language.GetTextValue("Mods.SoADev.WorldGen.Skull");

            int bottom = Math.Min(GenVars.dMaxY, LowestRow);
            int top = Math.Min((int)Main.worldSurface + BelowSurface, bottom - 1);
            int deepTop = bottom - (int)((bottom - top) * DeepShare);

            // В мире «for the worthy» шипов втрое больше, и чистой стены может не найтись: тогда годится и утыканная
            bool found = TryFindSite(deepTop, bottom, false, out Site site) || TryFindSite(top, bottom, false, out site);
            bool spikes = !found;
            for (int round = 0; round < SpikyRounds && !found; round++)
                found = TryFindSite(top, bottom, true, out site);
            if (!found)
            {
                ModContent.GetInstance<SoADev>().Logger.Warn("SkullRoom: no place next to the dungeon");
                return;
            }

            if (spikes)
                ClearSpikes(site);
            Build(site, MasonryOf(Main.tile[site.MouthX, site.FloorY].TileType));
            Rectangle shell = site.Inner;
            shell.Inflate(ShellThickness, ShellThickness);
            GenVars.structures?.AddProtectedStructure(shell);
            SkullRoomSystem.Room = site.Inner;
        }

        // Верхний ряд помоста посередине зала: на нём стоит череп
        internal static Point SkullFloor(Rectangle room) => new(room.X + room.Width / 2, room.Bottom - DaisHalfWidths.Length);

        #region Поиск места

        // Ближе к данжу и глубже — лучше
        private static bool TryFindSite(int top, int bottom, bool spikes, out Site best)
        {
            best = default;
            float leastCost = float.MaxValue;
            for (int attempt = 0, found = 0; attempt < Tries && found < EnoughSites; attempt++)
            {
                int x = WorldGen.genRand.Next(GenVars.dMinX, GenVars.dMaxX);
                int y = WorldGen.genRand.Next(top, bottom);
                int dir = WorldGen.genRand.NextBool() ? 1 : -1;
                if (!TryFindMouth(x, y, dir, spikes, out Point mouth) || !TryFitRoom(mouth, dir, out Site site))
                    continue;

                found++;
                float cost = site.CorridorLength + ShallowCost * (bottom - site.FloorY) / Math.Max(1, bottom - top);
                if (cost >= leastCost)
                    continue;
                leastCost = cost;
                best = site;
            }
            return leastCost != float.MaxValue;
        }

        // От случайной точки данжа вниз до пола, потом вбок до глухой стены
        private static bool TryFindMouth(int x, int y, int dir, bool spikes, out Point mouth)
        {
            mouth = default;
            if (!IsDungeonAir(x, y))
                return false;

            int limit = y + FloorScan;
            while (y < limit && IsDungeonAir(x, y))
                y++;

            for (int step = 0; step < HallScan; step++, x += dir)
            {
                if (!IsDungeonBrick(x, y))
                    return false;
                if (IsHallOpen(x, y - 1, spikes))
                    continue;

                for (int h = 1; h <= CorridorHeight; h++)
                {
                    if (!IsDungeonBrick(x, y - h) || !IsHallOpen(x - dir, y - h, spikes))
                        return false;
                }
                mouth = new Point(x, y);
                return true;
            }
            return false;
        }

        private static bool TryFitRoom(Point mouth, int dir, out Site site)
        {
            site = default;
            for (int length = 0; length <= MaxCorridor; length++)
            {
                if (length >= MinCorridor && length % CorridorStep == 0)
                {
                    site = new Site(mouth.X, mouth.Y, dir, length);
                    if (IsRoomFree(site.Inner))
                        return true;
                }

                int x = mouth.X + dir * length;
                for (int y = mouth.Y - CorridorHeight - CorridorShell; y < mouth.Y + CorridorShell; y++)
                {
                    if (!IsFree(x, y))
                        return false;
                }
            }
            return false;
        }

        private static bool IsRoomFree(Rectangle inner)
        {
            Rectangle outer = inner;
            outer.Inflate(ShellThickness, ShellThickness);
            if (outer.Left < EdgeMargin || outer.Right > Main.maxTilesX - EdgeMargin
                || outer.Top < Main.worldSurface || outer.Bottom > LowestRow
                || outer.Intersects(GenVars.UndergroundDesertLocation))
                return false;

            for (int x = outer.Left; x < outer.Right; x++)
            {
                for (int y = outer.Top; y < outer.Bottom; y++)
                {
                    if (!IsFree(x, y))
                        return false;
                }
            }
            return true;
        }

        // Стены ванильных комнат задевать можно, их пустоту, шипы и мебель нельзя
        private static bool IsFree(int x, int y)
        {
            if (!GenTiles.InBounds(x, y))
                return false;

            Tile tile = Main.tile[x, y];
            if (!tile.HasTile)
                return !Main.wallDungeon[tile.WallType];
            return !Main.tileFrameImportant[tile.TileType] && tile.TileType != TileID.Spikes
                && tile.TileType != GenVars.crackedType;
        }

        private static bool IsDungeonAir(int x, int y)
            => GenTiles.InBounds(x, y) && !Main.tile[x, y].HasTile && Main.wallDungeon[Main.tile[x, y].WallType];

        private static bool IsHallOpen(int x, int y, bool spikes) => IsDungeonAir(x, y) || spikes && IsSpike(x, y);

        private static bool IsSpike(int x, int y)
            => GenTiles.InBounds(x, y) && Main.tile[x, y].HasTile && Main.tile[x, y].TileType == TileID.Spikes
                && Main.wallDungeon[Main.tile[x, y].WallType];

        private static bool IsDungeonBrick(int x, int y)
            => GenTiles.InBounds(x, y) && Main.tile[x, y].HasTile && Main.tileDungeon[Main.tile[x, y].TileType];

        #endregion

        #region Постройка

        private static Masonry MasonryOf(ushort brick) => brick switch
        {
            TileID.GreenDungeonBrick => new(brick, WallID.GreenDungeonUnsafe, WallID.GreenDungeonSlabUnsafe,
                WallID.GreenDungeonTileUnsafe, 28),
            TileID.PinkDungeonBrick => new(brick, WallID.PinkDungeonUnsafe, WallID.PinkDungeonSlabUnsafe,
                WallID.PinkDungeonTileUnsafe, 29),
            _ => new(brick, WallID.BlueDungeonUnsafe, WallID.BlueDungeonSlabUnsafe, WallID.BlueDungeonTileUnsafe, 27)
        };

        private static void Build(Site site, Masonry masonry)
        {
            BuildCorridor(site, masonry);
            BuildRoom(site, masonry);

            // Дверь посередине стены зала. Проём над ней закрыт: дверь на тайл ниже хода
            int doorX = site.MouthX + site.Dir * (site.CorridorLength - ShellThickness / 2 - 1);
            GenTiles.PlaceSolid(doorX, site.FloorY - CorridorHeight, masonry.Brick);
            WorldGen.PlaceDoor(doorX, site.FloorY - 2, TileID.ClosedDoor, DungeonDoorStyle);

            foreach (int side in new[] { -1, 1 })
                WorldGen.PlaceChand(site.CenterX + side * ChandelierOffset, site.Inner.Top, TileID.Chandeliers, masonry.Chandelier);
        }

        // Шипы перед проёмом убираем, иначе вход остался бы закрыт
        private static void ClearSpikes(Site site)
        {
            for (int back = 1; back <= SpikeReach; back++)
            {
                int x = site.MouthX - site.Dir * back;
                for (int h = 1; h <= CorridorHeight; h++)
                {
                    if (IsSpike(x, site.FloorY - h))
                        GenTiles.Clear(x, site.FloorY - h);
                }
            }
        }

        private static void BuildCorridor(Site site, Masonry masonry)
        {
            for (int step = 0; step < site.CorridorLength; step++)
            {
                int x = site.MouthX + site.Dir * step;
                for (int y = site.FloorY - CorridorHeight - CorridorShell; y < site.FloorY + CorridorShell; y++)
                {
                    bool open = y < site.FloorY && y >= site.FloorY - CorridorHeight;
                    PlaceMasonry(x, y, masonry, open, masonry.Wall);
                }
            }
        }

        private static void BuildRoom(Site site, Masonry masonry)
        {
            Rectangle inner = site.Inner;
            for (int x = inner.Left - ShellThickness; x < inner.Right + ShellThickness; x++)
            {
                for (int y = inner.Top - ShellThickness; y < inner.Bottom + ShellThickness; y++)
                {
                    // Проём хода уже вырезан, стена зала его не закрывает
                    bool inCorridor = !inner.Contains(x, y) && IsDungeonAir(x, y);
                    if (inCorridor)
                        continue;

                    int side = Math.Abs(x - site.CenterX);
                    int up = site.FloorY - 1 - y;
                    bool open = side <= HalfWidth && up >= 0 && up < Height
                        && HalfWidth - side + (Height - 1 - up) >= CornerCut && !IsDais(side, up);
                    PlaceMasonry(x, y, masonry, open, WallAt(side, up, masonry));
                }
            }
        }

        private static bool IsDais(int side, int up) => up < DaisHalfWidths.Length && side <= DaisHalfWidths[up];

        // За черепом ниша из плитки, по бокам колонны из плит
        private static ushort WallAt(int side, int up, Masonry masonry)
        {
            if (side >= PillarFrom && side <= PillarTo || side == NicheHalfWidth + 1 && up <= NicheHeight)
                return masonry.Slab;
            if (side <= NicheHalfWidth && up <= NicheHeight)
                return up == NicheHeight ? masonry.Slab : masonry.Tile;
            return masonry.Wall;
        }

        private static void PlaceMasonry(int x, int y, Masonry masonry, bool open, ushort wall)
        {
            if (open)
                GenTiles.Clear(x, y, wall);
            else
            {
                GenTiles.PlaceSolid(x, y, masonry.Brick);
                GenTiles.SetWall(x, y, wall);
            }
        }

        #endregion
    }

    // Ставит череп на помост, когда мир уже готов
    public class SkullPlacePass : GenPass
    {
        private const int Size = CursedSkull_tile.Size;

        public SkullPlacePass(string name, float loadWeight) : base(name, loadWeight)
        {
        }

        protected override void ApplyPass(GenerationProgress progress, GameConfiguration configuration)
        {
            Rectangle room = SkullRoomSystem.Room;
            if (room == Rectangle.Empty)
                return;

            Point floor = SkullRoomPass.SkullFloor(room);
            ushort brick = Main.tile[floor.X, floor.Y + 1].TileType;
            for (int x = floor.X - Size / 2; x <= floor.X + Size / 2; x++)
            {
                for (int y = floor.Y - Size; y < floor.Y; y++)
                {
                    if (Main.tile[x, y].HasTile)
                        WorldGen.KillTile(x, y, noItem: true);
                    GenTiles.Clear(x, y);
                }

                // Сглаживание мира могло скосить край помоста
                if (!GenTiles.IsSolid(x, floor.Y))
                    GenTiles.PlaceSolid(x, floor.Y, brick);
                WorldGen.SlopeTile(x, floor.Y);
            }

            ushort skull = (ushort)ModContent.TileType<CursedSkull_tile>();
            WorldGen.PlaceTile(floor.X, floor.Y - 1, skull, mute: true, forced: true);
            if (Main.tile[floor.X, floor.Y - 1].TileType != skull)
                ModContent.GetInstance<SoADev>().Logger.Warn($"SkullRoom: the skull did not fit at {floor}");
        }
    }
}
