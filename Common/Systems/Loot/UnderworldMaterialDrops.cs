using Terraria;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Content.Items.Materials.Ores;

namespace SoA.Common.Systems.Loot
{
    // Лавовый осколок с ванильных врагов Преисподней — частый дроп: на Когти (12) уходит порядка
    // двух десятков убийств. Звезда ада с врагов не падает: она с неба (HellStarfall)
    // и из Теневых сундуков (ShadowChestLoot)
    public class UnderworldMaterialDrops : GlobalNPC
    {
        public override void ModifyNPCLoot(NPC npc, NPCLoot npcLoot)
        {
            int shard = ModContent.ItemType<LavaShard>();

            switch (npc.type)
            {
                case NPCID.FireImp:
                    npcLoot.Add(ItemDropRule.Common(shard, 3, 1, 2));
                    break;

                case NPCID.LavaSlime:
                    npcLoot.Add(ItemDropRule.Common(shard, 3, 1, 2));
                    break;

                case NPCID.Hellbat:
                case NPCID.Lavabat:
                    npcLoot.Add(ItemDropRule.Common(shard, 4));
                    break;

                case NPCID.Demon:
                    npcLoot.Add(ItemDropRule.Common(shard, 2, 2, 3));
                    break;

                case NPCID.VoodooDemon:
                    npcLoot.Add(ItemDropRule.Common(shard, 2, 2, 3));
                    break;

                case NPCID.BoneSerpentHead: // лут змея висит на голове
                    npcLoot.Add(ItemDropRule.Common(shard, 2, 2, 4));
                    break;

                case NPCID.RedDevil:
                    npcLoot.Add(ItemDropRule.Common(shard, 2, 2, 4));
                    break;
            }
        }
    }
}
