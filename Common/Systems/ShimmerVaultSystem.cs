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
using SoADev.Content.Items.Consumables.Keys;

namespace SoADev.Common.Systems
{
    // Камера с мерцанием после генерации (ShimmerVaultPass): где она, заперты ли Врата.
    //
    // Врата отпирает AetherKey: он лежит в эфириевом гроте (AetherGrottoPass), а пока врата
    // заперты, падает и с Пустотного скитальца. Ключ тратится, врата исчезают навсегда,
    // за ними остаётся плёнка из пузырей — сломать её нельзя, иначе море зальёт камеру.
    //
    // Зону Эфира ванила включает только ниже worldSurface + 50, а камера выше, поэтому
    // внутри неё включаем сами
    public class ShimmerVaultSystem : ModSystem
    {
        private const float OpenRangePx = 400f;
        private const int RefuseCooldown = 20;
        private static readonly Color KeyGlow = new(215, 160, 255);

        public static bool Placed { get; private set; }
        public static bool Opened { get; private set; }
        public static Rectangle Neck { get; private set; }      // ход за плёнкой и колодец
        public static Rectangle Chamber { get; private set; }
        public static Rectangle Gate { get; private set; }
        public static Rectangle Film { get; private set; }

        private static uint _lastRefuse;

        public static bool Contains(Vector2 world)
        {
            Point tile = world.ToTileCoordinates();
            return Placed && (Neck.Contains(tile) || Chamber.Contains(tile));
        }

        internal static void Register(Rectangle neck, Rectangle chamber, Rectangle gate, Rectangle film)
        {
            Placed = true;
            Opened = false;
            Neck = neck;
            Chamber = chamber;
            Gate = gate;
            Film = film;
        }

        public override void ClearWorld()
        {
            Placed = Opened = false;
            Neck = Chamber = Gate = Film = Rectangle.Empty;
        }

        public override void SaveWorldData(TagCompound tag)
        {
            if (!Placed)
                return;
            var areas = new List<int>();
            foreach (Rectangle r in new[] { Neck, Chamber, Gate, Film })
                areas.AddRange(new[] { r.X, r.Y, r.Width, r.Height });
            tag["areas"] = areas;
            if (Opened)
                tag["opened"] = true;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            IList<int> a = tag.GetList<int>("areas");
            if (a.Count < 16)
                return;
            Rectangle At(int i) => new(a[i], a[i + 1], a[i + 2], a[i + 3]);
            Register(At(0), At(4), At(8), At(12));
            Opened = tag.ContainsKey("opened");
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.Write(Placed);
            if (!Placed)
                return;
            writer.Write(Opened);
            foreach (Rectangle r in new[] { Neck, Chamber, Gate, Film })
            {
                writer.Write((short)r.X);
                writer.Write((short)r.Y);
                writer.Write((byte)r.Width);
                writer.Write((byte)r.Height);
            }
        }

        public override void NetReceive(BinaryReader reader)
        {
            bool wasLocked = Placed && !Opened;
            Placed = reader.ReadBoolean();
            if (!Placed)
                return;
            Opened = reader.ReadBoolean();
            Rectangle Next() => new(reader.ReadInt16(), reader.ReadInt16(), reader.ReadByte(), reader.ReadByte());
            Neck = Next();
            Chamber = Next();
            Gate = Next();
            Film = Next();
            if (wasLocked && Opened)
                OpenEffects();
        }

        // ---------- Врата ----------

        // ПКМ по вратам. Ключ тратит клиент, врата снимает сервер
        public static void Interact()
        {
            if (!Placed || Opened)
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

            SoundEngine.PlaySound(SoundID.Unlock, center);
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
                packet.Write((byte)SoAPacketType.AetherGateOpen);
                packet.Send();
                return;
            }
            Open();
            OpenEffects();
        }

        internal static void ReceiveOpen(int sender)
        {
            if (Main.netMode != NetmodeID.Server || !Placed || Opened
                || Main.player[sender].Distance(Gate.Center.ToWorldCoordinates()) > OpenRangePx)
                return;
            Open();
            NetMessage.SendTileSquare(-1, Gate.X, Gate.Y, Gate.Width, Gate.Height);
            NetMessage.SendData(MessageID.WorldData);
        }

        // Проём сразу заливается водой: пустой карман её засосало бы рывком
        internal static void Open()
        {
            Opened = true;
            for (int x = Gate.Left; x < Gate.Right; x++)
            {
                for (int y = Gate.Top; y < Gate.Bottom; y++)
                {
                    Tile tile = Main.tile[x, y];
                    tile.HasTile = false;
                    tile.LiquidType = LiquidID.Water;
                    tile.LiquidAmount = 255;
                }
            }
            for (int x = Gate.Left; x < Gate.Right; x++)
            {
                for (int y = Gate.Top; y < Gate.Bottom; y++)
                {
                    WorldGen.SquareTileFrame(x, y);
                    Liquid.AddWater(x, y);
                }
            }
        }

        private static void OpenEffects()
        {
            if (Main.dedServ)
                return;
            Vector2 center = Gate.Center.ToWorldCoordinates();
            SoundEngine.PlaySound(SoundID.Shatter with { Pitch = -0.5f, Volume = 0.8f }, center);
            SoundEngine.PlaySound(SoundID.Item29 with { Pitch = -0.4f, Volume = 0.6f }, center);
            for (int x = Gate.Left; x < Gate.Right; x++)
            {
                for (int y = Gate.Top; y < Gate.Bottom; y++)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        Dust d = Dust.NewDustDirect(new Vector2(x, y) * 16f, 16, 16, DustID.ShimmerSpark);
                        d.velocity *= 0.8f;
                        d.noGravity = true;
                    }
                }
            }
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
