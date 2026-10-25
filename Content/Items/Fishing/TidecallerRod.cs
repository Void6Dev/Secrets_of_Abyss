using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoA.Content.Projectiles.Fishing;

namespace SoA.Content.Items.Fishing
{
    // Удочка прилива: собирается из трёх компонентов — Приливной лески, Клешневой катушки
    // и Клыкового крючка — на основе укреплённой удочки торговца.
    // Задумана как лучшая удочка до Золотой: сила 46 против 45 у Горячей линии,
    // а в Приливе Теней дотягивает ровно до Золотой. Сверху — неразрывная леска
    // и экономия наживки. Сами бонусы применяются в TideFishingPlayer
    public class TidecallerRod : ModItem
    {
        private const int PolePower = 46;
        private const float BobberThrowSpeed = 17f;

        // Насколько удочка сильнее именно в Приливе Теней (46 + 4 = 50, как у Золотой)
        public const float BiomeFishingBonus = 4f;

        // Шанс, что наживка не потратится на поклёвке
        public const int BaitSaveChancePercent = 25;

        // Леска светится тем же лиловым, что и Тёмный люминофор в Приливной леске
        private static readonly Color LineColor = new(170, 110, 255);

        public override LocalizedText Tooltip
            => base.Tooltip.WithFormatArgs(BaitSaveChancePercent, (int)BiomeFishingBonus);

        public override void SetDefaults()
        {
            // Спрайт 44x44 по диагонали, кончик в правом верхнем углу — там, где ванильная
            // удочка выпускает леску, поэтому точку выхода лески не переопределяем
            Item.width = 44;
            Item.height = 44;
            Item.useStyle = ItemUseStyleID.Swing;
            Item.useAnimation = 12;
            Item.useTime = 12;
            Item.autoReuse = false;
            Item.noMelee = true;
            Item.fishingPole = PolePower;
            Item.shootSpeed = BobberThrowSpeed;
            Item.shoot = ModContent.ProjectileType<TideBobber>();
            Item.rare = ItemRarityID.Orange;
            Item.value = Item.sellPrice(gold: 5);
        }

        public override void ModifyFishingLine(Projectile bobber, ref Vector2 lineOriginOffset, ref Color lineColor)
            => lineColor = LineColor;

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.ReinforcedFishingPole)
                .AddIngredient(ModContent.ItemType<TidewovenLine>())
                .AddIngredient(ModContent.ItemType<ClawReel>())
                .AddIngredient(ModContent.ItemType<FangHook>())
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
