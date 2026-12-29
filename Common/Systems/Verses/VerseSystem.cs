using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoA.Common.Utils;
using SoA.Content.Items.Placeables;
using SoA.Content.Tiles.Nature;
using SoA.Content.Tiles.Shrines;

namespace SoA.Common.Systems.Verses
{
    // Испытание раковины; им же названа и её строка куплета (VerseMelody)
    public enum VerseTrial : byte
    {
        Silence,   // подкрасться, не спугнув (SilenceTrial)
        Knots,     // срубить все корневые узлы, пока не отросли, — считает сервер, здесь
        Echo,      // повторить напев на кораллах-колокольцах (EchoTrial)
        Chase,     // не отстать от уплывшей ноты (ChaseTrial)
    }

    // Origin — левый верхний тайл
    public readonly record struct VerseShell(VerseTrial Trial, Point Origin)
    {
        public Vector2 Center => VerseSystem.CenterOf(Origin, VerseShell_tile.Width, VerseShell_tile.Height);
    }

    // Куплеты Чёрного леса. Четыре спящие раковины разбросаны по всему залу (TideOceanPass.Forest) и поют
    // каждая свою строку — их ищут на слух (VerseSong). Раковина просыпается, когда пройдено её испытание;
    // проснулись все — на тростниковой флейте у алтаря можно сыграть весь куплет, и без него печать II
    // не откроется (TideSealSystem.IsStepCleared). Место стража печати — на этом же вызове: пока его
    // в моде нет, куплет открывает печать сам.
    //
    // Здесь то, что общее на весь мир: где что стоит, кто проснулся, спет ли куплет. Решает сервер.
    // Испытания, кроме узлов, идут у того, кто их проходит, и сервер узнаёт только об успехе
    public class VerseSystem : ModSystem
    {
        private const float AwakenRangePx = 60f * 16f;   // дальше от раковины сервер успеху не поверит
        public const float AltarRangePx = 10f * 16f;
        private const float AltarRangeSlackPx = 4f * 16f;

        private const int KnotCheckTicks = 10;
        private const int KnotRegrowTicks = 25 * 60;
        private const int RequestCooldown = 60;
        private const int CratesBeforeHardmode = 2;

        private static readonly List<VerseShell> _shells = new();
        private static readonly List<Point> _knots = new();
        private static readonly List<Point> _chimes = new();
        private static int[] _knotRegrow = [];
        private static int _awakened;                    // бит — номер раковины
        private static int _tick;
        private static uint _lastRequest;

        public static IReadOnlyList<VerseShell> Shells => _shells;
        public static IReadOnlyList<Point> Chimes => _chimes;
        public static Vector2 AltarCenter => CenterOf(_altar, VerseAltar_tile.Width, VerseAltar_tile.Height);
        private static Point _altar;

        // В мирах, созданных до куплетов, раковин нет
        public static bool Placed => _shells.Count > 0;
        public static bool Sung { get; private set; }
        public static bool AllAwake => Placed && _awakened == (1 << _shells.Count) - 1;

        public static bool IsAwake(int shell) => (_awakened & (1 << shell)) != 0;

        public static Vector2 CenterOf(Point origin, int width, int height)
            => new((origin.X + width * 0.5f) * 16f, (origin.Y + height * 0.5f) * 16f);

        public static int IndexOf(VerseTrial trial) => _shells.FindIndex(shell => shell.Trial == trial);

        // Раковина, которой принадлежит тайл. -1 — такой нет
        public static int ShellAt(int i, int j) => _shells.FindIndex(shell =>
            i >= shell.Origin.X && i < shell.Origin.X + VerseShell_tile.Width
            && j >= shell.Origin.Y && j < shell.Origin.Y + VerseShell_tile.Height);

        internal static void Register(List<VerseShell> shells, List<Point> knots, List<Point> chimes, Point altar)
        {
            Reset();
            _shells.AddRange(shells);
            _knots.AddRange(knots);
            _chimes.AddRange(chimes);
            _knotRegrow = new int[_knots.Count];
            _altar = altar;
        }

        private static void Reset()
        {
            _shells.Clear();
            _knots.Clear();
            _chimes.Clear();
            _knotRegrow = [];
            _altar = Point.Zero;
            _awakened = 0;
            Sung = false;
            _lastRequest = 0;
        }

        #region Сохранение и сеть

        public override void ClearWorld() => Reset();

