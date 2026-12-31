using System.IO;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SoADev.Common.Systems.Telescope
{
    // Счёт ночей этого мира: по нему планеты переползают по небу и прилетают кометы (TelescopeView.Bodies.cs).
    // Считает сервер, хранит мир, у всех одинаково: сама комета — чистая функция номера ночи и мира
    public class SkyNights : ModSystem
    {
        private const int CometEvery = 8, CometStays = 3;       // ночей: не больше одной кометы на столько, висит столько

        internal static int Count;
        private static bool? _day;

        internal static int Hash(int a, int b)
        {
            uint h = (uint)a * 374761393u + (uint)b * 668265263u;
            h = (h ^ h >> 13) * 1274126177u;
            return (int)((h ^ h >> 16) & 0x7fffffff);
        }

        // Есть ли сегодня комета: night — которую ночь висит, seed — её собственное число
        internal static bool Comet(out int night, out int seed)
        {
            seed = Hash(Main.worldID, Count / CometEvery);
            night = Count % CometEvery - seed / 4 % (CometEvery - CometStays + 1);
            return seed % 4 != 0 && night is >= 0 and < CometStays;
        }

        // Для dev-команды: промотать до ночи с кометой
        internal static void SkipToComet()
        {
            for (int i = 0; i < CometEvery * 40 && !Comet(out _, out _); i++)
                Count++;
        }

        public override void ClearWorld()
        {
            Count = 0;
            _day = null;
        }

        public override void PostUpdateTime()
        {
            if (Main.gameMenu || Main.netMode == NetmodeID.MultiplayerClient)
                return;
            bool dusk = _day == true && !Main.dayTime;
            _day = Main.dayTime;
            if (!dusk)
                return;
            Count++;
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.WorldData);
        }

        public override void SaveWorldData(TagCompound tag)
        {
            if (Count > 0)
                tag["skyNights"] = Count;
        }

        public override void LoadWorldData(TagCompound tag) => Count = tag.GetInt("skyNights");

        public override void NetSend(BinaryWriter writer) => writer.Write(Count);
        public override void NetReceive(BinaryReader reader) => Count = reader.ReadInt32();
    }
}
