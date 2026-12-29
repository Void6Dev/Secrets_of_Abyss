using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Common.Graphics;
using SoADev.Common.Utils;
using SoADev.Content.Items.Consumables.Keys;

namespace SoADev.Common.Systems
{
    // Хозяин запертого дома. Номер уходит в сейв и по сети — новых добавлять в конец
    public enum VillageResident : byte
    {
        Netmaker,    // ключ носит Утонувший житель
        Fisherman,   // ключ вылавливается в озере
        Elder,       // ключ роняет сам Утонувший староста
        Diver,       // ключ в сундуке на дне родника
    }

    // Запертые дома деревни на озере. Пока дом не открыт ключом хозяина, он не ломается
    // (стены, крыша, пол под ним), двери не открываются никому — ни игроку, ни зомби, ни проводам, —
    // а сундук нельзя открыть сквозь стену. Ключ тратится, открывается весь дом сразу.
    // Дома раздаёт FishingVillagePass; в мирах, созданных раньше, их нет, и ничего не заперто
    public class VillageLockSystem : ModSystem
    {
        private const int RefuseCooldown = 20;
        private const float UnlockReach = 400f;   // дальше сервер игроку не верит

        public class House
        {
            public VillageResident Owner;
            public Rectangle Area;   // в тайлах, вместе с рядом настила под домом
            public bool Locked;
        }

        private static readonly List<House> _houses = new();
        private static uint _lastRefuse;

        public static IReadOnlyList<House> Houses => _houses;

        public static int KeyOf(VillageResident owner) => owner switch
        {
            VillageResident.Netmaker => ModContent.ItemType<NetmakerKey>(),
            VillageResident.Fisherman => ModContent.ItemType<FishermanKey>(),
            VillageResident.Elder => ModContent.ItemType<ElderKey>(),
            _ => ModContent.ItemType<DiverKey>(),
        };

        public static bool IsLocked(VillageResident owner)
        {
            foreach (House house in _houses)
            {
                if (house.Owner == owner && house.Locked)
                    return true;
            }
            return false;
        }

        // Ключ ещё нужен: дом заперт, и ни у кого в мире его ключа на руках нет
        public static bool KeyWanted(VillageResident owner)
        {
            if (!IsLocked(owner))
                return false;
            int key = KeyOf(owner);
            foreach (Player player in Main.ActivePlayers)
            {
                if (player.HasItem(key))
                    return false;
            }
            return true;
        }

        public static House LockedAt(int i, int j)
        {
            foreach (House house in _houses)
            {
                if (house.Locked && house.Area.Contains(i, j))
                    return house;
            }
            return null;
        }

        internal static void Register(VillageResident owner, Rectangle area)
            => _houses.Add(new House { Owner = owner, Area = area, Locked = true });

        // ---------- Мир и сеть ----------

        public override void ClearWorld() => _houses.Clear();

        public override void SaveWorldData(TagCompound tag)
        {
            if (_houses.Count == 0)
                return;
            var list = new List<TagCompound>();
            foreach (House house in _houses)
            {
                list.Add(new TagCompound
                {
                    ["owner"] = (byte)house.Owner,
                    ["x"] = house.Area.X,
                    ["y"] = house.Area.Y,
                    ["w"] = house.Area.Width,
                    ["h"] = house.Area.Height,
                    ["locked"] = house.Locked,
                });
            }
            tag["villageHouses"] = list;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            _houses.Clear();
            foreach (TagCompound entry in tag.GetList<TagCompound>("villageHouses"))
            {
                _houses.Add(new House
                {
                    Owner = (VillageResident)entry.GetByte("owner"),
                    Area = new Rectangle(entry.GetInt("x"), entry.GetInt("y"), entry.GetInt("w"), entry.GetInt("h")),
                    Locked = entry.GetBool("locked"),
                });
            }
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.Write((byte)_houses.Count);
            foreach (House house in _houses)
            {
                writer.Write((byte)house.Owner);
                writer.Write(house.Area.X);
                writer.Write(house.Area.Y);
                writer.Write((short)house.Area.Width);
                writer.Write((short)house.Area.Height);
                writer.Write(house.Locked);
            }
        }

        public override void NetReceive(BinaryReader reader)
        {
            _houses.Clear();
            int count = reader.ReadByte();
            for (int i = 0; i < count; i++)
            {
                _houses.Add(new House
                {
                    Owner = (VillageResident)reader.ReadByte(),
                    Area = new Rectangle(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt16(), reader.ReadInt16()),
                    Locked = reader.ReadBoolean(),
                });
            }
        }

        // ---------- Замок ----------

        public override void Load()
        {
            On_WorldGen.OpenDoor += OpenDoor;
            On_Player.TileInteractionsUse += TileInteractionsUse;
        }