        public override void SaveWorldData(TagCompound tag)
        {
            if (!Placed)
                return;
            var trials = new List<byte>();
            var origins = new List<Point>();
            foreach (VerseShell shell in _shells)
            {
                trials.Add((byte)shell.Trial);
                origins.Add(shell.Origin);
            }
            tag["trials"] = trials;
            tag["shells"] = Pack(origins);
            tag["knots"] = Pack(_knots);
            tag["chimes"] = Pack(_chimes);
            tag["altar"] = Pack([_altar]);
            tag["awakened"] = _awakened;
            tag["sung"] = Sung;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            IList<byte> trials = tag.GetList<byte>("trials");
            List<Point> origins = Unpack(tag.GetList<int>("shells"));
            List<Point> altar = Unpack(tag.GetList<int>("altar"));
            if (trials.Count == 0 || trials.Count != origins.Count || altar.Count == 0)
                return;

            var shells = new List<VerseShell>();
            for (int i = 0; i < trials.Count; i++)
                shells.Add(new VerseShell((VerseTrial)trials[i], origins[i]));
            Register(shells, Unpack(tag.GetList<int>("knots")), Unpack(tag.GetList<int>("chimes")), altar[0]);
            _awakened = tag.GetInt("awakened");
            Sung = tag.GetBool("sung");
        }

        private static List<int> Pack(List<Point> points)
        {
            var flat = new List<int>();
            foreach (Point point in points)
            {
                flat.Add(point.X);
                flat.Add(point.Y);
            }
            return flat;
        }

        private static List<Point> Unpack(IList<int> flat)
        {
            var points = new List<Point>();
            for (int i = 0; i + 1 < flat.Count; i += 2)
                points.Add(new Point(flat[i], flat[i + 1]));
            return points;
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.Write((byte)_shells.Count);
            if (!Placed)
                return;
            foreach (VerseShell shell in _shells)
            {
                writer.Write((byte)shell.Trial);
                WritePoint(writer, shell.Origin);
            }
            writer.Write((byte)_chimes.Count);
            foreach (Point chime in _chimes)
                WritePoint(writer, chime);
            WritePoint(writer, _altar);
            writer.Write((byte)_awakened);
            writer.Write(Sung);
        }

        // Узлы клиенту не нужны: он видит их тайлами, а считает сервер
        public override void NetReceive(BinaryReader reader)
        {
            _shells.Clear();
            _chimes.Clear();
            int count = reader.ReadByte();
            if (count == 0)
                return;
            for (int i = 0; i < count; i++)
                _shells.Add(new VerseShell((VerseTrial)reader.ReadByte(), ReadPoint(reader)));
            count = reader.ReadByte();
            for (int i = 0; i < count; i++)
                _chimes.Add(ReadPoint(reader));
            _altar = ReadPoint(reader);
            _awakened = reader.ReadByte();
            Sung = reader.ReadBoolean();
        }

        private static void WritePoint(BinaryWriter writer, Point point)
        {
            writer.Write((short)point.X);
            writer.Write((short)point.Y);
        }

        private static Point ReadPoint(BinaryReader reader) => new(reader.ReadInt16(), reader.ReadInt16());

        public static void HandlePacket(SoAPacketType type, BinaryReader reader, int whoAmI)
        {
            int shell = reader.ReadByte();
            bool server = Main.netMode == NetmodeID.Server;
            switch (type)
            {
                case SoAPacketType.VerseAwaken when server:
                    // Узлы сервер считает сам, на слово тут верить нечему
                    if (shell < _shells.Count && _shells[shell].Trial != VerseTrial.Knots && IsNear(whoAmI, _shells[shell].Center, AwakenRangePx))
                        Awaken(shell);
                    break;
                case SoAPacketType.VerseAwaken:
                    VerseSong.AwakenScene(shell);
                    break;
                case SoAPacketType.VerseSung when server:
                    if (IsNear(whoAmI, AltarCenter, AltarRangePx + AltarRangeSlackPx))
                        Sing();
                    break;
                case SoAPacketType.VerseSung:
                    VerseSong.SungScene();
                    break;
            }
        }

        private static void SendPacket(SoAPacketType type, int shell = 0)
        {
            ModPacket packet = ModContent.GetInstance<SoA>().GetPacket();
            packet.Write((byte)type);
            packet.Write((byte)shell);
            packet.Send();
        }

        private static bool IsNear(int playerIndex, Vector2 place, float range)
        {
            Player player = Main.player[playerIndex];
            return player.active && !player.dead && player.WithinRange(place, range);
        }

        #endregion

        #region Пробуждение и куплет

