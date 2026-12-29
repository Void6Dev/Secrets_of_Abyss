using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.TideOcean;
using SoADev.Common.Utils;
using SoADev.Content.Items.Consumables.Keys;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Common.Systems
{
    // Затонувший корабль после генерации: где он лежит, какие клетки его, где каюта капитана.
    //
    // Пока Король-краб жив, корабль не ломается: ни киркой, ни молотом, ни взрывом. Каюта капитана
    // закрыта отдельно: единственный вход в неё — люк снизу, он заперт, пока кто-нибудь не
    // откроет его ключом (CaptainsKey). До этого стены каюты тоже не ломаются, и после краба.
    //
    // Мир хранит только угол постройки, отражение и флаг «каюта открыта». Сами клетки корабля,
    // люк и каюта каждый раз пересчитываются из Assets/Structures/sunken_ship.str: так их не надо
    // ни сохранять, ни слать по сети
    public class SunkenShipSystem : ModSystem
    {
        public const string StructureName = "sunken_ship";

        // Каюта = воздух над люком (заливка) и всё в CabinShell клетках вокруг него: так
        // и стены каюты, и мебель внутри (до неё достаёт кирка сквозь стену) под замком
        private const int CabinShell = 2;
        private const int CabinMaxCells = 1500;   // заливка вытекла наружу — каюты нет
        private const int RefuseCooldown = 20;

        public static bool Placed { get; private set; }
        public static Point Origin { get; private set; }
        public static bool Mirrored { get; private set; }
        public static bool CabinUnlocked { get; private set; }

        public static Rectangle Area { get; private set; }
        public static Point[] Hatch { get; private set; } = Array.Empty<Point>();
        public static Rectangle CabinArea { get; private set; }

        // Индекс x * h + y внутри Area
        private static bool[] _shipTiles;
        private static bool[] _shipWalls;
        private static bool[] _hull;       // всё, что внутри обводов: и пустые клетки трюма
        private static bool[] _cabin;      // каюта вместе со стенами
        private static bool[] _cabinAir;   // только воздух внутри неё

        private static uint _lastRefuse;

        public enum Lock
        {
            None,
            Crab,    // корабль держится, пока жив король
            Cabin,   // каюта заперта до ключа
        }

        public override void ClearWorld()
        {
            Placed = false;
            Origin = Point.Zero;
            Mirrored = false;
            CabinUnlocked = false;
            Forget();
        }

        public override void SaveWorldData(TagCompound tag)
        {
            if (!Placed)
                return;
            tag["shipX"] = Origin.X;
            tag["shipY"] = Origin.Y;
            tag["shipMirror"] = Mirrored;
            if (CabinUnlocked)
                tag["cabinUnlocked"] = true;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            Placed = tag.ContainsKey("shipX");
            if (Placed)
            {
                Origin = new Point(tag.GetInt("shipX"), tag.GetInt("shipY"));
                Mirrored = tag.GetBool("shipMirror");
            }
            CabinUnlocked = tag.ContainsKey("cabinUnlocked");
            Rebuild();
            if (!Area.IsEmpty)
                CoralArchPass.RemoveFromShip(Area);
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.Write(Placed);
            writer.Write(Origin.X);
            writer.Write(Origin.Y);
            writer.Write(Mirrored);
            writer.Write(CabinUnlocked);
        }

        public override void NetReceive(BinaryReader reader)
        {
            bool placed = reader.ReadBoolean();
            var origin = new Point(reader.ReadInt32(), reader.ReadInt32());
            bool mirrored = reader.ReadBoolean();
            CabinUnlocked = reader.ReadBoolean();
            // Данные мира приходят часто — пересчитываем клетки, только если корабль другой
            if (placed != Placed || origin != Origin || mirrored != Mirrored || _shipTiles == null)
            {
                Placed = placed;
                Origin = origin;
                Mirrored = mirrored;
                Rebuild();
            }
        }

        // Пасс генерации поставил корабль
        internal static void Register(Point topLeft, bool mirror)
        {
            Placed = true;
            Origin = topLeft;
            Mirrored = mirror;
            CabinUnlocked = false;
            Rebuild();
        }

        private static void Forget()
        {
            _shipTiles = _shipWalls = _hull = _cabin = _cabinAir = null;
            Area = Rectangle.Empty;
            CabinArea = Rectangle.Empty;
            Hatch = Array.Empty<Point>();
        }

        private static void Rebuild()
        {
            Forget();
            if (!Placed)
                return;

            StructureData data = StructureIO.Load(ModContent.GetInstance<SoADev>(), StructureName);
            if (data == null)
                return;

            int w = data.Width, h = data.Height;
            Area = new Rectangle(Origin.X, Origin.Y, w, h);
            _shipTiles = new bool[w * h];
            _shipWalls = new bool[w * h];
            _hull = new bool[w * h];

            var hatch = new List<Point>();
            for (int dx = 0; dx < w; dx++)
            {
                for (int dy = 0; dy < h; dy++)
                {
                    int idx = data.Index(dx, dy);
                    if (!data.InStructure(idx))
                        continue;
                    int local = LocalIndex(WorldDx(dx, w), dy);
                    _hull[local] = true;
                    _shipTiles[local] = data.TileTypes[idx] != StructureData.NoType;
                    _shipWalls[local] = data.WallTypes[idx] != StructureData.NoType;
                    if (data.TileTypes[idx] == TileID.TrapdoorClosed)
                        hatch.Add(new Point(Origin.X + WorldDx(dx, w), Origin.Y + dy));
                }
            }

            Hatch = hatch.ToArray();
            BuildCabin(data);
        }

        private static int WorldDx(int dx, int width) => Mirrored ? width - 1 - dx : dx;

        private static int LocalIndex(int lx, int ly) => lx * Area.Height + ly;

        // Клетка внутри обводов корабля. Area шире: в её углах пустое море и дно
        public static bool Contains(int x, int y)
            => _hull != null && Area.Contains(x, y) && _hull[LocalIndex(x - Area.X, y - Area.Y)];

        // Воздух каюты: единственное сухое место на корабле
        public static bool IsCabinAir(int x, int y)
            => _cabinAir != null && Area.Contains(x, y) && _cabinAir[LocalIndex(x - Area.X, y - Area.Y)];

        // Силуэт корабля в этом столбце: верхняя и нижняя его клетки, в тайлах мира
        public static bool ColumnAt(int x, out int top, out int bottom)
        {
            top = int.MaxValue;
            bottom = -1;
            if (_shipTiles == null || x < Area.Left || x >= Area.Right)
                return false;
            for (int ly = 0; ly < Area.Height; ly++)
            {
                int local = LocalIndex(x - Area.Left, ly);
                if (!_shipTiles[local] && !_shipWalls[local])
                    continue;
                top = Math.Min(top, Area.Top + ly);
                bottom = Area.Top + ly;
            }
            return bottom >= 0;
        }

        // Каюта — воздух над люком: заливка по несплошным клеткам постройки (мебель и полки
        // проходимы, закрытый люк — сплошной). Считаем по файлу, а не по миру: игрок мог
        // что-то поставить, а вода и песок мира сюда не влияют
        private static void BuildCabin(StructureData data)
        {
            if (Hatch.Length == 0)
                return;

            int w = data.Width, h = data.Height;
            bool Passable(int lx, int ly)
            {
                int dx = WorldDx(lx, w);   // отражение симметрично: обратно тем же
                int idx = data.Index(dx, ly);
                if (!data.InStructure(idx))
                    return false;
                int type = data.TileTypes[idx];
                return type == StructureData.NoType || !Main.tileSolid[type] || Main.tileSolidTop[type];
            }

            int minHatchX = int.MaxValue, hatchY = Hatch[0].Y - Origin.Y;
            foreach (Point p in Hatch)
                minHatchX = Math.Min(minHatchX, p.X - Origin.X);

            var start = new Point(minHatchX, hatchY - 1);
            if (start.Y < 0 || !Passable(start.X, start.Y))
                return;

            var inside = new HashSet<Point> { start };
            var queue = new Queue<Point>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                Point c = queue.Dequeue();
                foreach (Point d in new[] { new Point(1, 0), new Point(-1, 0), new Point(0, 1), new Point(0, -1) })
                {
                    var n = new Point(c.X + d.X, c.Y + d.Y);
                    if (n.X < 0 || n.Y < 0 || n.X >= w || n.Y >= h || !data.InStructure(data.Index(WorldDx(n.X, w), n.Y)))
                        return;   // дыра наружу: это не закрытая каюта, замок ничего бы не держал
                    if (inside.Contains(n) || !Passable(n.X, n.Y))
                        continue;
                    inside.Add(n);
                    if (inside.Count > CabinMaxCells)
                        return;
                    queue.Enqueue(n);
                }
            }

            _cabin = new bool[w * h];
            _cabinAir = new bool[w * h];
            int minX = w, minY = h, maxX = 0, maxY = 0;
            foreach (Point c in inside)
            {
                _cabinAir[LocalIndex(c.X, c.Y)] = true;
                for (int ox = -CabinShell; ox <= CabinShell; ox++)
                {
                    for (int oy = -CabinShell; oy <= CabinShell; oy++)
                    {
                        int x = c.X + ox, y = c.Y + oy;
                        if (x < 0 || y < 0 || x >= w || y >= h)
                            continue;
                        _cabin[LocalIndex(x, y)] = true;
                        minX = Math.Min(minX, x);
                        minY = Math.Min(minY, y);
                        maxX = Math.Max(maxX, x);
                        maxY = Math.Max(maxY, y);
                    }
                }
            }
            CabinArea = new Rectangle(Origin.X + minX, Origin.Y + minY, maxX - minX + 1, maxY - minY + 1);
        }

        // Почему эту клетку сейчас нельзя ломать
        public static Lock LockAt(int i, int j, bool wall)
        {
            if (_shipTiles == null || !Area.Contains(i, j))
                return Lock.None;

            int local = LocalIndex(i - Area.X, j - Area.Y);
            bool ship = wall ? _shipWalls[local] : _shipTiles[local];
            if (ship && !DownedBossSystem.downedKingCrab)
                return Lock.Crab;
            if (!CabinUnlocked && _cabin != null && _cabin[local])
                return Lock.Cabin;
            return Lock.None;
        }

        public static bool IsHatch(int i, int j)
        {
            foreach (Point p in Hatch)
            {
                if (p.X == i && p.Y == j)
                    return true;
            }
            return false;
        }

        public static bool HatchLocked(int i, int j) => !CabinUnlocked && IsHatch(i, j);

        // Игрок рядом с кораблём (для выпадения ключа и подсказок)
        public static bool Near(Vector2 world, float tiles)
        {
            if (!Placed || Area.IsEmpty)
                return false;
            Rectangle r = Area;
            r.Inflate((int)tiles, (int)tiles);
            return r.Contains(world.ToTileCoordinates());
        }

        // Ответ игроку без слов: кирка звякает о корпус, и над клеткой всплывает то, что его
        // держит, — значок короля-краба или ключ капитана. Хуки ломания зовутся каждый кадр
        // замаха, поэтому не чаще раза в RefuseCooldown тиков
        public static void Refuse(int i, int j, Lock reason)
        {
            if (Main.dedServ || Main.GameUpdateCount - _lastRefuse < RefuseCooldown)
                return;
            _lastRefuse = Main.GameUpdateCount;

            Vector2 at = new(i * 16 + 8, j * 16 + 8);
            SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.2f, Volume = 0.8f }, at);
            for (int k = 0; k < 4; k++)
            {
                Dust d = Dust.NewDustPerfect(at, DustID.Iron, Main.rand.NextVector2Circular(2f, 2f));
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(0.6f, 0.9f);
            }

            Vector2 icon = at - new Vector2(0f, 26f);
            if (reason == Lock.Crab)
                WorldIconPing.ShowBossHead(icon, ModContent.NPCType<King_crab>(), glow: new Color(255, 150, 90));
            else
                WorldIconPing.ShowItem(icon, ModContent.ItemType<CaptainsKey>(), glow: new Color(255, 215, 120));
        }

        // ---------- Замок люка ----------

        public override void Load() => Terraria.On_WorldGen.ShiftTrapdoor += ShiftTrapdoor;

        // Ванильный правый клик по люку открывает его сам, хук тайла это не отменит, поэтому
        // перехватываем сам сдвиг люка. Клиент с ключом в руках отпирает: шлёт серверу пакет
        // раньше ванильного сообщения о люке, и сервер к тому времени уже знает, что каюта открыта
        private static bool ShiftTrapdoor(Terraria.On_WorldGen.orig_ShiftTrapdoor orig, int x, int y, bool playerAbove, int onlyCloseOrOpen)
        {
            if (!HatchLocked(x, y))
                return orig(x, y, playerAbove, onlyCloseOrOpen);

            if (Main.netMode == NetmodeID.Server || Wiring.running)
                return false;

            Player player = Main.LocalPlayer;
            if (!IsHatch(Player.tileTargetX, Player.tileTargetY))
                return false;   // не клик игрока (например, автодвери): молча держим

            int key = ModContent.ItemType<CaptainsKey>();
            if (!player.ConsumeItem(key))
            {
                // Люк дёргается в петлях, но не идёт; над ним — ключ, которым он открывается
                Vector2 hatch = new(x * 16 + 8, y * 16 + 8);
                if (Main.GameUpdateCount - _lastRefuse >= RefuseCooldown)
                {
                    _lastRefuse = Main.GameUpdateCount;
                    SoundEngine.PlaySound(SoundID.DoorClosed with { Pitch = 0.5f, Volume = 0.7f }, hatch);
                    SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.5f, Volume = 0.5f }, hatch);
                    WorldIconPing.ShowItem(hatch + new Vector2(0f, 24f), key, glow: new Color(255, 215, 120));
                }
                return false;
            }

            Unlock();
            SoundEngine.PlaySound(SoundID.Unlock, new Vector2(x * 16 + 8, y * 16 + 8));
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
                packet.Write((byte)SoAPacketType.CabinUnlock);
                packet.Send();
            }
            return orig(x, y, playerAbove, onlyCloseOrOpen);
        }

        private static void Unlock()
        {
            CabinUnlocked = true;
            for (int k = 0; k < 14 && !Main.dedServ; k++)
            {
                Point p = Hatch[k % Hatch.Length];
                Dust d = Dust.NewDustDirect(new Vector2(p.X * 16, p.Y * 16 - 4), 16, 8, DustID.Iron);
                d.velocity *= 0.6f;
            }
        }

        // Сервер: клиент отпер люк ключом. Ключ уже потрачен на клиенте
        internal static void ReceiveUnlock(int sender)
        {
            if (Main.netMode != NetmodeID.Server || CabinUnlocked || !Placed)
                return;
            Player player = Main.player[sender];
            if (Hatch.Length == 0 || player.Distance(Hatch[0].ToWorldCoordinates()) > 400f)
                return;
            CabinUnlocked = true;
            NetMessage.SendData(MessageID.WorldData);
        }
    }

    // Корабль не ломается, пока жив король; каюта — пока не открыта ключом
    public class SunkenShipTileLock : GlobalTile
    {
        public override bool CanKillTile(int i, int j, int type, ref bool blockDamaged)
            => !Blocked(i, j, false);

        public override bool CanExplode(int i, int j, int type)
            => SunkenShipSystem.LockAt(i, j, false) == SunkenShipSystem.Lock.None;

        // Молот: скосы и полублоки
        public override bool Slope(int i, int j, int type) => !Blocked(i, j, false);

        // Замена блока блоком (1.4 ставит новый поверх старого)
        public override bool CanReplace(int i, int j, int type, int tileTypeBeingPlaced) => !Blocked(i, j, false);

        public override void MouseOver(int i, int j, int type)
        {
            if (type != TileID.TrapdoorClosed || !SunkenShipSystem.HatchLocked(i, j))
                return;
            // Как у запертых сундуков: курсор показывает, чем это открыть
            Player player = Main.LocalPlayer;
            player.noThrow = 2;
            player.cursorItemIconEnabled = true;
            player.cursorItemIconID = ModContent.ItemType<CaptainsKey>();
        }

        // Хуки ломания зовутся и для проверок (например, «можно ли сломать блок под сундуком»),
        // поэтому говорим игроку, только если он сам сейчас бьёт эту клетку
        internal static bool Blocked(int i, int j, bool wall)
        {
            SunkenShipSystem.Lock reason = SunkenShipSystem.LockAt(i, j, wall);
            if (reason == SunkenShipSystem.Lock.None)
                return false;
            if (!Main.dedServ && Player.tileTargetX == i && Player.tileTargetY == j && Main.LocalPlayer.ItemAnimationActive)
                SunkenShipSystem.Refuse(i, j, reason);
            return true;
        }
    }

    public class SunkenShipWallLock : GlobalWall
    {
        public override void KillWall(int i, int j, int type, ref bool fail)
        {
            if (SunkenShipTileLock.Blocked(i, j, true))
                fail = true;
        }

        public override bool CanExplode(int i, int j, int type)
            => SunkenShipSystem.LockAt(i, j, true) == SunkenShipSystem.Lock.None;
    }
}
