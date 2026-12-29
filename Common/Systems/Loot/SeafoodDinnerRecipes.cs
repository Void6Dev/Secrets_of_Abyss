using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Materials.Fishes;

namespace SoADev.Common.Systems.Loot
{
    // Морской ужин из рыбы мода: две одинаковые рыбы в котелке, как у ванильной особой рыбы.
    // Квестовый фонарник не готовится, групер идёт на уху и наживку
    public class SeafoodDinnerRecipes : ModSystem
    {
        private const int FishPerDinner = 2;

        public override void AddRecipes()
        {
            AddDinner<BlubFish>();
            AddDinner<GlowGuppy>();
            AddDinner<PilotFish>();
            AddDinner<Potbelly>();
        }

        // Без разбора в мерцании: в ванили морской ужин обратно в рыбу не превращается
        private static void AddDinner<T>() where T : ModItem
            => Recipe.Create(ItemID.SeafoodDinner)
                .AddIngredient<T>(FishPerDinner)
                .AddTile(TileID.CookingPots)
                .DisableDecraft()
                .Register();
    }
}
