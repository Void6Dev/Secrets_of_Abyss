using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Materials.Fishes
{
    // Бездонный групер: улов затопленных пещер зон 3-5, идёт на уху (GrouperSoup) и на наживку (GrouperChunks)
    public class AbyssGrouper : ModItem
    {
        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 3;
        }

        public override void SetDefaults()
        {
            Item.width = 26;
            Item.height = 20;
            Item.maxStack = Item.CommonMaxStack;
            Item.value = Item.sellPrice(silver: 40);
            Item.rare = ItemRarityID.LightRed;
            Item.material = true;
        }
    }
}
