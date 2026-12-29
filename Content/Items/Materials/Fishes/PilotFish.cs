using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Materials.Fishes
{
    // Лоцман: редкий улов Затопленного порта (зона I). Держится у свай и ходит за крупной
    // рыбой. Идёт в Зелье хватки.
    // Спрайт — Docs/art_sources/PilotFish.aseprite (экспорт --scale 2)
    public class PilotFish : ModItem
    {
        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 3;
        }

        public override void SetDefaults()
        {
            Item.width = 34;
            Item.height = 34;
            Item.maxStack = Item.CommonMaxStack;
            Item.value = Item.sellPrice(silver: 15);
            Item.rare = ItemRarityID.Green;
            Item.material = true;
        }
    }
}
