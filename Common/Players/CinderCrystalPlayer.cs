using System;
using System.IO;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SoADev.Common.Players
{
    // Вторая ступень маны после ванильных 200: съеденные Тлеющие кристаллы (CinderCrystal).
    // Огненные звёзды на экране рисует CinderManaOverlay
    public class CinderCrystalPlayer : ModPlayer
    {
        public const int MaxCrystals = 5;
        public const int ManaPerCrystal = 10;

        public int Crystals;

        public override void ModifyMaxStats(out StatModifier health, out StatModifier mana)
        {
            base.ModifyMaxStats(out health, out mana);
            mana.Base += Crystals * ManaPerCrystal;
        }

        public override void SaveData(TagCompound tag)
        {
            if (Crystals > 0)
                tag["cinderCrystals"] = Crystals;
        }

        public override void LoadData(TagCompound tag)
            => Crystals = Math.Clamp(tag.GetInt("cinderCrystals"), 0, MaxCrystals);

        public override void CopyClientState(ModPlayer targetCopy)
            => ((CinderCrystalPlayer)targetCopy).Crystals = Crystals;

        public override void SendClientChanges(ModPlayer clientPlayer)
        {
            if (((CinderCrystalPlayer)clientPlayer).Crystals != Crystals)
                SendCrystals(-1, Main.myPlayer);
        }

        public override void SyncPlayer(int toWho, int fromWho, bool newPlayer) => SendCrystals(toWho, fromWho);

        private void SendCrystals(int toWho, int fromWho)
        {
            ModPacket packet = Mod.GetPacket();
            packet.Write((byte)SoAPacketType.CinderCrystals);
            packet.Write((byte)Player.whoAmI);
            packet.Write((byte)Crystals);
            packet.Send(toWho, fromWho);
        }

        public static void ReceiveCrystals(BinaryReader reader, int sender)
        {
            int playerIndex = reader.ReadByte();
            int crystals = reader.ReadByte();

            // Сервер не верит клиенту на слово, чьё это состояние
            if (Main.netMode == NetmodeID.Server)
                playerIndex = sender;

            // Клиент ещё входит: игрок не подготовлен, состояние придёт повторно
            if (!Main.player[playerIndex].TryGetModPlayer(out CinderCrystalPlayer player))
                return;
            player.Crystals = Math.Clamp(crystals, 0, MaxCrystals);
            if (Main.netMode == NetmodeID.Server)
                player.SendCrystals(-1, playerIndex);
        }
    }
}
