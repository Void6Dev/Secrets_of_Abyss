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
using Terraria.GameContent.ItemDropRules;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Content.Items.Consumables.Keys;
using SoADev.Content.Tiles.Shrines;

namespace SoADev.Common.Systems
{
    // Камера с мерцанием после генерации (ShimmerVaultPass): где она, заперты ли Врата.
    //
    // Врата отпирает AetherKey: он лежит в эфириевом гроте (AetherGrottoPass), а пока врата
    // заперты, падает и с Пустотного скитальца. Ключ тратится, створы расходятся и уходят в камень
    // навсегда (сцена — AetherGateOpening), за ними остаётся плёнка из пузырей — сломать её нельзя,
    // иначе море зальёт камеру.
    //
    // Зону Эфира ванила включает только ниже worldSurface + 50, а камера выше, поэтому
    // внутри неё включаем сами
    public class ShimmerVaultSystem : ModSystem
    {
        private const float OpenRangePx = 400f;
        private const int RefuseCooldown = 20;
        private const int AnswerWait = 60;                      // клиент ждёт ответа сервера и второй ключ не тратит
        private static readonly Color KeyGlow = new(215, 160, 255);

        public static bool Placed { get; private set; }
        public static bool Opened { get; private set; }         // уже с начала сцены: второй ключ не нужен
        public static Rectangle Neck { get; private set; }      // ход за плёнкой и колодец
        public static Rectangle Chamber { get; private set; }
        public static Rectangle Gate { get; private set; }
        public static Rectangle Film { get; private set; }
        public static int PoolTop { get; private set; }         // верхняя строка озера
        public static Rectangle Island { get; private set; }    // островок посреди озера вместе с ножкой; пусто — его нет

        private const int MinPoolRow = 5;                       // строка озера, а не капля мерцания в ней

        private const int NoScene = -1;
        private static int _openAge = NoScene;                  // тик сцены открытия, сервер и одиночная игра
        private static uint _lastRefuse;
        private static uint _asked;

        public static bool Contains(Vector2 world)
        {
            Point tile = world.ToTileCoordinates();
            return Placed && (Neck.Contains(tile) || Chamber.Contains(tile));
        }

        internal static void Register(Rectangle neck, Rectangle chamber, Rectangle gate, Rectangle film, int poolTop)
        {
            Placed = true;
            Opened = false;
            _openAge = NoScene;
            Neck = neck;
            Chamber = chamber;
            Gate = gate;
            Film = film;
            PoolTop = poolTop;
            Island = Rectangle.Empty;
        }

        internal static void SetIsland(Rectangle island) => Island = island;

        // Миры, созданные до того, как строка озера стала храниться
        private static int FindPool(Rectangle chamber)
        {
            for (int y = chamber.Top; y < chamber.Bottom; y++)
            {
                int count = 0;
                for (int x = chamber.Left; x < chamber.Right; x++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.LiquidAmount > 0 && tile.LiquidType == LiquidID.Shimmer && ++count >= MinPoolRow)
                        return y;
                }
            }
            return chamber.Bottom;
        }

        public override void ClearWorld()
        {
            Placed = Opened = false;
            _openAge = NoScene;
            Neck = Chamber = Gate = Film = Island = Rectangle.Empty;
            PoolTop = 0;
        }

        public override void SaveWorldData(TagCompound tag)
        {
            if (!Placed)
                return;
            var areas = new List<int>();
            foreach (Rectangle r in new[] { Neck, Chamber, Gate, Film, Island })
                areas.AddRange(new[] { r.X, r.Y, r.Width, r.Height });
            tag["areas"] = areas;
            tag["pool"] = PoolTop;
            if (Opened)
                tag["opened"] = true;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            IList<int> a = tag.GetList<int>("areas");
            if (a.Count < 16)
                return;
            Rectangle At(int i) => new(a[i], a[i + 1], a[i + 2], a[i + 3]);
            Register(At(0), At(4), At(8), At(12), tag.ContainsKey("pool") ? tag.GetInt("pool") : FindPool(At(4)));
            if (a.Count >= 20)
                Island = At(16);
            Opened = tag.ContainsKey("opened");
            // Вышли посреди сцены: остаток врат снимет первый же тик
            if (Opened)
                _openAge = AetherGateOpening.Slam;
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.Write(Placed);
            if (!Placed)
                return;
            writer.Write(Opened);
            writer.Write((short)PoolTop);
            foreach (Rectangle r in new[] { Neck, Chamber, Gate, Film, Island })
            {
                writer.Write((short)r.X);
                writer.Write((short)r.Y);
                writer.Write((byte)r.Width);
                writer.Write((byte)r.Height);
            }
        }

        public override void NetReceive(BinaryReader reader)
        {
            Placed = reader.ReadBoolean();
            if (!Placed)
                return;
            Opened = reader.ReadBoolean();
            PoolTop = reader.ReadInt16();
            Rectangle Next() => new(reader.ReadInt16(), reader.ReadInt16(), reader.ReadByte(), reader.ReadByte());
            Neck = Next();
            Chamber = Next();
            Gate = Next();
            Film = Next();
            Island = Next();
        }

        // ---------- Врата ----------

