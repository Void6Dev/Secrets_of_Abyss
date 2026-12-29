using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Materials.Fishes
{
    // Куски групера: наживка, один групер режется на несколько штук прямо в руках
    public class GrouperChunks : ModItem
    {
        private const int BaitPower = 40;
        private const int ChunksPerFish = 5;

        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 5;
        }

        public override void SetDefaults()
        {
            Item.width = 34;
            Item.height = 34;
            Item.maxStack = Item.CommonMaxStack;
            Item.value = Item.sellPrice(silver: 8);
            Item.rare = ItemRarityID.LightRed;
            Item.bait = BaitPower;
        }

        // Без разбора в мерцании: куски обратно в рыбу не собираются
        public override void AddRecipes()
        {
            CreateRecipe(ChunksPerFish)
                .AddIngredient<AbyssGrouper>()
                .DisableDecraft()
                .Register();
        }
    }
}
