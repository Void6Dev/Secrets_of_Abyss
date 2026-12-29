using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Common.Systems.CloakArena
{
    // Арена второй фазы Пустотного скитальца — изнанка его мешка: бархатные стенки, внутри на верёвках
    // висит то, что он унёс (хижина, каюта капитана, кусок причала, обломок трюма с троном).
    // Вся арена — одна постройка, Assets/Structures/CloakArena.str: её можно открыть жезлом структур
    // и перестроить, размер любой до 250x200. Стенки должны замыкаться сплошными блоками: по ним код
    // отличает «внутри» от «снаружи» (CloakArenaView рисует там разное).
    //
    // Мир игрока не трогаем: арена встаёт на пустое место высоко в небе (ни блока, ни стены, ни
    // жидкости), а когда она больше не нужна, клетки просто очищаются. Место записано в мире:
    // если игру закрыли посреди боя, остатки уберёт первый же тик после загрузки.
    // Строит и убирает сервер (в одиночной игре — сама игра); клиентам едут тайлы и прямоугольник.
    public class CloakArenaSystem : ModSystem
    {
        private const string StructureName = "CloakArena";
        private const int TopTile = 44;             // выше 41-го тайла игрока не пускает сама игра
        private const int DepthRange = 130;         // насколько ниже TopTile ещё ищем место
        private const int Gap = 3;                  // пустая кайма вокруг
        private const int SearchStep = 8;
        private const int CloseDelay = 40;          // тиков без игроков и босса до уборки
        private const int SendChunk = 40;
        private const int StartLift = 5;            // игрок появляется в стольких клетках над опорой

        private static StructureData _data;
        private static bool[] _outside;             // по клеткам постройки: стенка или снаружи неё
        private static float[] _depth;              // по ним же: px до стенки, снаружи — с минусом
        private static Rectangle _leftover;         // арена, оставшаяся в сейве
        private static int _idle;

        public static Rectangle Area { get; private set; }     // в тайлах; пусто — арены нет
        public static bool Standing => Area.Width > 0;

        // --- Постройка ---

        public static StructureData Data
        {
            get
            {
                if (_data == null)
                {
                    _data = StructureIO.Load(ModContent.GetInstance<SoADev>(), StructureName);
                    if (_data != null)
                    {
                        _outside = FloodOutside(_data);
                        _depth = MeasureDepth(_data, _outside);
                    }
                }
                return _data;
            }
        }

        public override void Unload()
        {
            _data = null;
            _outside = null;
            _depth = null;
        }

        // Заливка от краёв прямоугольника: по пустым клеткам свободно, а дойдя до сплошного блока —
        // только по такому же. Так стенка любой толщины сама «снаружи» (под её скосами лежит бархат,
        // а не звёзды), а пол, который к ней примыкает, — уже нет
        private static bool[] FloodOutside(StructureData data)
        {
            var outside = new bool[data.CellCount];
            var queue = new Queue<Point>();

            // Тип сплошного блока в клетке; NoType — проходима
            int Solid(int x, int y)
            {
                int type = data.TileTypes[data.Index(x, y)];
                return type != StructureData.NoType && Main.tileSolid[type] && !Main.tileSolidTop[type] ? type : StructureData.NoType;
            }

            void Visit(int x, int y, int from)
            {
                if (!data.Contains(x, y) || outside[data.Index(x, y)] || from != StructureData.NoType && Solid(x, y) != from)
                    return;
                outside[data.Index(x, y)] = true;
                queue.Enqueue(new Point(x, y));
            }

            for (int x = 0; x < data.Width; x++)
            {
                Visit(x, 0, StructureData.NoType);
                Visit(x, data.Height - 1, StructureData.NoType);
            }
            for (int y = 0; y < data.Height; y++)
            {
                Visit(0, y, StructureData.NoType);
                Visit(data.Width - 1, y, StructureData.NoType);
            }
            while (queue.Count > 0)
            {
                Point p = queue.Dequeue();
                int type = Solid(p.X, p.Y);
                Visit(p.X + 1, p.Y, type);
                Visit(p.X - 1, p.Y, type);
                Visit(p.X, p.Y + 1, type);
                Visit(p.X, p.Y - 1, type);
            }
            return outside;
        }

        // Клетка постройки снаружи стенок (или сама стенка)
        public static bool IsOutside(int x, int y) => Data == null || !Data.Contains(x, y) || _outside[Data.Index(x, y)];

        // --- Точки арены (в мире, px) ---

        public static bool InRect(Vector2 world) => Standing && Area.Contains((int)(world.X / 16f), (int)(world.Y / 16f));

        public static bool Inside(Vector2 world)
            => InRect(world) && !IsOutside((int)(world.X / 16f) - Area.X, (int)(world.Y / 16f) - Area.Y);

        // Горловина мешка: верх полости по средней колонке. К ней сходятся складки подкладки
        public static Vector2 Neck
        {
            get
            {
                int x = Area.Width / 2, y = 0;
                while (y < Area.Height - 1 && IsOutside(x, y))
                    y++;
                return new Vector2((Area.X + x) * 16f, (Area.Y + y) * 16f);
            }
        }

        // Куда попадает игрок: над первой опорой средней колонки, считая от середины арены. По самой постройке,
        // а не по миру: у клиента этот кусок неба может быть ещё не загружен
        public static Vector2 Start
        {
            get
            {
                int x = Data.Width / 2, y = Data.Height / 2;
                while (y < Data.Height - 1 && !(Data.TileTypes[Data.Index(x, y)] is var type && type != StructureData.NoType && (Main.tileSolid[type] || Main.tileSolidTop[type])))
                    y++;
                return new Vector2((Area.X + x) * 16f, (Area.Y + y - StartLift) * 16f);
            }
        }

        // --- Форма полости ---

        // По клеткам постройки: сколько px до стенки, снаружи — с минусом
        private static float[] MeasureDepth(StructureData data, bool[] outside)
        {
            int w = data.Width, h = data.Height;
            var depth = new float[w * h];
            var column = new float[w * h];
            foreach (bool side in (ReadOnlySpan<bool>)[false, true])
            {
                // ближайшая клетка другой стороны: сперва по своей колонке, потом по всем колонкам строки
                for (int x = 0; x < w; x++)
                {
                    for (int y = 0; y < h; y++)
                    {
                        float near = 1e6f;
                        for (int k = 0; k < h; k++)
                        {
                            if (outside[data.Index(x, k)] != side)
                                near = MathF.Min(near, MathF.Abs(k - y));
                        }
                        column[data.Index(x, y)] = near;
                    }
                }
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        if (outside[data.Index(x, y)] != side)
                            continue;
                        float near = float.MaxValue;
                        for (int k = 0; k < w; k++)
                        {
                            float far = column[data.Index(k, y)];
                            near = MathF.Min(near, far * far + (k - x) * (k - x));
                        }
                        depth[data.Index(x, y)] = (MathF.Sqrt(near) * 16f - 8f) * (side ? -1f : 1f);
                    }
                }
            }
            return depth;
        }

        // Между серединами клеток — плавно: по стенке скользят, а не прыгают по ступенькам
        private static float Depth(Vector2 world)
        {
            float x = MathHelper.Clamp(world.X / 16f - Area.X - 0.5f, 0f, _data.Width - 1.001f);
            float y = MathHelper.Clamp(world.Y / 16f - Area.Y - 0.5f, 0f, _data.Height - 1.001f);
            int cx = (int)x, cy = (int)y;
            float upper = MathHelper.Lerp(_depth[_data.Index(cx, cy)], _depth[_data.Index(cx + 1, cy)], x - cx);
            float lower = MathHelper.Lerp(_depth[_data.Index(cx, cy + 1)], _depth[_data.Index(cx + 1, cy + 1)], x - cx);
            return MathHelper.Lerp(upper, lower, y - cy);
        }

        // Ближайшее место, где круг радиуса radius не задевает стенку мешка
        public static Vector2 Fit(Vector2 world, float radius)
        {
            if (!Standing || Data == null)
                return world;
            Vector2 corner = Area.TopLeft() * 16f;
            world = Vector2.Clamp(world, corner, corner + Area.Size() * 16f);
            for (int i = 0; i < 6; i++)
            {
                float lack = radius - Depth(world);
                if (lack <= 0.5f)
                    break;
                Vector2 inward = new(Depth(world + new Vector2(12f, 0f)) - Depth(world - new Vector2(12f, 0f)),
                    Depth(world + new Vector2(0f, 12f)) - Depth(world - new Vector2(0f, 12f)));
                world += inward.SafeNormalize((Area.Center.ToVector2() * 16f - world).SafeNormalize(Vector2.UnitY)) * lack;
            }
            return world;
        }

        // --- Поставить и убрать (сервер или одиночная игра) ---

        public static bool TryOpen(Vector2 near)
        {
            if (Standing)
                return true;
            if (Data == null || !FindPlace(near, Data.Width, Data.Height, out Point at))
                return false;

            StructureIO.Place(Data, at.X, at.Y);
            _idle = 0;
            SetArea(new Rectangle(at.X, at.Y, Data.Width, Data.Height));
            SendTiles(Area);
            if (Main.netMode == NetmodeID.Server)
            {
                // SendTiles достаётся только тем, у кого этот кусок неба уже есть; остальным — целиком и заранее
                foreach (Player player in Main.ActivePlayers)
                    RemoteClient.CheckSection(player.whoAmI, Area.Center.ToVector2() * 16f);
                NetMessage.SendData(MessageID.WorldData);
            }
            return true;
        }

        // Ближайшее к игроку пустое место в небе. Края мира не берём: там море и его задники
        private static bool FindPlace(Vector2 near, int w, int h, out Point at)
        {
            int left = Main.maxTilesX / 6, right = Main.maxTilesX - Main.maxTilesX / 6 - w;
            int bottom = Math.Min((int)Main.worldSurface - 30, TopTile + DepthRange) - h;
            int center = Math.Clamp((int)(near.X / 16f) - w / 2, left, Math.Max(left, right));
            for (int step = 0; step <= right - left; step += SearchStep)
            {
                foreach (int x in step == 0 ? [center] : new[] { center - step, center + step })
                {
                    if (x < left || x > right)
                        continue;
                    for (int y = TopTile; y <= bottom; y += SearchStep)
                    {
                        if (!Empty(x - Gap, y - Gap, w + Gap * 2, h + Gap * 2))
                            continue;
                        at = new Point(x, y);
                        return true;
                    }
                }
            }
            at = Point.Zero;
            return false;
        }

        private static bool Empty(int x0, int y0, int w, int h)
        {
            for (int x = x0; x < x0 + w; x++)
            {
                for (int y = y0; y < y0 + h; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.HasTile || tile.WallType != WallID.None || tile.LiquidAmount > 0)
                        return false;
                }
            }
            return true;
        }

        private static void Close()
        {
            Rectangle area = Area;
            SaveItems(area);
            Clear(area);
            SetArea(Rectangle.Empty);
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.WorldData);
        }

        // Место было пустым, поэтому вернуть его — просто очистить клетки
        private static void Clear(Rectangle area)
        {
            for (int i = 0; i < Main.maxChests; i++)
            {
                if (Main.chest[i] != null && area.Contains(Main.chest[i].x, Main.chest[i].y))
                    ChestRemoval.Remove(i);
            }
            for (int i = 0; i < Main.sign.Length; i++)
            {
                if (Main.sign[i] != null && area.Contains(Main.sign[i].x, Main.sign[i].y))
                    Main.sign[i] = null;
            }
            for (int x = area.X; x < area.Right; x++)
            {
                for (int y = area.Y; y < area.Bottom; y++)
                {
                    if (!WorldGen.InWorld(x, y, 10))
                        continue;
                    if (TileEntity.ByPosition.TryGetValue(new Point16(x, y), out TileEntity entity))
                    {
                        TileEntity.ByID.Remove(entity.ID);
                        TileEntity.ByPosition.Remove(new Point16(x, y));
                    }
                    Main.tile[x, y].ClearEverything();
                }
            }
            SendTiles(area);
        }

        // Выпавшее внутри не пропадает: вещи уходят к ближайшему игроку снаружи
        private static void SaveItems(Rectangle area)
        {
            Rectangle world = new(area.X * 16, area.Y * 16, area.Width * 16, area.Height * 16);
            foreach (Item item in Main.ActiveItems)
            {
                if (!world.Intersects(item.Hitbox))
                    continue;
                int owner = Player.FindClosest(item.position, item.width, item.height);
                item.Center = Main.player[owner].Center;
                item.velocity = Vector2.Zero;
                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.SyncItem, -1, -1, null, item.whoAmI);
            }
        }

        private static void SendTiles(Rectangle area)
        {
            if (Main.netMode != NetmodeID.Server)
                return;
            for (int x = area.X; x < area.Right; x += SendChunk)
                for (int y = area.Y; y < area.Bottom; y += SendChunk)
                    NetMessage.SendTileSquare(-1, x, y, Math.Min(SendChunk, area.Right - x), Math.Min(SendChunk, area.Bottom - y));
        }

        private static void SetArea(Rectangle area)
        {
            if (area == Area)
                return;
            if (!Main.dedServ)
                CloakArenaView.AreaChanged(Area, area);
            Area = area;
        }

        // Арена нужна боссу или в ней кто-то есть. Погибший тоже считается: его камера ещё внутри
        public override void PostUpdateEverything()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            if (_leftover.Width > 0)
            {
                Clear(_leftover);
                _leftover = Rectangle.Empty;
            }
            if (!Standing)
                return;

            bool used = VoidWanderer.HoldsArena;
            foreach (Player player in Main.ActivePlayers)
                used |= InRect(player.Center);
            _idle = used ? 0 : _idle + 1;
            if (_idle > CloseDelay)
                Close();
        }

        // --- Мир и сеть ---

        public override void ClearWorld()
        {
            Area = Rectangle.Empty;
            _leftover = Rectangle.Empty;
            _idle = 0;
        }

        public override void SaveWorldData(TagCompound tag)
        {
            Rectangle area = Standing ? Area : _leftover;
            if (area.Width > 0)
                tag["cloakArena"] = new[] { area.X, area.Y, area.Width, area.Height };
        }

        public override void LoadWorldData(TagCompound tag)
        {
            int[] r = tag.GetIntArray("cloakArena");
            _leftover = r.Length == 4 ? new Rectangle(r[0], r[1], r[2], r[3]) : Rectangle.Empty;
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.Write((short)Area.X);
            writer.Write((short)Area.Y);
            writer.Write((short)Area.Width);
            writer.Write((short)Area.Height);
        }

        public override void NetReceive(BinaryReader reader)
            => SetArea(new Rectangle(reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16()));
    }
}
