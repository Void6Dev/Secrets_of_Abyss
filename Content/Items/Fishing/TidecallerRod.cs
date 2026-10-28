using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoA.Common.Systems.Fishing;
using SoA.Content.Projectiles.Fishing;

namespace SoA.Content.Items.Fishing
{
    // Удочка прилива: собирается из трёх компонентов — Приливной лески, Клешневой катушки
    // и Клыкового крючка — на основе укреплённой удочки торговца.
    // Задумана как лучшая удочка до Золотой: сила 46 против 45 у Горячей линии,
    // а в Приливе Теней дотягивает ровно до Золотой. Сверху — неразрывная леска
    // и экономия наживки. Сами бонусы применяются в TideFishingPlayer.
    // В вываживании держит рыбу лучше любой удочки, включая Золотую (1.15 / 1.2 / 1.1),
    // а неразрывная леска на перегрузе проскальзывает вместо обрыва
    public class TidecallerRod : ModItem, IFightingRod
    {
        private const int PolePower = 46;
        private const float BobberThrowSpeed = 17f;

        // Насколько удочка сильнее именно в Приливе Теней (46 + 4 = 50, как у Золотой)
        public const float BiomeFishingBonus = 4f;

        // Шанс, что наживка не потратится на поклёвке
        public const int BaitSaveChancePercent = 25;

        // Леска светится тем же лиловым, что и Тёмный люминофор в Приливной леске
        private static readonly Color LineColor = new(170, 110, 255);

        public FishingRodStats FightStats => new(LineStrength: 1.25f, ReelSpeed: 1.35f, Sensitivity: 1.35f);

        public override LocalizedText Tooltip
            => base.Tooltip.WithFormatArgs(BaitSaveChancePercent, (int)BiomeFishingBonus);

        public override void SetDefaults()
        {
            // Спрайт 58x48 по диагонали: рукоять внизу слева, кончик с кольцом справа сверху
            Item.width = 58;
            Item.height = 48;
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

        // В руке удочка рисуется нижним левым углом спрайта в player.itemLocation
        // (у смотрящего влево — нижним правым, отражённой). Ванильная точка рассчитана на
        // узкие удочки, наша длиннее — рукоять уезжала вперёд за ладонь. Сдвигаем её назад
        // и чуть вниз, чтобы ладонь легла на костяную рукоять
        private static readonly Vector2 HoldShift = new(-6f, 4f);

        // Кольцо на кончике — пиксели (50..57, 8..13) спрайта, леска выходит из его середины
        private static readonly Vector2 RingPixel = new(54f, 11f);

        // Ванильная хватка удочки: itemLocation = центр + 0.18 ширины спрайта вперёд,
        // верх хитбокса + 28 по высоте (ItemCheck_ApplyHoldStyle_Inner)
        private const float HoldForwardOfWidth = 0.18f;
        private const float HoldBelowTop = 28f;

        // tML отнимает 13 пикселей от точки лески, когда персонаж смотрит влево
        // (повторяет ванильные удочки) — мы считаем точку сами, поэтому гасим
        private const float LeftFacingQuirk = 13f;

        public override void HoldStyle(Player player, Rectangle heldItemFrame)
            => player.itemLocation += new Vector2(HoldShift.X * player.direction, HoldShift.Y * player.gravDir);

        // Кольцо в мире относительно точки, от которой рисуется удочка
        private static Vector2 RingFrom(Player player, Vector2 itemLocation)
            => itemLocation + new Vector2(RingPixel.X * player.direction, (RingPixel.Y - SpriteHeight) * player.gravDir);

        private const int SpriteWidth = 58;
        private const int SpriteHeight = 48;

        // Поплавок вылетает из кольца на кончике, а не из груди персонажа. В момент броска
        // удочка ещё в замахе, поэтому берём позу, в которой она окажется после него.
        // Если кончик ушёл в стену, бросаем из центра, как ванилла
        public override void ModifyShootStats(Player player, ref Vector2 position, ref Vector2 velocity,
            ref int type, ref int damage, ref float knockback)
        {
            var hold = new Vector2(
                player.Center.X + (SpriteWidth * HoldForwardOfWidth + HoldShift.X) * player.direction,
                player.position.Y + HoldBelowTop + HoldShift.Y);
            Vector2 tip = RingFrom(player, hold);
            if (Collision.CanHitLine(player.MountedCenter, 0, 0, tip, 0, 0))
                position = tip;
        }

        // tML считает точку лески от центра персонажа: polePos = MountedCenter + offset
        // (по X — с учётом направления). Ванилла рисует каждый сегмент лески со сдвигом на
        // половину текстуры лески вниз-вправо, его тоже вычитаем — иначе леска висит ниже кольца
        public override void ModifyFishingLine(Projectile bobber, ref Vector2 lineOriginOffset, ref Color lineColor)
        {
            Player player = Main.player[bobber.owner];
            Vector2 target = RingFrom(player, player.itemLocation) - TextureAssets.FishingLine.Size() / 2f;
            Vector2 delta = target - player.MountedCenter;
            if (player.direction < 0)
                delta.X += LeftFacingQuirk;

            lineOriginOffset = new Vector2(delta.X * player.direction, delta.Y * player.gravDir);
            lineColor = LineColor;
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
