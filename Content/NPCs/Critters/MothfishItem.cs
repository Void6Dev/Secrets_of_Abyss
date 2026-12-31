using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.NPCs.Critters
{
    // Пойманный мотылёк: выпускается обратно или идёт как наживка
    public class MothfishItem : ModItem
    {
        public override void SetDefaults()
        {
            Item.width = 46;
            Item.height = 42;
            Item.maxStack = 9999;
            Item.value = Item.sellPrice(silver: 3);
            Item.rare = ItemRarityID.Blue;
            Item.bait = 25;

            Item.useStyle = ItemUseStyleID.Swing;
            Item.useTime = 15;
            Item.useAnimation = 15;
            Item.consumable = true;
            Item.noUseGraphic = true;
            Item.makeNPC = ModContent.NPCType<Mothfish>();
        }
    }
}
