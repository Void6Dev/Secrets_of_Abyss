using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems.Fishing;
using SoADev.Content.Items.Materials.FishingDrops;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Tools.FishingRods
{
    // Удочка прилива: собирается из трёх компонентов — Приливной лески, Клешневой катушки
    // и Клыкового крючка — на основе укреплённой удочки торговца.
    // Задумана как лучшая удочка до Золотой: сила 46 против 45 у Горячей линии,
    // а на Ничьём берегу дотягивает ровно до Золотой. Сверху — неразрывная леска
    // и экономия наживки (RingRod, TideFishingPlayer).
    // В вываживании держит рыбу лучше любой удочки, включая Золотую: поверх характеристик
    // от силы ловли — свои множители, а неразрывная леска на перегрузе проскальзывает вместо обрыва
    public class TidecallerRod : RingRod
    {
        private const int PolePower = 46;
        private const float BobberThrowSpeed = 17f;

        public override FishingRodStats FightBonus => new(LineStrength: 1.12f, ReelSpeed: 1.12f, Sensitivity: 1.2f);
        public override int BaitSaveChancePercent => 25;
        // 46 + 4 = 50 на Ничьём берегу, как у Золотой
        public override int BiomeFishingBonus => 4;

        // Спрайт 52x44 (перерисован 01.12.2026), леска выходит из конца загнутого кончика
        protected override Point SpriteSize => new(52, 44);
        protected override Vector2 RingPixel => new(50f, 9f);
        // Ванильная точка рассчитана на узкие удочки, наша длиннее — рукоять уезжала вперёд
        // за ладонь. Сдвигаем её назад и чуть вниз, чтобы ладонь легла на костяную рукоять
        protected override Vector2 HoldShift => new(-6f, 4f);
        // Леска светится тем же лиловым, что и Тёмный люминофор в Приливной леске
        protected override Color LineColor => new(170, 110, 255);

        public override void SetDefaults()
        {
            Item.width = SpriteSize.X;
            Item.height = SpriteSize.Y;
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
