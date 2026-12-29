using System.Collections.Generic;
using Terraria;
using Terraria.GameContent.Bestiary;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Content.Items.Materials.MonsterDrops;

namespace SoADev.Common.Systems.Loot
{
    // Странная материя: 1% с любого врага в данже после Голема, кроме боссов (и с врагов других модов), 10% с самого Голема.
    // С Голема в классике падает прямо с него, в эксперте/мастере лежит в мешке (каждому игроку свой бросок)
    public class StrangeMatterNPCDrop : GlobalNPC
    {
        public const int DungeonChance = 100;
        public const int GolemChance = 10;

        public override void ModifyGlobalLoot(GlobalLoot globalLoot)
            => globalLoot.Add(ItemDropRule.ByCondition(new DungeonAfterGolem(), ModContent.ItemType<StrangeMatter>(), DungeonChance));

        public override void ModifyNPCLoot(NPC npc, NPCLoot npcLoot)
        {
            if (npc.type == NPCID.Golem)
                npcLoot.Add(ItemDropRule.ByCondition(new Conditions.NotExpert(), ModContent.ItemType<StrangeMatter>(), GolemChance));
        }
    }

    public class StrangeMatterBagDrop : GlobalItem
    {
        public override bool AppliesToEntity(Item item, bool lateInstantiation) => item.type == ItemID.GolemBossBag;

        public override void ModifyItemLoot(Item item, ItemLoot itemLoot)
            => itemLoot.Add(ItemDropRule.Common(ModContent.ItemType<StrangeMatter>(), StrangeMatterNPCDrop.GolemChance));
    }

    // Бестиарий не показывает общие правила (Merge берёт дроп без них), поэтому строку с шансом
    // дописываем сами всем, у кого в записи стоит биом «Данж», — подходят и враги других модов
    public class StrangeMatterBestiary : ModSystem
    {
        public override void Load() => On_BestiaryDatabase.Merge += AddDungeonLines;

        private static void AddDungeonLines(On_BestiaryDatabase.orig_Merge orig, BestiaryDatabase self, ItemDropDatabase drops)
        {
            orig(self, drops);
            IBestiaryInfoElement dungeon = BestiaryDatabaseNPCsPopulator.CommonTags.SpawnConditions.Biomes.TheDungeon;
            foreach (BestiaryEntry entry in self.Entries)
            {
                if (entry.Info.Contains(dungeon) && entry.Info.Find(e => e is NPCNetIdBestiaryInfoElement) is NPCNetIdBestiaryInfoElement id
                    && DungeonAfterGolem.Carries(ContentSamples.NpcsByNetId[id.NetId]))
                    entry.Info.Add(new ItemDropBestiaryInfoElement(new DropRateInfo(ModContent.ItemType<StrangeMatter>(), 1, 1,
                        1f / StrangeMatterNPCDrop.DungeonChance, new List<IItemDropRuleCondition> { new DungeonAfterGolem() })));
            }
        }
    }

    // Место смотрим по игроку, как у ванильных ключей биомов. Монеты отсеивают призванную мелочь и снаряды-NPC
    public class DungeonAfterGolem : IItemDropRuleCondition
    {
        public bool CanDrop(DropAttemptInfo info)
            => NPC.downedGolemBoss && info.npc != null && Carries(info.npc) && info.player.ZoneDungeon;

        // Боссы не в счёт, а лучники культа стоят у входа на поверхности — это ещё не данж
        public static bool Carries(NPC npc)
            => npc is { friendly: false, boss: false, SpawnedFromStatue: false, value: > 0f } && npc.type != NPCID.CultistArcherBlue;

        public bool CanShowItemDropInUI() => true;

        public string GetConditionDescription() => Language.GetTextValue("Mods.SoADev.Misc.StrangeMatterDrop");
    }
}
