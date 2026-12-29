using System;
using Terraria;

namespace SoADev.Common.Systems.Fishing
{
    // Ступени мира для журнала смотрительницы: часть улова ждёт следующей
    public enum WorldStage : byte
    {
        Now,
        Skeletron,
        Hardmode,
        MoonLord,
    }

    public static class WorldStages
    {
        // Флаги идут по ступеням: у Скелетрона первые SkeletronFlags, у хардмода ещё один, дальше все
        private const int SkeletronFlags = 6;

        public static bool IsPast(WorldStage stage) => stage switch
        {
            WorldStage.Skeletron => NPC.downedBoss3,
            WorldStage.Hardmode => Main.hardMode,
            WorldStage.MoonLord => NPC.downedMoonlord,
            _ => true,
        };

        // Изменит ли ступень хоть что-то в мире, каков он сейчас
        public static bool AddsAnything(WorldStage stage) => Array.IndexOf(Flags, false, 0, Count(stage)) >= 0;

        // Мир притворяется дошедшим до ступени, пока не вызван Dispose
        public static Pretence Pretend(WorldStage stage) => new(stage);

        public readonly ref struct Pretence
        {
            private readonly bool[] _was;

            internal Pretence(WorldStage stage)
            {
                _was = Flags;
                bool[] flags = Flags;
                Array.Fill(flags, true, 0, Count(stage));
                Flags = flags;
            }

            public void Dispose() => Flags = _was;
        }

        private static int Count(WorldStage stage) => stage switch
        {
            WorldStage.Now => 0,
            WorldStage.Skeletron => SkeletronFlags,
            WorldStage.Hardmode => SkeletronFlags + 1,
            _ => Flags.Length,
        };

        private static bool[] Flags
        {
            get =>
            [
                NPC.downedSlimeKing, NPC.downedBoss1, NPC.downedBoss2, NPC.downedQueenBee, NPC.downedDeerclops, NPC.downedBoss3,
                Main.hardMode,
                NPC.downedQueenSlime, NPC.downedMechBossAny, NPC.downedMechBoss1, NPC.downedMechBoss2, NPC.downedMechBoss3,
                NPC.downedPlantBoss, NPC.downedGolemBoss, NPC.downedFishron, NPC.downedEmpressOfLight,
                NPC.downedAncientCultist, NPC.downedMoonlord,
            ];
            set
            {
                int i = 0;
                NPC.downedSlimeKing = value[i++];
                NPC.downedBoss1 = value[i++];
                NPC.downedBoss2 = value[i++];
                NPC.downedQueenBee = value[i++];
                NPC.downedDeerclops = value[i++];
                NPC.downedBoss3 = value[i++];
                Main.hardMode = value[i++];
                NPC.downedQueenSlime = value[i++];
                NPC.downedMechBossAny = value[i++];
                NPC.downedMechBoss1 = value[i++];
                NPC.downedMechBoss2 = value[i++];
                NPC.downedMechBoss3 = value[i++];
                NPC.downedPlantBoss = value[i++];
                NPC.downedGolemBoss = value[i++];
                NPC.downedFishron = value[i++];
                NPC.downedEmpressOfLight = value[i++];
                NPC.downedAncientCultist = value[i++];
                NPC.downedMoonlord = value[i];
            }
        }
    }
}
