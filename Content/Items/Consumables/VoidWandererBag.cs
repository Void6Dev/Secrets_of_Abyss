using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent.ItemDropRules;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Tools;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Content.Items.Consumables
{
    // Мешок Пустотного скитальца. Падает в Expert и Master, каждому игроку свой; в Classic
    // Карманная пустота падает напрямую (VoidWanderer.ModifyNPCLoot).
    // Эфирный ключ в мешок не кладём: он нужен один на мир и падает во всех режимах с самого босса
    public class VoidWandererBag : ModItem
    {
        private static readonly Vector3 GroundGlow = new(0.35f, 0.35f, 0.75f);

        public override void SetStaticDefaults()
        {
            ItemID.Sets.BossBag[Type] = true;
            Item.ResearchUnlockCount = 1;      // бой один на мир
        }

        public override void SetDefaults()
        {
            Item.maxStack = Item.CommonMaxStack;
            Item.consumable = true;
            Item.width = 32;
            Item.height = 32;
            Item.rare = ItemRarityID.Purple;
            Item.expert = true;
        }

        public override bool CanRightClick() => true;

        public override void ModifyItemLoot(ItemLoot itemLoot)
        {
            itemLoot.Add(ItemDropRule.Common(ModContent.ItemType<PocketVoid>()));
            itemLoot.Add(ItemDropRule.CoinsBasedOnNPCValue(ModContent.NPCType<VoidWanderer>()));
        }

        public override void PostUpdate() => Lighting.AddLight(Item.Center, GroundGlow);
    }
}
