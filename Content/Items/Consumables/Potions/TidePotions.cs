using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Content.Buffs;
using SoADev.Content.Items.Materials.Fishes;

namespace SoADev.Content.Items.Consumables.Potions
{
    // Зелья из рыбы Ничьего берега.
    // Спрайты — Docs/art_sources/GripPotion и DeepBreathingTechniquePotion.aseprite (экспорт --scale 2),
    // иконки баффов нарисованы скриптом на рамке мода
    //
    // Зелье хватки: леска греется медленнее, манёвры рыбы видно раньше
    public class GripPotion : BuffPotion
    {
        protected override int BuffType => ModContent.BuffType<GripBuff>();
        protected override int BuffMinutes => 8;
        protected override Color[] DrinkColors => [new(215, 160, 90), new(170, 110, 60), new(250, 210, 140)];

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.BottledWater)
                .AddIngredient<PilotFish>()
                .AddIngredient(ItemID.Waterleaf)
                .AddTile(TileID.Bottles)
                .Register();
        }
    }

    // Зелье техники глубокого дыхания: запас воздуха больше везде, и на глубине тоже
    [LegacyName("DeepBreathPotion")]
    public class DeepBreathingTechniquePotion : BuffPotion
    {
        public override LocalizedText Tooltip => base.Tooltip.WithFormatArgs(DeepBreathingTechniqueBuff.BreathPercent);

        protected override int BuffType => ModContent.BuffType<DeepBreathingTechniqueBuff>();
        protected override int BuffMinutes => 6;
        protected override Color[] DrinkColors => [new(120, 200, 230), new(70, 140, 200), new(200, 240, 255)];

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.BottledWater)
                .AddIngredient<Potbelly>()
                .AddIngredient(ItemID.Coral)
                .AddTile(TileID.Bottles)
                .Register();
        }
    }
}
