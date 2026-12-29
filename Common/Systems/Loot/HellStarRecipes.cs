using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Materials.Ores;

namespace SoADev.Common.Systems.Loot
{
    // Ванильные аксессуары Преисподней из Звезды ада: иначе они только с редкого дропа
    public class HellStarRecipes : ModSystem
    {

        public override void AddRecipes()
        {
            int star = ModContent.ItemType<HellStar>();

            Recipe.Create(ItemID.ObsidianRose)
                .AddIngredient(star, 2)
                .AddIngredient(ItemID.Obsidian, 25)
                .AddIngredient(ItemID.JungleRose, 1)
                .AddTile(TileID.Hellforge)
                .Register();

            Recipe.Create(ItemID.MagmaStone)
                .AddIngredient(star, 2)
                .AddIngredient(ItemID.Hellstone, 20)
                .AddTile(TileID.Hellforge)
                .Register();
        }
    }
}
