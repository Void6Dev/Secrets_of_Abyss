using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.ObjectData;
using SoADev.Common.Systems.CloakArena;
using SoADev.Common.Utils;
using SoADev.Content.Items.Tools;
using SoADev.Content.Tiles;
using SoADev.Content.Walls;

namespace SoADev.Common.Systems.PocketRoom
{
    // Комнаты Карманной пустоты. Сумка разворачивает вокруг игрока комнату 12x8 (с рамкой 14x10):
    // то, что было на этом месте, уходит в запись мира, а на его месте встаёт комната из сумки.
    // Свернуть — комната (блоки, сундуки, таблички, жители) уходит обратно в сумку, место
    // возвращается в точности как было. Запись хранится в мире, пока комната развёрнута.
    // Раскрытие и сворачивание делает сервер (в одиночной игре — сама игра), клиент только просит.
    public class PocketRoomSystem : ModSystem
    {
        public const int Width = 14;            // 12 внутри + рамка
        public const int Height = 10;           // 8 внутри + рамка
        private const int WorldMargin = 24;
        private const float RequestRange = 40 * 16;   // раскрыть можно только вокруг себя

        public sealed class Room
        {
            public Guid Bag;
            public Rectangle Area;
            public TagCompound Original;        // только на сервере / в одиночной игре
        }

        private static readonly List<Room> _rooms = new();
        public static IReadOnlyList<Room> Rooms => _rooms;

        public static Room Find(Guid bag) => bag == Guid.Empty ? null : _rooms.Find(r => r.Bag == bag);

        public static Guid WorldId => Main.ActiveWorldFileData?.UniqueId ?? Guid.Empty;

        // Комната встаёт вокруг игрока: пол рамки — ряд под ногами, игрок посередине
        public static Rectangle AreaAround(Player player)
        {
            int cx = (int)(player.Center.X / 16f);
            int floor = (int)((player.Bottom.Y + 2f) / 16f);
            return new Rectangle(cx - Width / 2, floor - (Height - 1), Width, Height);
        }

        // --- Проверка места ---
        // bad — клетки, из-за которых нельзя (их подсветит отказ). Нельзя: край мира, чужая
        // комната, запертое (дом в деревне, корабль, печати, святилища), подземелье до Скелетрона,
        // храм до Плантеры, алтари, сферы, пилоны; объект, разрезанный краем комнаты; дерево,
        // растущее на крыше; сундук, который сейчас кто-то смотрит.
        public static bool CanOpen(Rectangle area, List<Point> bad)
        {
            var marks = bad ?? new List<Point>();
            marks.Clear();

            if (area.X < WorldMargin || area.Y < WorldMargin
                || area.Right > Main.maxTilesX - WorldMargin || area.Bottom > Main.maxTilesY - WorldMargin)
            {
                for (int x = area.X; x < area.Right; x++)
                    for (int y = area.Y; y < area.Bottom; y++)
                        marks.Add(new Point(x, y));
                return false;
            }

            foreach (Room room in _rooms)
            {
                Rectangle overlap = Rectangle.Intersect(room.Area, area);
                for (int x = overlap.X; x < overlap.Right; x++)
                    for (int y = overlap.Y; y < overlap.Bottom; y++)
                        marks.Add(new Point(x, y));
            }

            for (int x = area.X; x < area.Right; x++)
            {
                for (int y = area.Y; y < area.Bottom; y++)
                {
                    bool edge = x == area.X || y == area.Y || x == area.Right - 1 || y == area.Bottom - 1;
                    if (Locked(x, y) || edge && Cut(x, y, area))
                        marks.Add(new Point(x, y));
                }

                // Дерево, кактус или бамбук на крыше: рамка заменит землю под ним — свалится целиком
                Tile above = Main.tile[x, area.Y - 1];
                if (above.HasTile && TreeLike(above.TileType))
                    marks.Add(new Point(x, area.Y - 1));
            }

            for (int c = 0; c < Main.maxChests; c++)
            {
                Chest chest = Main.chest[c];
                if (chest != null && area.Contains(chest.x, chest.y) && Chest.UsingChest(c) != -1)
                    marks.Add(new Point(chest.x, chest.y));
            }
            return marks.Count == 0;
        }

