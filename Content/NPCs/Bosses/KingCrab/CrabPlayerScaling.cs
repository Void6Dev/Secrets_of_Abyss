using System.IO;
using Terraria;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Здоровье короля и свиты растёт с числом игроков на сервере тем же множителем, что у ванильных боссов
    // (один — 1, двое — 1.35, трое — 1.92, четверо — 2.63), но во всех режимах: ApplyDifficultyAndPlayerScaling
    // в Classic не зовётся вовсе. Считает сервер один раз при появлении, клиентам число приходит по сети
    internal static class CrabPlayerScaling
    {
        // Из OnSpawn: сложность мира в lifeMax уже учтена
        public static void Apply(NPC npc)
        {
            npc.lifeMax = (int)(npc.lifeMax * NPC.GetBalance());
            npc.life = npc.lifeMax;
        }

        // life вместе с lifeMax: полное здоровье ваниль шлёт одним флагом, и клиент ставит свой, не выросший максимум
        public static void Write(NPC npc, BinaryWriter writer)
        {
            writer.Write(npc.lifeMax);
            writer.Write(npc.life);
        }

        public static void Read(NPC npc, BinaryReader reader)
        {
            npc.lifeMax = reader.ReadInt32();
            npc.life = reader.ReadInt32();
        }
    }
}
