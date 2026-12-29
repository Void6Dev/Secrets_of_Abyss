using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Materials;

namespace SoADev.Common.Systems.Loot
{
    // Ванильные аксессуары, у которых в ванили нет крафта, из ванильных материалов и резины
    public class VanillaAccessoryRecipes : ModSystem
    {
        public override void AddRecipes()
        {
            Recipe.Create(ItemID.NaturesGift)
                .AddIngredient(ItemID.JungleRose)
                .AddIngredient(ItemID.ManaCrystal, 3)
                .AddIngredient(ItemID.ManaPotion)
                .AddTile(TileID.TinkerersWorkbench)
                .Register();

            Recipe.Create(ItemID.ShinyRedBalloon)
                .AddIngredient(ItemID.WhiteString)
                .AddIngredient(ItemID.Gel, 20)
                .AddIngredient(ModContent.ItemType<Rubber>())
                .AddTile(TileID.SillyBalloonMachine)
                .Register();

            Recipe.Create(ItemID.DivingHelmet)
                .AddIngredient(ModContent.ItemType<Rubber>(), 4)
                .AddRecipeGroup(SoARecipeGroups.CopperBar, 20)
                .AddIngredient(ItemID.Glass, 10)
                .AddIngredient(ItemID.SharkFin, 3)
                .AddTile(TileID.Anvils)
                .Register();

            Recipe.Create(ItemID.Flipper)
                .AddIngredient(ModContent.ItemType<Rubber>(), 6)
                .AddIngredient(ItemID.SharkFin, 2)
                .AddIngredient(ItemID.Coral, 10)
                .AddTile(TileID.TinkerersWorkbench)
                .Register();

            Recipe.Create(ItemID.WaterWalkingBoots)
                .AddIngredient(ModContent.ItemType<Rubber>(), 6)
                .AddIngredient(ItemID.Leather, 5)
                .AddIngredient(ItemID.WaterWalkingPotion, 5)
                .AddTile(TileID.TinkerersWorkbench)
                .Register();

            Recipe.Create(ItemID.HermesBoots)
                .AddIngredient(ItemID.Leather, 5)
                .AddIngredient(ItemID.SwiftnessPotion, 3)
                .AddTile(TileID.TinkerersWorkbench)
                .Register();

            Recipe.Create(ItemID.PaintSprayer)
                .AddIngredient(ModContent.ItemType<Rubber>(), 6)
                .AddRecipeGroup(RecipeGroupID.IronBar, 15)
                .AddIngredient(ItemID.RedPaint)
                .AddIngredient(ItemID.YellowPaint)
                .AddIngredient(ItemID.BluePaint)
                .AddTile(TileID.TinkerersWorkbench)
                .Register();

            // Души света держат пластырь в хардмоде, как и его ванильный дроп
            Recipe.Create(ItemID.AdhesiveBandage)
                .AddIngredient(ModContent.ItemType<Rubber>(), 5)
                .AddIngredient(ItemID.Silk, 15)
                .AddIngredient(ItemID.Gel, 30)
                .AddIngredient(ItemID.SoulofLight, 8)
                .AddTile(TileID.TinkerersWorkbench)
                .Register();
        }
    }
}
