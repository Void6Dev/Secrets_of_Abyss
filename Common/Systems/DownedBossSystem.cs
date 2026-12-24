using System.IO;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SoA.Common.Systems
{
    // Флаги убитых боссов мода: сохраняются в мире и синхронизируются в мультиплеере
    public class DownedBossSystem : ModSystem
    {
        public static bool downedKingCrab;
        public static bool downedDrownedElder;
        public static bool downedVoidWanderer;
        // Полное появление короля уже показано в этом мире: дальше — короткая версия,
        // даже если победы ещё не было (иначе каждая попытка начиналась с 10 с сцены)
        public static bool seenKingCrabIntro;

        public override void ClearWorld()
        {
            downedKingCrab = false;
            downedDrownedElder = false;
            downedVoidWanderer = false;
            seenKingCrabIntro = false;
        }

        public override void SaveWorldData(TagCompound tag)
        {
            if (downedKingCrab)
                tag["downedKingCrab"] = true;
            if (downedDrownedElder)
                tag["downedDrownedElder"] = true;
            if (downedVoidWanderer)
                tag["downedVoidWanderer"] = true;
            if (seenKingCrabIntro)
                tag["seenKingCrabIntro"] = true;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            downedKingCrab = tag.ContainsKey("downedKingCrab");
            downedDrownedElder = tag.ContainsKey("downedDrownedElder");
            downedVoidWanderer = tag.ContainsKey("downedVoidWanderer");
            seenKingCrabIntro = tag.ContainsKey("seenKingCrabIntro");
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.Write(downedKingCrab);
            writer.Write(seenKingCrabIntro);
            writer.Write(downedDrownedElder);
            writer.Write(downedVoidWanderer);
        }

        public override void NetReceive(BinaryReader reader)
        {
            downedKingCrab = reader.ReadBoolean();
            seenKingCrabIntro = reader.ReadBoolean();
            downedDrownedElder = reader.ReadBoolean();
            downedVoidWanderer = reader.ReadBoolean();
        }
    }
}
