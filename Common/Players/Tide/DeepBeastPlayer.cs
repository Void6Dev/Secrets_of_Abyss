using System.IO;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Common.Graphics.Atmosphere;

namespace SoADev.Common.Players
{
    // Сколько раз чудовище (DeepBeast) уже охотилось на этого персонажа в порту. Две встречи,
    // дальше оно ждёт во второй зоне: частый гость перестал бы пугать. Но после Мунлорда, пока у него
    // не вырван глаз (DeepBeast.Choke.cs, оружие «Дурной глаз»), изредка возвращается (AmbientMoments)
    public class DeepBeastPlayer : ModPlayer
    {
        public const int MaxMeetings = 2;

        public int Meetings;
        public bool TookEye;

        // За этим героем сейчас охотятся. Охоту ведёт его клиент, серверу она нужна, чтобы не подселять живность (ForestLife)
        public bool Hunted { get; private set; }

        public override void PostUpdate()
        {
            if (Main.dedServ || Player.whoAmI != Main.myPlayer || Hunted == DeepBeast.Hunting)
                return;
            Hunted = DeepBeast.Hunting;
            if (Main.netMode != NetmodeID.MultiplayerClient)
                return;
            ModPacket packet = Mod.GetPacket();
            packet.Write((byte)SoAPacketType.BeastHunt);
            packet.Write(Hunted);
            packet.Send();
        }

        internal static void ReceiveHunt(BinaryReader reader, int whoAmI)
        {
            bool hunted = reader.ReadBoolean();
            if (Main.netMode == NetmodeID.Server)
                Main.player[whoAmI].GetModPlayer<DeepBeastPlayer>().Hunted = hunted;
        }

        // Раньше Мунлорда взрыв в пасти его только прогоняет
        public static bool EyeLoose => NPC.downedMoonlord;

        public static bool Awaits(Player player)
            => !Sated(player) || EyeLoose && !player.GetModPlayer<DeepBeastPlayer>().TookEye;

        // Положенные встречи прошли. ahead — сколько ещё не засчитанных прибавить
        public static bool Sated(Player player, int ahead = 0)
            => player.GetModPlayer<DeepBeastPlayer>().Meetings + ahead >= MaxMeetings;

        public override void SaveData(TagCompound tag)
        {
            if (Meetings > 0)
                tag["deepBeastMeetings"] = Meetings;
            if (TookEye)
                tag["deepBeastTookEye"] = true;
        }

        public override void LoadData(TagCompound tag)
        {
            Meetings = tag.GetInt("deepBeastMeetings");
            TookEye = tag.GetBool("deepBeastTookEye");
        }
    }
}