        // Испытание пройдено у этого игрока. Пока ответ идёт, оно может засчитаться ещё раз — отсюда пауза
        internal static void RequestAwaken(int shell)
        {
            if (IsAwake(shell) || !RequestReady())
                return;
            if (Main.netMode == NetmodeID.MultiplayerClient)
                SendPacket(SoAPacketType.VerseAwaken, shell);
            else
                Awaken(shell);
        }

        // Последняя нота куплета сыграна
        internal static void RequestSing()
        {
            if (!AllAwake || Sung || !RequestReady())
                return;
            if (Main.netMode == NetmodeID.MultiplayerClient)
                SendPacket(SoAPacketType.VerseSung);
            else
                Sing();
        }

        private static bool RequestReady()
        {
            if (_lastRequest != 0 && Main.GameUpdateCount - _lastRequest < RequestCooldown)
                return false;
            _lastRequest = Main.GameUpdateCount;
            return true;
        }

        // Только сервер и одиночная игра
        internal static void Awaken(int shell)
        {
            if (shell < 0 || shell >= _shells.Count || IsAwake(shell))
                return;

            _awakened |= 1 << shell;
            Vector2 center = _shells[shell].Center;
            foreach (Player player in Main.ActivePlayers)
            {
                if (!IsNear(player.whoAmI, center, AwakenRangePx))
                    continue;
                // Ящики те же, что ловятся в этой воде: до Стены Плоти бездонных ещё нет (TideFishingPlayer)
                int crate = Main.hardMode ? ModContent.ItemType<AbyssCrate>() : ModContent.ItemType<TideCrate>();
                Item.NewItem(new EntitySource_WorldEvent("VerseShell"), center, Vector2.Zero, crate, Main.hardMode ? 1 : CratesBeforeHardmode);
            }
            Publish(SoAPacketType.VerseAwaken, shell);
        }

        internal static void Sing()
        {
            if (!AllAwake || Sung)
                return;
            Sung = true;
            Publish(SoAPacketType.VerseSung);
        }

        private static void Publish(SoAPacketType scene, int shell = 0)
        {
            if (Main.netMode == NetmodeID.Server)
            {
                NetMessage.SendData(MessageID.WorldData);
                SendPacket(scene, shell);
            }
            else if (scene == SoAPacketType.VerseAwaken)
                VerseSong.AwakenScene(shell);
            else
                VerseSong.SungScene();
        }

        // Для /soaverse: раковины снова спят, куплет не спет
        internal static void ResetForTesting()
        {
            _awakened = 0;
            Sung = false;
        }

        #endregion

        #region Корневые узлы

        public override void PostUpdateWorld()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || ++_tick % KnotCheckTicks != 0)
                return;

            int shell = IndexOf(VerseTrial.Knots);
            if (shell < 0 || _knots.Count == 0 || IsAwake(shell))
                return;

            bool allCut = true;
            for (int i = 0; i < _knots.Count; i++)
            {
                if (IsKnot(_knots[i]))
                {
                    _knotRegrow[i] = 0;
                    allCut = false;
                }
                else if (_knotRegrow[i] == 0)
                    _knotRegrow[i] = KnotRegrowTicks;
                else if ((_knotRegrow[i] -= KnotCheckTicks) <= 0)
                    GrowKnot(_knots[i]);
            }

            if (!allCut)
                return;
            // Без свидетелей не считается: узлы могли исчезнуть и сами
            foreach (Player player in Main.ActivePlayers)
            {
                if (!IsNear(player.whoAmI, _shells[shell].Center, AwakenRangePx))
                    continue;
                Awaken(shell);
                return;
            }
        }

        private static bool IsKnot(Point origin)
        {
            Tile tile = Main.tile[origin.X, origin.Y];
            return tile.HasTile && tile.TileType == ModContent.TileType<RootKnot_tile>();
        }

        // Узел отрастает и сквозь то, чем его место застроили
        private static void GrowKnot(Point origin)
        {
            ushort type = (ushort)ModContent.TileType<RootKnot_tile>();
            for (int dx = 0; dx < RootKnot_tile.Size; dx++)
            {
                for (int dy = 0; dy < RootKnot_tile.Size; dy++)
                {
                    if (Main.tile[origin.X + dx, origin.Y + dy].HasTile)
                        WorldGen.KillTile(origin.X + dx, origin.Y + dy);
                }
            }
            for (int dx = 0; dx < RootKnot_tile.Size; dx++)
            {
                for (int dy = 0; dy < RootKnot_tile.Size; dy++)
                    GenTiles.SetFrame(origin.X + dx, origin.Y + dy, type, dx, dy);
            }
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendTileSquare(-1, origin.X, origin.Y, RootKnot_tile.Size, RootKnot_tile.Size);
        }

        #endregion
    }
}
