using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Materials.Fishes;

namespace SoADev.Content.Items.Consumables.Food
{
    // Уха из групера: высшая сытость за глубоководный улов.
    // Спрайт — три кадра, как у всей еды: иконка, в руке, на тарелке
    public class GrouperSoup : ModItem
    {
        private const int FrameCount = 3;
        private const int WellFedTicks = 10 * 60 * 60;

        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 5;
            ItemID.Sets.IsFood[Type] = true;
            ItemID.Sets.DrinkParticleColors[Type] = [new Color(234, 198, 122), new Color(196, 142, 74), new Color(252, 236, 184)];
            // Кадры сами не листаются: игра выбирает нужный
            Main.RegisterItemAnimation(Type, new DrawAnimationVertical(int.MaxValue, FrameCount));
        }

        public override void SetDefaults()
        {
            Item.DefaultToFood(34, 30, BuffID.WellFed3, WellFedTicks, useGulpSound: true);
            Item.value = Item.sellPrice(silver: 90);
            Item.rare = ItemRarityID.LightRed;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient<AbyssGrouper>(2)
                .AddIngredient(ItemID.Bowl)
                .AddIngredient(ItemID.Mushroom)
                .AddTile(TileID.CookingPots)
                .DisableDecraft()
                .Register();
        }
    }
}