        // Любой, кто открывает дверь сам: зомби, жители, провода, автодвери, чужой клиент
        private static bool OpenDoor(On_WorldGen.orig_OpenDoor orig, int i, int j, int direction)
            => LockedAt(i, j) == null && orig(i, j, direction);

        // Правый клик игрока. Дверь с ключом отпирается и тут же открывается ванильным кодом;
        // сервер узнаёт о ключе раньше, чем придёт ванильное сообщение о двери
        private static void TileInteractionsUse(On_Player.orig_TileInteractionsUse orig, Player self, int myX, int myY)
        {
            House house = LockedAt(myX, myY);
            if (house == null)
            {
                orig(self, myX, myY);
                return;
            }
            if (!self.tileInteractAttempted || !self.releaseUseTile)
                return;

            Vector2 at = new(myX * 16 + 8, myY * 16 + 8);
            bool door = TileLoader.OpenDoorID(Main.tile[myX, myY]) >= 0;
            if (!door || !self.ConsumeItem(KeyOf(house.Owner)))
            {
                Refuse(at, house, door ? SoundID.DoorClosed with { Pitch = 0.5f, Volume = 0.7f } : SoundID.Tink);
                return;
            }

            house.Locked = false;
            SoundEngine.PlaySound(SoundID.Unlock, at);
            for (int k = 0; k < 12; k++)
            {
                Dust d = Dust.NewDustDirect(at - new Vector2(8f), 16, 16, DustID.Iron);
                d.velocity *= 0.6f;
            }
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
                packet.Write((byte)SoAPacketType.HouseUnlock);
                packet.Write((byte)house.Owner);
                packet.Send();
            }
            orig(self, myX, myY);
        }

        // Сервер: клиент отпер дом. Ключ уже потрачен на клиенте
        internal static void ReceiveUnlock(BinaryReader reader, int sender)
        {
            var owner = (VillageResident)reader.ReadByte();
            if (Main.netMode != NetmodeID.Server)
                return;
            foreach (House house in _houses)
            {
                if (house.Owner != owner || !house.Locked
                    || Main.player[sender].Distance(house.Area.Center.ToWorldCoordinates()) > UnlockReach)
                    continue;
                house.Locked = false;
                NetMessage.SendData(MessageID.WorldData);
                return;
            }
        }

        // Ответ без слов: звук и над клеткой — ключ, которым дом открывается. Хуки ломания
        // зовутся каждый кадр замаха, поэтому не чаще раза в RefuseCooldown тиков
        internal static void Refuse(Vector2 at, House house, SoundStyle sound)
        {
            if (Main.dedServ || Main.GameUpdateCount - _lastRefuse < RefuseCooldown)
                return;
            _lastRefuse = Main.GameUpdateCount;
            SoundEngine.PlaySound(sound, at);
            WorldIconPing.ShowItem(at - new Vector2(0f, 26f), KeyOf(house.Owner), glow: new Color(255, 215, 120));
        }

        // Хуки ломания зовутся и для проверок, поэтому отвечаем, только если игрок сам бьёт эту клетку
        internal static bool Blocked(int i, int j)
        {
            House house = LockedAt(i, j);
            if (house == null)
                return false;
            if (!Main.dedServ && !Main.gameMenu && Player.tileTargetX == i && Player.tileTargetY == j
                && Main.LocalPlayer.ItemAnimationActive)
                Refuse(new Vector2(i * 16 + 8, j * 16 + 8), house, SoundID.Tink with { Pitch = -0.2f, Volume = 0.8f });
            return true;
        }
    }

    public class VillageTileLock : GlobalTile
    {
        public override bool CanKillTile(int i, int j, int type, ref bool blockDamaged)
            => !VillageLockSystem.Blocked(i, j);

        public override bool CanExplode(int i, int j, int type) => VillageLockSystem.LockedAt(i, j) == null;

        public override bool Slope(int i, int j, int type) => !VillageLockSystem.Blocked(i, j);

        public override bool CanReplace(int i, int j, int type, int tileTypeBeingPlaced) => !VillageLockSystem.Blocked(i, j);

        // Как у запертых сундуков: курсор на двери показывает, чем её открыть
        public override void MouseOver(int i, int j, int type)
        {
            if (TileLoader.OpenDoorID(Main.tile[i, j]) < 0)
                return;
            VillageLockSystem.House house = VillageLockSystem.LockedAt(i, j);
            if (house == null)
                return;
            Player player = Main.LocalPlayer;
            player.noThrow = 2;
            player.cursorItemIconEnabled = true;
            player.cursorItemIconID = VillageLockSystem.KeyOf(house.Owner);
        }
    }

    public class VillageWallLock : GlobalWall
    {
        public override void KillWall(int i, int j, int type, ref bool fail)
        {
            if (VillageLockSystem.Blocked(i, j))
                fail = true;
        }

        public override bool CanExplode(int i, int j, int type) => VillageLockSystem.LockedAt(i, j) == null;
    }
}