        private static bool Locked(int x, int y)
        {
            if (CloakArenaLocks.Locked(x, y))       // арена исчезнет вместе с боем, и комната с ней
                return true;
            if (VillageLockSystem.LockedAt(x, y) != null
                || SunkenShipSystem.LockAt(x, y, false) != SunkenShipSystem.Lock.None
                || SunkenShipSystem.LockAt(x, y, true) != SunkenShipSystem.Lock.None)
                return true;

            Tile tile = Main.tile[x, y];
            if (tile.WallType != WallID.None)
            {
                if (Main.wallDungeon[tile.WallType] && !NPC.downedBoss3)
                    return true;
                if (tile.WallType == WallID.LihzahrdBrickUnsafe && !NPC.downedPlantBoss)
                    return true;
            }
            if (!tile.HasTile)
                return false;

            int type = tile.TileType;
            if (type is TileID.DemonAltar or TileID.ShadowOrbs or TileID.LihzahrdAltar or TileID.Larva
                or TileID.PlanteraBulb or TileID.TeleportationPylon)
                return true;
            if (Main.tileDungeon[type] && !NPC.downedBoss3)
                return true;
            if (type == TileID.LihzahrdBrick && !NPC.downedPlantBoss)
                return true;

            bool damaged = false;
            return !TileLoader.CanKillTile(x, y, type, ref damaged);
        }

        // Объект на краю, часть которого осталась бы снаружи
        private static bool Cut(int x, int y, Rectangle area)
        {
            Tile tile = Main.tile[x, y];
            if (!tile.HasTile)
                return false;

            int type = tile.TileType;
            if (TreeLike(type))
            {
                foreach (Point d in Neighbours)
                {
                    int nx = x + d.X, ny = y + d.Y;
                    if (!area.Contains(nx, ny) && Main.tile[nx, ny].HasTile && TreeLike(Main.tile[nx, ny].TileType))
                        return true;
                }
                return false;
            }

            if (!Main.tileFrameImportant[type])
                return false;
            TileObjectData data = TileObjectData.GetTileData(tile);
            if (data == null || data.Width == 1 && data.Height == 1)
                return false;
            Point16 topLeft = TileObjectData.TopLeft(x, y);
            return !area.Contains(new Rectangle(topLeft.X, topLeft.Y, data.Width, data.Height));
        }

        private static readonly Point[] Neighbours = { new(-1, 0), new(1, 0), new(0, -1), new(0, 1) };

        private static bool TreeLike(int type)
            => TileID.Sets.IsATreeTrunk[type] || TileID.Sets.TreeSapling[type]
            || type is TileID.Cactus or TileID.Bamboo or TileID.MushroomTrees;

        // --- Раскрыть / свернуть (сервер или одиночная игра) ---

        public static bool Open(Guid bag, Rectangle area, TagCompound room, List<Point> bad)
        {
            if (bag == Guid.Empty || Find(bag) != null || !CanOpen(area, bad))
                return false;

            ClearDependents(area);
            TagCompound original = PocketSnapshot.Take(area);
            if (!PocketSnapshot.Put(room ?? FreshRoom(), area))
            {
                PocketSnapshot.Put(original, area);   // снимок в сумке повреждён — место как было
                return false;
            }

            _rooms.Add(new Room { Bag = bag, Area = area, Original = original });
            if (room != null)
                RestoreResidents(room.GetList<TagCompound>("npcs"), area);
            Unstick(area);
            SyncWorld();
            return true;
        }

        public static TagCompound Close(Guid bag)
        {
            Room record = Find(bag);
            if (record == null)
                return null;

            Rectangle area = record.Area;
            List<TagCompound> residents = StashResidents(area);
            TagCompound room = PocketSnapshot.Take(area);
            room["npcs"] = residents;

            if (record.Original == null || !PocketSnapshot.Put(record.Original, area))
                ClearArea(area);   // запись места потеряна: лучше пустота, чем вторая копия комнаты
            _rooms.Remove(record);
            Unstick(area);
            SyncWorld();
            return room;
        }

