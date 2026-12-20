using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Content.Buffs;
using SoA.Content.Items.Materials.Fishes;

namespace SoA.Content.Items.Consumables.Potions
{
    // Зелья из рыбы Ничьего берега. Общая часть — как у ванильных зелий: пьются, дают бафф на время.
    // Спрайты — Docs/art_sources/GripPotion и DeepBreathPotion.aseprite (экспорт --scale 2),
    // иконки баффов нарисованы скриптом на рамке мода
    public abstract class TidePotion : ModItem
    {
        protected abstract int BuffType { get; }
        protected abstract int BuffMinutes { get; }
        protected abstract Color[] DrinkColors { get; }

        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 20;
            ItemID.Sets.DrinkParticleColors[Type] = DrinkColors;
        }

        public override void SetDefaults()
        {
            Item.width = 20;
            Item.height = 30;
            Item.useStyle = ItemUseStyleID.DrinkLiquid;
            Item.useAnimation = 17;
            Item.useTime = 17;
            Item.useTurn = true;
            Item.UseSound = SoundID.Item3;
            Item.maxStack = Item.CommonMaxStack;
            Item.consumable = true;
            Item.rare = ItemRarityID.Green;
            Item.value = Item.sellPrice(silver: 2);
            Item.buffType = BuffType;
            Item.buffTime = BuffMinutes * 60 * 60;
        }
    }

    // Зелье хватки: леска греется медленнее, манёвры рыбы видно раньше
    public class GripPotion : TidePotion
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

    // Зелье глубокого вдоха: на глубине Ничьего берега воздух уходит медленнее
    public class DeepBreathPotion : TidePotion
    {
        protected override int BuffType => ModContent.BuffType<DeepBreathBuff>();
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
