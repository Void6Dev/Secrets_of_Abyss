using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.NPCs.Critters
{
    // Пойманный рак-отшельник: выпускается обратно или идёт как наживка
    public class HermitCrabItem : ModItem
    {
        public override void SetStaticDefaults() => Item.ResearchUnlockCount = 5;

        public override void SetDefaults()
        {
            Item.width = 38;
            Item.height = 32;
            Item.maxStack = 9999;
            Item.value = Item.sellPrice(silver: 5);
            Item.rare = ItemRarityID.Blue;
            Item.bait = 22;

            Item.useStyle = ItemUseStyleID.Swing;
            Item.useTime = 15;
            Item.useAnimation = 15;
            Item.consumable = true;
            Item.noUseGraphic = true;
            Item.makeNPC = ModContent.NPCType<HermitCrab>();
        }
    }
}