        public static TagCompound FreshRoom()
        {
            var data = new StructureData(Width, Height) { TilesFramed = false };
            int masonry = ModContent.TileType<VoidMasonry>();
            int wall = ModContent.WallType<VoidMasonryWall>();
            for (int x = 0; x < Width; x++)
            {
                for (int y = 0; y < Height; y++)
                {
                    int idx = data.Index(x, y);
                    bool frame = x == 0 || y == 0 || x == Width - 1 || y == Height - 1;
                    // стена только внутри: под рамкой её край торчал бы наружу тёмной каймой
                    data.TileTypes[idx] = frame ? masonry : StructureData.NoType;
                    data.WallTypes[idx] = frame ? StructureData.NoType : wall;
                }
            }
            return new TagCompound { ["s"] = StructureIO.ToTag(data) };
        }

        // Мелочь, державшаяся за то, что заменит рамка: трава на крыше, лианы и сталактиты под полом.
        // Без этого перерисовка краёв срубила бы её с выпадением; убираем тихо — это не вещи
        private static void ClearDependents(Rectangle area)
        {
            for (int x = area.X; x < area.Right; x++)
            {
                Tile top = Main.tile[x, area.Y - 1];
                if (top.HasTile && Main.tileCut[top.TileType] && top.TileType != TileID.Pots
                    && SingleCell(top))
                    top.ClearTile();

                for (int y = area.Bottom; y < area.Bottom + 40 && WorldGen.InWorld(x, y, 2); y++)
                {
                    Tile below = Main.tile[x, y];
                    if (!below.HasTile || !(TileID.Sets.IsVine[below.TileType] || below.TileType == TileID.Stalactite))
                        break;
                    below.ClearTile();
                }
            }
        }

        private static bool SingleCell(Tile tile)
        {
            TileObjectData data = TileObjectData.GetTileData(tile);
            return data == null || data.Width == 1 && data.Height == 1;
        }

        private static void ClearArea(Rectangle area)
        {
            for (int x = area.X; x < area.Right; x++)
            {
                for (int y = area.Y; y < area.Bottom; y++)
                {
                    Tile tile = Main.tile[x, y];
                    tile.ClearEverything();
                }
            }
            WorldGen.RangeFrame(area.X, area.Y, area.Right, area.Bottom);
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendTileSquare(-1, area.X - 1, area.Y - 1, area.Width + 2, area.Height + 2);
        }

        // --- Жители ---
        // Житель, чей дом в комнате, уходит вместе с ней. Ванильный спавн может тем временем
        // поселить такого же где-то ещё — при раскрытии забираем его обратно (жители уникальны
        // по типу), а если его нет — заводим нового с прежним именем.

        private static List<TagCompound> StashResidents(Rectangle area)
        {
            var list = new List<TagCompound>();
            foreach (NPC npc in Main.npc)
            {
                if (!npc.active || !npc.townNPC || npc.homeless || !area.Contains(npc.homeTileX, npc.homeTileY))
                    continue;

                list.Add(new TagCompound
                {
                    ["type"] = npc.type < NPCID.Count ? "v:" + npc.type : "m:" + NPCLoader.GetNPC(npc.type).FullName,
                    ["name"] = npc.GivenName ?? "",
                    ["variant"] = npc.townNpcVariationIndex,
                    ["hx"] = npc.homeTileX - area.X,
                    ["hy"] = npc.homeTileY - area.Y,
                });

                npc.active = false;
                npc.netSkip = -1;
                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.SyncNPC, -1, -1, null, npc.whoAmI);
            }
            return list;
        }

