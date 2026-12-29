using Terraria;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Materials.MonsterDrops;

namespace SoADev.Common.Systems.Loot
{
    // Душа слияния — ровно одна со Стены плоти: в классике падает с самой Стены,
    // в эксперте/мастере лежит в её мешке (каждому игроку свой)
    public class SoulOfFusionNPCDrop : GlobalNPC
    {
        public override bool AppliesToEntity(NPC npc, bool lateInstantiation) => npc.type == NPCID.WallofFlesh;

        public override void ModifyNPCLoot(NPC npc, NPCLoot npcLoot)
        {
            npcLoot.Add(ItemDropRule.ByCondition(new Conditions.NotExpert(), ModContent.ItemType<SoulOfFusion>()));
        }
    }

    public class SoulOfFusionBagDrop : GlobalItem
    {
        public override bool AppliesToEntity(Item item, bool lateInstantiation) => item.type == ItemID.WallOfFleshBossBag;

        public override void ModifyItemLoot(Item item, ItemLoot itemLoot)
        {
            itemLoot.Add(ItemDropRule.Common(ModContent.ItemType<SoulOfFusion>()));
        }
    }
}
