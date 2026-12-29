using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;

namespace SoADev.Common.Systems.Loot
{
    // Предмет каждому участнику боя свой, на месте смерти NPC (как мешок босса).
    // Ванильный DropLocalPerClientAndResetsNPCMoneyTo0 делает то же, но обнуляет NPC.value —
    // для мешка это нужно (монеты лежат в нём), а в Classic босс остался бы без денег.
    // restPoint (необязательно) — точка на грунте, куда положить предмет низом и без подскока:
    // так король кладёт Ключ Врат туда, где он лёг в сцене смерти. null — ванильно, в хитбокс.
    // min..max — сколько штук в стопке.
    // setup (необязательно) — донастроить предмет до рассылки игрокам
    public class DropPerPlayerRule : IItemDropRule
    {
        private readonly int itemId;
        private readonly Func<NPC, Vector2?> restPoint;
        private readonly Action<NPC, Item> setup;
        private readonly int min, max;

        public List<IItemDropRuleChainAttempt> ChainedRules { get; } = new();

        public DropPerPlayerRule(int itemId, Func<NPC, Vector2?> restPoint = null, Action<NPC, Item> setup = null, int min = 1, int max = 1)
        {
            this.itemId = itemId;
            this.restPoint = restPoint;
            this.setup = setup;
            this.min = min;
            this.max = max;
        }

        public bool CanDrop(DropAttemptInfo info) => info.npc != null;

        public ItemDropAttemptResult TryDroppingItem(DropAttemptInfo info)
        {
            NPC npc = info.npc;
            Vector2? rest = restPoint?.Invoke(npc);
            int slot = Item.NewItem(npc.GetSource_Loot(), npc.Hitbox, itemId, info.rng.Next(min, max + 1), noBroadcast: Main.netMode == NetmodeID.Server);
            Item item = Main.item[slot];
            if (rest is Vector2 bottom)
            {
                item.position = bottom - new Vector2(item.width / 2f, item.height);
                item.velocity = Vector2.Zero;
            }
            setup?.Invoke(npc, item);

            if (Main.netMode == NetmodeID.Server)
            {
                Main.timeItemSlotCannotBeReusedFor[slot] = 54000;
                for (int p = 0; p < Main.maxPlayers; p++)
                {
                    if (Main.player[p].active && npc.playerInteraction[p])
                        NetMessage.SendData(MessageID.InstancedItem, p, -1, null, slot);
                }
                item.active = false;
            }
            return new ItemDropAttemptResult { State = ItemDropAttemptResultState.Success };
        }

        public void ReportDroprates(List<DropRateInfo> drops, DropRateInfoChainFeed ratesInfo)
        {
            drops.Add(new DropRateInfo(itemId, min, max, ratesInfo.parentDroprateChance, ratesInfo.conditions));
            Chains.ReportDroprates(ChainedRules, 1f, drops, ratesInfo);
        }
    }
}