        private static void RestoreResidents(IList<TagCompound> list, Rectangle area)
        {
            foreach (TagCompound t in list)
            {
                int type = ResolveNpc(t.GetString("type"));
                if (type <= 0)
                    continue;

                int hx = area.X + t.GetInt("hx"), hy = area.Y + t.GetInt("hy");
                NPC npc = Main.npc.FirstOrDefault(n => n.active && n.type == type);
                if (npc == null)
                {
                    int index = NPC.NewNPC(new EntitySource_WorldEvent(), hx * 16 + 8, hy * 16, type);
                    if (index < 0 || index >= Main.maxNPCs)
                        continue;
                    npc = Main.npc[index];
                    npc.townNpcVariationIndex = t.GetInt("variant");
                }
                else
                {
                    npc.position = new Vector2(hx * 16 + 8 - npc.width / 2f, hy * 16 - npc.height);
                    npc.velocity = Vector2.Zero;
                }

                string name = t.GetString("name");
                if (!string.IsNullOrEmpty(name))
                    npc.GivenName = name;
                npc.homeTileX = hx;
                npc.homeTileY = hy;
                npc.homeless = false;
                npc.netUpdate = true;
                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.UniqueTownNPCInfoSyncRequest, -1, -1, null, npc.whoAmI);   // имя и облик
            }
        }

        private static int ResolveNpc(string key)
        {
            if (key.StartsWith("v:"))
                return int.TryParse(key[2..], out int id) && id > 0 && id < NPCID.Count ? id : 0;
            return key.StartsWith("m:") && ModContent.TryFind(key[2..], out ModNPC modNpc) ? modNpc.Type : 0;
        }

        // Игрок, оставшийся в камне (свернул комнату, стоя в ней), поднимается до первого
        // свободного места над собой
        private static void Unstick(Rectangle area)
        {
            Rectangle zone = new(area.X * 16 - 16, area.Y * 16 - 16, area.Width * 16 + 32, area.Height * 16 + 32);
            foreach (Player player in Main.player)
            {
                if (!player.active || player.dead || !player.Hitbox.Intersects(zone)
                    || !Collision.SolidCollision(player.position, player.width, player.height))
                    continue;

                for (int up = 1; up <= 80; up++)
                {
                    Vector2 pos = player.position - new Vector2(0f, up * 16);
                    if (pos.Y < 16 * WorldMargin)
                        break;
                    if (Collision.SolidCollision(pos, player.width, player.height) || Collision.LavaCollision(pos, player.width, player.height))
                        continue;
                    player.Teleport(pos, TeleportationStyleID.RodOfDiscord);
                    if (Main.netMode == NetmodeID.Server)
                        NetMessage.SendData(MessageID.TeleportEntity, -1, -1, null, 0, player.whoAmI, pos.X, pos.Y, TeleportationStyleID.RodOfDiscord);
                    break;
                }
            }
        }

        private static void SyncWorld()
        {
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.WorldData);
        }

        // --- Мир ---

        public override void ClearWorld() => _rooms.Clear();

        public override void SaveWorldData(TagCompound tag)
        {
            if (_rooms.Count == 0)
                return;
            tag["pocketRooms"] = _rooms.Select(r => new TagCompound
            {
                ["bag"] = r.Bag.ToString(),
                ["x"] = r.Area.X,
                ["y"] = r.Area.Y,
                ["orig"] = r.Original,
            }).ToList();
        }

        public override void LoadWorldData(TagCompound tag)
        {
            _rooms.Clear();
            foreach (TagCompound t in tag.GetList<TagCompound>("pocketRooms"))
            {
                if (!Guid.TryParse(t.GetString("bag"), out Guid bag))
                    continue;
                _rooms.Add(new Room
                {
                    Bag = bag,
                    Area = new Rectangle(t.GetInt("x"), t.GetInt("y"), Width, Height),
                    Original = t.GetCompound("orig"),
                });
            }
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.Write((byte)_rooms.Count);
            foreach (Room room in _rooms)
            {
                writer.Write(room.Bag.ToByteArray());
                writer.Write((short)room.Area.X);
                writer.Write((short)room.Area.Y);
            }
        }

        public override void NetReceive(BinaryReader reader)
        {
            _rooms.Clear();
            int count = reader.ReadByte();
            for (int i = 0; i < count; i++)
            {
                var bag = new Guid(reader.ReadBytes(16));
                int x = reader.ReadInt16(), y = reader.ReadInt16();
                _rooms.Add(new Room { Bag = bag, Area = new Rectangle(x, y, Width, Height) });
            }
        }

        // --- Сеть ---
        // Клиент просит (PocketOpen / PocketClose), сервер делает и отвечает владельцу PocketResult

        public enum Result : byte { Opened, Closed, Refused, Failed }

        internal static void RequestOpen(Guid bag, Rectangle area, TagCompound room)
        {
            byte[] bytes = room == null ? Array.Empty<byte>() : PocketSnapshot.ToBytes(room);
            ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
            packet.Write((byte)SoAPacketType.PocketOpen);
            packet.Write(bag.ToByteArray());
            packet.Write((short)area.X);
            packet.Write((short)area.Y);
            packet.Write(bytes.Length);
            packet.Write(bytes);
            packet.Send();
        }

        internal static void RequestClose(Guid bag)
        {
            ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
            packet.Write((byte)SoAPacketType.PocketClose);
            packet.Write(bag.ToByteArray());
            packet.Send();
        }

        internal static void HandlePacket(SoAPacketType type, BinaryReader reader, int whoAmI)
        {
            switch (type)
            {
                case SoAPacketType.PocketOpen when Main.netMode == NetmodeID.Server:
                {
                    var bag = new Guid(reader.ReadBytes(16));
                    var area = new Rectangle(reader.ReadInt16(), reader.ReadInt16(), Width, Height);
                    byte[] bytes = reader.ReadBytes(reader.ReadInt32());
                    TagCompound room = bytes.Length > 0 ? PocketSnapshot.FromBytes(bytes) : null;
                    var bad = new List<Point>();
                    Player player = Main.player[whoAmI];
                    bool near = player.active && player.Distance(area.Center.ToWorldCoordinates()) < RequestRange;
                    if (near && Open(bag, area, room, bad))
                        SendResult(whoAmI, Result.Opened, bag, area, null, null);
                    else
                        SendResult(whoAmI, Result.Refused, bag, area, null, bad);
                    break;
                }
                case SoAPacketType.PocketClose when Main.netMode == NetmodeID.Server:
                {
                    var bag = new Guid(reader.ReadBytes(16));
                    Rectangle area = Find(bag)?.Area ?? Rectangle.Empty;
                    TagCompound room = Close(bag);
                    SendResult(whoAmI, room != null ? Result.Closed : Result.Failed, bag, area, room, null);
                    break;
                }
                case SoAPacketType.PocketResult when Main.netMode == NetmodeID.MultiplayerClient:
                {
                    var result = (Result)reader.ReadByte();
                    var bag = new Guid(reader.ReadBytes(16));
                    var area = new Rectangle(reader.ReadInt16(), reader.ReadInt16(), Width, Height);
                    TagCompound room = null;
                    List<Point> bad = null;
                    if (result == Result.Closed)
                        room = PocketSnapshot.FromBytes(reader.ReadBytes(reader.ReadInt32()));
                    else if (result == Result.Refused)
                    {
                        int count = reader.ReadInt16();
                        bad = new List<Point>(count);
                        for (int i = 0; i < count; i++)
                            bad.Add(new Point(reader.ReadInt16(), reader.ReadInt16()));
                    }
                    PocketVoid.ApplyResult(Main.LocalPlayer, result, bag, area, room, bad);
                    break;
                }
            }
        }

        private static void SendResult(int to, Result result, Guid bag, Rectangle area, TagCompound room, List<Point> bad)
        {
            ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
            packet.Write((byte)SoAPacketType.PocketResult);
            packet.Write((byte)result);
            packet.Write(bag.ToByteArray());
            packet.Write((short)area.X);
            packet.Write((short)area.Y);
            if (result == Result.Closed)
            {
                byte[] bytes = PocketSnapshot.ToBytes(room);
                packet.Write(bytes.Length);
                packet.Write(bytes);
            }
            else if (result == Result.Refused)
            {
                int count = Math.Min(bad?.Count ?? 0, 400);
                packet.Write((short)count);
                for (int i = 0; i < count; i++)
                {
                    packet.Write((short)bad[i].X);
                    packet.Write((short)bad[i].Y);
                }
            }
            packet.Send(to);
        }
    }
}
