using System;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Common.Systems.Loot
{
    // Виноград у Трактирщика в хардмоде. Его витрина расписана на все 40 мест, а закрытые товары держат пустые ячейки:
    // виноград встаёт в первую пустую. После Голема пустых нет, тогда он сменяет эль — тот варится из кружки в бочонке
    public class TavernkeepGrapes : GlobalNPC
    {
        private static readonly int Price = Item.buyPrice(gold: 5);

        public override bool AppliesToEntity(NPC npc, bool lateInstantiation) => npc.type == NPCID.DD2Bartender;

        public override void ModifyActiveShop(NPC npc, string shopName, Item[] items)
        {
            if (!Main.hardMode)
                return;

            int slot = Array.FindIndex(items, item => item == null || item.IsAir);
            if (slot < 0)
                slot = Array.FindIndex(items, item => item.type == ItemID.Ale);
            if (slot < 0)
                return;

            items[slot] = new Item(ItemID.Grapes) { shopCustomPrice = Price };
        }
    }

    // Купленный виноград не уносит магазинную цену с собой: иначе вся стопка с ним продавалась бы дороже обычной
    public class TavernkeepGrapesPrice : GlobalItem
    {
        public override bool AppliesToEntity(Item item, bool lateInstantiation) => item.type == ItemID.Grapes;

        public override void OnCreated(Item item, ItemCreationContext context)
        {
            if (context is BuyItemCreationContext)
                item.shopCustomPrice = null;
        }
    }
}
