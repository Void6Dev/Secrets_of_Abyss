using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Materials.Fishes
{
    // Пузанок: улов Чёрного леса (зона II, за первой печатью). Его раздутый плавательный
    // пузырь держит давление глубины, из него варят зелье техники глубокого дыхания.
    // Спрайт — Docs/art_sources/Potbelly.aseprite (экспорт --scale 2)
    public class Potbelly : ModItem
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
            Item.value = Item.sellPrice(silver: 25);
            Item.rare = ItemRarityID.Green;
            Item.material = true;
        }
    }
}
