using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Common.Systems.Tide;
using SoADev.Content.Tiles.Nature;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Common.Commands
{
    // /soapearl — проба умения жемчужины: даёт первую жемчужину, если её нет, и ставит перед игроком стену вздутой породы
    // от пола до потолка (не дальше WallReach). gate [метка] — затвор с манометром в простенке из печатного камня; без метки она
    // чуть ниже здешнего давления. down — то же, но затвор ложится под ноги, как в полу. mark [метка] — новая метка
    // ближнему затвору; без числа столько, чтобы заряда, взятого здесь, хватило на дорогу до него (PressureGateEntity.MarkFor). clear — убрать затворы, их простенки
    // и всю вздутую породу вокруг, вместе с той, что ещё не наросла. Только одиночная игра
    public class PearlCommand : ModCommand
    {
        private const int WallDistance = 7, WallThickness = 3, WallReach = 9;
        private const int GateDrop = 5;             // затвор «в полу» — на столько ниже ног
        private const float MarkBelowHere = 0.1f;
        private const int ClearRadius = 120;

        // Поставленные командой простенки: печатный камень есть и свой, по типу его не отличить
        private static readonly HashSet<Point> _frames = [];

        public override CommandType Type => CommandType.Chat;
        public override string Command => "soapearl";
        public override string Usage => "/soapearl [gate [1.0-5.0] | down [1.0-5.0] | mark [1.0-5.0] | clear]";
        public override string Description => "Try the Depth Pearl ability: gives the pearl, raises a swollen wall in front of you; gate = a pressure gate with this mark, down = the same below you; mark = re-mark the nearest gate for a charge gathered here; clear removes them (single player)";

        private static int Swollen => ModContent.TileType<SwollenStone_tile>();
        private static int Frame => ModContent.TileType<Sealstone_tile>();

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            if (Main.netMode != NetmodeID.SinglePlayer)
            {
                caller.Reply("Single player only.");
                return;
            }
            Player player = caller.Player;
            string what = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            if (what == "clear")
            {
                caller.Reply($"Removed: {Clear(player.Center.ToTileCoordinates())}.");
                return;
            }

            var deep = player.GetModPlayer<TidePressurePlayer>();
            if (deep.Pearls == 0)
                deep.Pearls = 1;
            string here = $"Pearls: {deep.Pearls}, pressure here: {deep.Raw:0.00}";
            switch (what)
            {
                case "":
                    caller.Reply($"{here}, wall: {Raise(player)} blocks.");
                    break;
                case "gate" or "down":
                    float mark = MarkFrom(args) ?? deep.Raw - MarkBelowHere;
                    mark = what == "gate" ? RaiseGate(player, mark) : LayGate(player, mark);
                    caller.Reply($"{here}, gate mark: {mark:0.00}.");
                    break;
                case "mark":
                    float? moved = Remark(player, MarkFrom(args) ?? PressureGateEntity.MarkFor(deep.Raw));
                    caller.Reply(moved is { } set ? $"{here}, gate mark: {set:0.00}." : "No gate nearby.");
                    break;
                default:
                    caller.Reply(Usage);
                    break;
            }
        }

        private static float? MarkFrom(string[] args)
            => args.Length > 1 && float.TryParse(args[1].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float asked) ? asked : null;

        private static float? Remark(Player player, float mark)
        {
            Point center = player.Center.ToTileCoordinates();
            PressureGateEntity gate = GatesAround(center).MinBy(g => Math.Abs(g.Position.X - center.X) + Math.Abs(g.Position.Y - center.Y));
            if (gate == null)
                return null;
            Point16 corner = gate.Position;
            PressureGateEntity.Raise(corner.X, corner.Y, mark);
            return MarkOf(corner.X, corner.Y);
        }

        private static List<PressureGateEntity> GatesAround(Point center)
            => TileEntity.ByID.Values.OfType<PressureGateEntity>()
                .Where(gate => Math.Abs(gate.Position.X - center.X) <= ClearRadius && Math.Abs(gate.Position.Y - center.Y) <= ClearRadius).ToList();

        private static int Raise(Player player)
        {
            Point center = player.Center.ToTileCoordinates();
            int placed = 0;
            for (int i = 0; i < WallThickness; i++)
            {
                int x = center.X + player.direction * (WallDistance + i);
                placed += Fill(x, center.Y, 0, -1, Swollen) + Fill(x, center.Y + 1, 0, 1, Swollen);
            }
            return placed;
        }

        // Дверь поперёк хода: над ней и под ней простенок
        private static float RaiseGate(Player player, float mark)
        {
            const int size = PressureGateEntity.SizeInTiles;
            Point center = player.Center.ToTileCoordinates();
            int left = player.direction > 0 ? center.X + WallDistance : center.X - WallDistance - size + 1, top = center.Y - size / 2;
            PressureGateEntity.Raise(left, top, mark);
            for (int x = left; x < left + size; x++)
            {
                Fill(x, top - 1, 0, -1, Frame);
                Fill(x, top + size, 0, 1, Frame);
            }
            return MarkOf(left, top);
        }

        // Люк поперёк колодца: простенок слева и справа
        private static float LayGate(Player player, float mark)
        {
            const int size = PressureGateEntity.SizeInTiles;
            Point feet = player.Bottom.ToTileCoordinates();
            int left = feet.X - size / 2, top = feet.Y + GateDrop;
            PressureGateEntity.Raise(left, top, mark);
            for (int y = top; y < top + size; y++)
            {
                Fill(left - 1, y, -1, 0, Frame);
                Fill(left + size, y, 1, 0, Frame);
            }
            return MarkOf(left, top);
        }

        private static float MarkOf(int x, int y) => PressureGateEntity.TryGetAt(x, y, out PressureGateEntity gate, out _) ? gate.Mark : 0f;

        private static int Fill(int x, int y, int stepX, int stepY, int type)
        {
            int placed = 0;
            for (int i = 0; i < WallReach && WorldGen.InWorld(x, y, 10) && !WorldGen.SolidTile(x, y); i++, x += stepX, y += stepY)
            {
                if (!WorldGen.PlaceTile(x, y, type, mute: true, forced: true))
                    continue;
                placed++;
                if (type == Frame)
                    _frames.Add(new Point(x, y));
            }
            return placed;
        }

        private static int Clear(Point center)
        {
            ModContent.GetInstance<SwollenWalls>().ClearWorld();
            int removed = 0;
            foreach (PressureGateEntity gate in GatesAround(center))
            {
                Point16 corner = gate.Position;
                gate.Kill(corner.X, corner.Y);
                for (int x = corner.X; x < corner.X + PressureGateEntity.SizeInTiles; x++)
                    for (int y = corner.Y; y < corner.Y + PressureGateEntity.SizeInTiles; y++)
                    {
                        Main.tile[x, y].ClearTile();        // KillTile затвор не берёт
                        removed++;
                    }
                WorldGen.RangeFrame(corner.X - 1, corner.Y - 1, corner.X + PressureGateEntity.SizeInTiles, corner.Y + PressureGateEntity.SizeInTiles);
            }
            for (int x = center.X - ClearRadius; x <= center.X + ClearRadius; x++)
            {
                for (int y = center.Y - ClearRadius; y <= center.Y + ClearRadius; y++)
                {
                    if (!WorldGen.InWorld(x, y, 10) || !Main.tile[x, y].HasTile)
                        continue;
                    int type = Main.tile[x, y].TileType;
                    if (type != Swollen && !(type == Frame && _frames.Contains(new Point(x, y))))
                        continue;
                    WorldGen.KillTile(x, y, noItem: true);
                    removed++;
                }
            }
            _frames.Clear();
            return removed;
        }
    }
}
