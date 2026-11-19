using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Content.Items.Materials;
using SoA.Content.Items.Placeables;

namespace SoA.Content.Items.BossSummons
{
    public class CrabRoyalBait : ModItem
    {
        public override void SetStaticDefaults()
        {
            ItemID.Sets.SortingPriorityBossSpawns[Type] = 12;
        }

        public override void SetDefaults()
        {
            Item.width = 20;
            Item.height = 22;
            Item.maxStack = 9999; 
            Item.rare = ItemRarityID.Green; // уровень босса до Скелетрона (Purple — после Лунного лорда)
            Item.value = Item.sellPrice(silver: 50);
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.Bowl, 1)
                .AddIngredient(ItemID.LimeKelp, 1)
                .AddIngredient(ItemID.BlackPearl, 3)
                .AddTile(TileID.DemonAltar)
                .Register();
        }
    }
}
