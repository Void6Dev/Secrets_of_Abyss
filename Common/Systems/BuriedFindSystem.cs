using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Common.Players;
using SoADev.Common.Systems.Loot;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Systems
{
    public enum BuriedGround : byte { Desert, Oasis, Beach }

    public readonly record struct BuriedFind(short X, short Y, BuriedGround Ground)
    {
        // Верх блока песка, под которым лежит находка
        public Vector2 Surface => new(X * 16f + 8f, Y * 16f);
    }

    // ЗАКОПАННЫЕ НАХОДКИ. В песке пустынь, у оазисов и на пляжах лежат вещи, которые слышит только
    // металлоискатель (TreasureDetector: писк, лопата — TreasureDetectorHoldout). В мире находка — точка на
    // поверхности, тайлов она не меняет, поэтому работает и в старых мирах: список заполняется при первом
    // тике мира. Выкопанное возвращается по одной штуке раз в RefillTicks в другом месте.
    // Список ведёт сервер, клиентам он уходит с данными мира. Что внутри — BuriedFindLoot
    public class BuriedFindSystem : ModSystem
    {
        private const int RefillTicks = 10 * 60 * 60;
        private const int FirstFillAttempts = 6000;
        private const int RefillAttempts = 300;
        private const int MinSpacing = 50;              // тайлов между находками
        private const int EdgeMargin = 45;
        private const int ShoreReach = 250;             // Ничий берег тянется дальше ванильного пляжа
        private const int DesertCheck = 24;             // песок и по сторонам: полоска песка в лесу — не пустыня
        private const int DesertCheckDrop = 30;
        private const int OasisReachX = 45, OasisUp = 6, OasisDown = 20, OasisStep = 3;
        private const int OasisWater = 12;              // столько точек сетки с водой — рядом оазис
        private const float DigReach = 8f * 16f;
        private const float SmallWorldWidth = 4200f;

        private static readonly BuriedGround[] Grounds = Enum.GetValues<BuriedGround>();
        private static readonly List<BuriedFind> Finds = new();
        private static bool _filled;
        private static int _refillTimer;

        public static IReadOnlyList<BuriedFind> All => Finds;

        private static int Quota(BuriedGround ground)
        {
            int small = ground switch
            {
                BuriedGround.Desert => 4,
                BuriedGround.Oasis => 2,
                _ => 3,
            };
            return (int)MathF.Round(small * Math.Max(1f, Main.maxTilesX / SmallWorldWidth));
        }

        // ---------- мир ----------

        public override void ClearWorld()
        {
            Finds.Clear();
            _filled = false;
            _refillTimer = 0;
        }

        public override void PostUpdateWorld()
        {
            if (!_filled)
            {
                _filled = true;
                foreach (BuriedGround ground in Grounds)
                    Fill(ground, Quota(ground), FirstFillAttempts);
                Sync();
                return;
            }
            if (++_refillTimer < RefillTicks)
                return;
            _refillTimer = 0;
            bool changed = Settle();
            changed |= AddOne();
            if (changed)
                Sync();
        }

        // Песок над находкой могли срыть, засыпать или застроить: она остаётся на поверхности или пропадает
        private static bool Settle()
        {
            bool changed = false;
            for (int i = Finds.Count - 1; i >= 0; i--)
            {
                BuriedFind find = Finds[i];
                if (!TryGetSand(find.X, out int y))
                    Finds.RemoveAt(i);
                else if (y != find.Y)
                    Finds[i] = find with { Y = (short)y };
                else
                    continue;
                changed = true;
            }
            return changed;
        }

        // Одна находка на весь мир. Место случайное; если там полно или негде (нет оазиса) — следующее
        private static bool AddOne()
        {
            int first = Main.rand.Next(Grounds.Length);
            for (int i = 0; i < Grounds.Length; i++)
            {
                if (Fill(Grounds[(first + i) % Grounds.Length], 1, RefillAttempts))
                    return true;
            }
            return false;
        }

        // Добавляет не больше count находок, пока их меньше нормы
        private static bool Fill(BuriedGround ground, int count, int attempts)
        {
            int missing = Quota(ground);
            foreach (BuriedFind find in Finds)
            {
                if (find.Ground == ground)
                    missing--;
            }
            count = Math.Min(count, missing);
            bool added = false;
            for (int i = 0; i < attempts && count > 0; i++)
            {
                int x = RandomColumn(ground);
                if (IsCrowded(x) || !TryGetSand(x, out int y) || !TryClassify(x, y, out BuriedGround found) || found != ground)
                    continue;
                Finds.Add(new BuriedFind((short)x, (short)y, ground));
                count--;
                added = true;
            }
            return added;
        }

        private static int RandomColumn(BuriedGround ground)
        {
            if (ground != BuriedGround.Beach)
                return Main.rand.Next(WorldGen.beachDistance, Main.maxTilesX - WorldGen.beachDistance);
            int x = Main.rand.Next(EdgeMargin, WorldGen.beachDistance + ShoreReach);
            return Main.rand.NextBool() ? x : Main.maxTilesX - x;
        }

        private static bool IsCrowded(int x)
        {
            foreach (BuriedFind find in Finds)
            {
                if (Math.Abs(find.X - x) < MinSpacing)
                    return true;
            }
            return false;
        }

        // Первый сплошной блок сверху — песок под открытым небом, не под водой и не под домом
        private static bool TryGetSand(int x, out int y)
        {
            for (y = (int)(Main.worldSurface * 0.35); y < Main.worldSurface; y++)
            {
                Tile tile = Main.tile[x, y];
                if (!tile.HasUnactuatedTile || !Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType])
                    continue;
                Tile above = Main.tile[x, y - 1];
                return IsSand(tile.TileType) && above.LiquidAmount == 0 && above.WallType == WallID.None
                    && (!above.HasTile || Main.tileCut[above.TileType]);
            }
            return false;
        }

        private static bool IsSand(int type) => TileID.Sets.isDesertBiomeSand[type] || IsShoreSand(type);

        private static bool IsShoreSand(int type) => type == ModContent.TileType<Tidesand_tile>();

        private static bool TryClassify(int x, int y, out BuriedGround ground)
        {
            ground = BuriedGround.Beach;
            if (x < WorldGen.beachDistance || x > Main.maxTilesX - WorldGen.beachDistance || IsShoreSand(Main.tile[x, y].TileType))
                return true;
            if (!IsDesertSide(x - DesertCheck, y) || !IsDesertSide(x + DesertCheck, y))
                return false;
            ground = IsNearWater(x, y) ? BuriedGround.Oasis : BuriedGround.Desert;
            return true;
        }

        // Верхний блок сбоку — тоже песок и не за обрывом. Дно оазиса годится: вода тут не мешает
        private static bool IsDesertSide(int x, int y)
        {
            for (int j = y - DesertCheckDrop; j <= y + DesertCheckDrop; j++)
            {
                Tile tile = Framing.GetTileSafely(x, j);
                if (tile.HasUnactuatedTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType])
                    return IsSand(tile.TileType);
            }
            return false;
        }

        private static bool IsNearWater(int x, int y)
        {
            int water = 0;
            for (int i = x - OasisReachX; i <= x + OasisReachX; i += OasisStep)
            {
                for (int j = y - OasisUp; j <= y + OasisDown; j += OasisStep)
                {
                    Tile tile = Framing.GetTileSafely(i, j);
                    if (tile.LiquidAmount > 128 && tile.LiquidType == LiquidID.Water && ++water >= OasisWater)
                        return true;
                }
            }
            return false;
        }

        // ---------- поиск и раскопки ----------

        public static bool TryFindNearest(Vector2 world, out BuriedFind nearest, out float distance)
        {
            nearest = default;
            distance = float.MaxValue;
            foreach (BuriedFind find in Finds)
            {
                float d = Vector2.Distance(world, find.Surface);
                if (d >= distance)
                    continue;
                distance = d;
                nearest = find;
            }
            return distance < float.MaxValue;
        }

        // Владелец докопал. В сети решает сервер; у себя находку убираем сразу, чтобы прибор замолчал
        public static void RequestDig(Player player, BuriedFind find)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient)
            {
                if (Dig(player, find.X, find.Y, player.GetModPlayer<BuriedFindPlayer>().WaitingHole, out bool gun))
                    player.GetModPlayer<BuriedFindPlayer>().CountHole(gun);
                return;
            }
            Finds.Remove(find);
            ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
            packet.Write((byte)SoAPacketType.BuriedFindDig);
            packet.Write(find.X);
            packet.Write(find.Y);
            packet.Write((byte)player.GetModPlayer<BuriedFindPlayer>().WaitingHole);
            packet.Send();
        }

        internal static void ReceiveDig(BinaryReader reader, int whoAmI)
        {
            short x = reader.ReadInt16();
            short y = reader.ReadInt16();
            int waitingHole = reader.ReadByte();
            if (Main.netMode != NetmodeID.Server || !Dig(Main.player[whoAmI], x, y, waitingHole, out bool gun))
                return;
            ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
            packet.Write((byte)SoAPacketType.BuriedFindDug);
            packet.Write(gun);
            packet.Send(whoAmI);
        }

        internal static void ReceiveDug(BinaryReader reader)
        {
            bool gun = reader.ReadBoolean();
            if (Main.netMode == NetmodeID.MultiplayerClient)
                Main.LocalPlayer.GetModPlayer<BuriedFindPlayer>().CountHole(gun);
        }

        private static bool Dig(Player player, int x, int y, int waitingHole, out bool gun)
        {
            gun = false;
            int index = Finds.FindIndex(f => f.X == x && f.Y == y);
            bool dug = index >= 0 && player.active && !player.dead && player.Distance(Finds[index].Surface) < DigReach;
            if (dug)
            {
                BuriedFind find = Finds[index];
                Finds.RemoveAt(index);
                gun = BuriedFindLoot.Drop(player, find, waitingHole);
            }
            // И при отказе: клиент уже убрал находку у себя
            Sync();
            return dug;
        }

        private static void Sync()
        {
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.WorldData);
        }

        // ---------- сохранение и сеть ----------

        public override void SaveWorldData(TagCompound tag)
        {
            if (!_filled)
                return;
            var packed = new List<int>(Finds.Count * 3);
            foreach (BuriedFind find in Finds)
            {
                packed.Add(find.X);
                packed.Add(find.Y);
                packed.Add((int)find.Ground);
            }
            tag["buriedFinds"] = packed;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            if (!tag.ContainsKey("buriedFinds"))
                return;
            _filled = true;
            IList<int> packed = tag.GetList<int>("buriedFinds");
            for (int i = 0; i + 2 < packed.Count; i += 3)
                Finds.Add(new BuriedFind((short)packed[i], (short)packed[i + 1], (BuriedGround)packed[i + 2]));
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.Write((byte)Finds.Count);
            foreach (BuriedFind find in Finds)
            {
                writer.Write(find.X);
                writer.Write(find.Y);
                writer.Write((byte)find.Ground);
            }
        }

        public override void NetReceive(BinaryReader reader)
        {
            Finds.Clear();
            int count = reader.ReadByte();
            for (int i = 0; i < count; i++)
                Finds.Add(new BuriedFind(reader.ReadInt16(), reader.ReadInt16(), (BuriedGround)reader.ReadByte()));
        }
    }
}
