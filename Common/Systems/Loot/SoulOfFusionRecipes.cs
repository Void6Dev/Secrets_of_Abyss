using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Materials.MonsterDrops;

namespace SoADev.Common.Systems.Loot
{
    // Ванильные «имбовые» сборки дополнительно требуют Душу слияния (одна со Стены плоти).
    // Свои сборки (Золочёная эгида, Крылья на шариках, Цветок слияния) добавляют её в своих AddRecipes
    public class SoulOfFusionRecipes : ModSystem
    {
        private static readonly int[] Gated =
        {
            ItemID.TerrasparkBoots,
            ItemID.CelestialShell,
            ItemID.FireGauntlet,
        };

        public override void PostAddRecipes()
        {
            int soul = ModContent.ItemType<SoulOfFusion>();
            foreach (Recipe recipe in Main.recipe)
            {
                if (recipe.createItem == null || System.Array.IndexOf(Gated, recipe.createItem.type) < 0)
                    continue;
                if (!recipe.HasIngredient(soul))
                    recipe.AddIngredient(soul);
            }
        }
    }
}