        // ПКМ по вратам. Ключ тратит клиент, врата открывает сервер
        public static void Interact()
        {
            bool waiting = Main.netMode == NetmodeID.MultiplayerClient && Main.GameUpdateCount - _asked < AnswerWait;
            if (!Placed || Opened || AetherGateView.IsPlaying || waiting)
                return;

            Vector2 center = Gate.Center.ToWorldCoordinates();
            int key = ModContent.ItemType<AetherKey>();
            if (!Main.LocalPlayer.ConsumeItem(key))
            {
                if (Main.GameUpdateCount - _lastRefuse < RefuseCooldown)
                    return;
                _lastRefuse = Main.GameUpdateCount;
                SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.6f, Volume = 0.8f }, center);
                WorldIconPing.ShowItem(center - new Vector2(0f, 24f), key, glow: KeyGlow);
                return;
            }

            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
                packet.Write((byte)SoAPacketType.AetherGateOpen);
                packet.Send();
                _asked = Main.GameUpdateCount;
                return;
            }
            BeginOpening();
            AetherGateView.Start(Main.myPlayer);
        }

        // Сервер: игрок отпер врата. Клиенты: кто отпер, чтобы ключ вылетел из его рук
        internal static void ReceiveOpen(BinaryReader reader, int sender)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                AetherGateView.Start(reader.ReadByte());
                return;
            }
            if (!Placed || Opened || Main.player[sender].Distance(Gate.Center.ToWorldCoordinates()) > OpenRangePx)
                return;

            BeginOpening();
            ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
            packet.Write((byte)SoAPacketType.AetherGateOpen);
            packet.Write((byte)sender);
            packet.Send();
            NetMessage.SendData(MessageID.WorldData);
        }

        private static void BeginOpening()
        {
            Opened = true;
            _openAge = 0;
        }

        // Снова запирает врата: только для проверки сцены (/soashimmer close)
        internal static void Relock()
        {
            Opened = false;
            _openAge = NoScene;
            for (int x = Gate.Left; x < Gate.Right; x++)
            {
                for (int y = Gate.Top; y < Gate.Bottom; y++)
                {
                    Tile tile = Main.tile[x, y];
                    ushort wall = tile.WallType;
                    tile.ResetToType((ushort)ModContent.TileType<AetherGate_tile>());
                    tile.WallType = wall;
                    tile.LiquidAmount = 0;
                }
            }
            WorldGen.RangeFrame(Gate.Left - 1, Gate.Top - 1, Gate.Right, Gate.Bottom);
        }

        // Только одиночная игра и сервер
        public override void PostUpdateWorld()
        {
            if (_openAge == NoScene)
                return;
            _openAge++;

            bool changed = false;
            for (int y = Gate.Top; y < Gate.Bottom; y++)
            {
                if (AetherGateOpening.RowFree(y - Gate.Top, Gate.Height, _openAge))
                    changed |= FloodRow(y);
            }
            if (changed && Main.netMode == NetmodeID.Server)
                NetMessage.SendTileSquare(-1, Gate.X, Gate.Y, Gate.Width, Gate.Height);
            if (_openAge >= AetherGateOpening.Slam)
                _openAge = NoScene;
        }

        // Проём сразу заливается водой: пустой карман её засосало бы рывком
        private static bool FloodRow(int y)
        {
            int gate = ModContent.TileType<AetherGate_tile>();
            bool changed = false;
            for (int x = Gate.Left; x < Gate.Right; x++)
            {
                Tile tile = Main.tile[x, y];
                if (!tile.HasTile || tile.TileType != gate)
                    continue;
                tile.HasTile = false;
                tile.LiquidType = LiquidID.Water;
                tile.LiquidAmount = 255;
                changed = true;
            }
            for (int x = Gate.Left; changed && x < Gate.Right; x++)
            {
                WorldGen.SquareTileFrame(x, y);
                Liquid.AddWater(x, y);
            }
            return changed;
        }

        // ---------- Зона Эфира ----------

        public override void Load() => On_Player.UpdateBiomes += AetherZoneInside;

        private static void AetherZoneInside(On_Player.orig_UpdateBiomes orig, Player self)
        {
            orig(self);
            if (Contains(self.Center))
                self.ZoneShimmer = true;
        }
    }

    // Мерцание роняет игрока сквозь блоки до ближайшей пустоты, а под камерой Чёрный лес:
    // нырок в озеро обходил бы первую печать. Внутри игрок в мерцании плавает
    public class ShimmerVaultPlayer : ModPlayer
    {
        public override void PostUpdateEquips()
        {
            if (ShimmerVaultSystem.Contains(Player.Center))
                Player.shimmerImmune = true;
        }
    }

    // Плёнка за вратами держит море, поэтому не ломается и не заменяется
    public class ShimmerVaultTileLock : GlobalTile
    {
        private static bool Locked(int i, int j) => ShimmerVaultSystem.Placed && ShimmerVaultSystem.Film.Contains(i, j);

        public override bool CanKillTile(int i, int j, int type, ref bool blockDamaged) => !Locked(i, j);

        public override bool CanExplode(int i, int j, int type) => !Locked(i, j);

        public override bool CanReplace(int i, int j, int type, int tileTypeBeingPlaced) => !Locked(i, j);
    }

    // Ключ со Скитальца нужен, только пока врата заперты
    public class AetherKeyDrop : IItemDropRuleCondition
    {
        public bool CanDrop(DropAttemptInfo info) => ShimmerVaultSystem.Placed && !ShimmerVaultSystem.Opened;

        public bool CanShowItemDropInUI() => true;

        public string GetConditionDescription() => Language.GetTextValue("Mods.SoADev.Misc.AetherKeyDrop");
    }
}
