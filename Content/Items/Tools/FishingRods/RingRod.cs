using Microsoft.Xna.Framework;
using Terraria;
using Terraria.GameContent;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Common.Systems.Fishing;

namespace SoADev.Content.Items.Tools.FishingRods
{
    // Удочка Ничьего берега с кольцом на кончике: поплавок вылетает из кольца, леска выходит из него же.
    // Спрайт лежит по диагонали: рукоять внизу слева, кольцо справа сверху.
    // Общие свойства — неразрывная леска, экономия наживки и прибавка силы на Ничьём берегу —
    // применяет TideFishingPlayer
    public abstract class RingRod : ModItem, IFightingRod
    {
        // tML отнимает 13 пикселей от точки лески, когда персонаж смотрит влево
        // (повторяет ванильные удочки) — мы считаем точку сами, поэтому гасим
        private const float LeftFacingQuirk = 13f;

        public abstract FishingRodStats FightBonus { get; }
        public abstract int BaitSaveChancePercent { get; }
        public abstract int BiomeFishingBonus { get; }

        protected abstract Point SpriteSize { get; }
        // Середина кольца на спрайте, в пикселях от левого верхнего угла
        protected abstract Vector2 RingPixel { get; }
        // Насколько сдвинуть хватку от ванильной, чтобы ладонь легла на рукоять
        protected abstract Vector2 HoldShift { get; }
        protected abstract Color LineColor { get; }

        public override LocalizedText Tooltip
            => base.Tooltip.WithFormatArgs(BaitSaveChancePercent, BiomeFishingBonus);

        public override void HoldStyle(Player player, Rectangle heldItemFrame)
            => player.itemLocation += new Vector2(HoldShift.X * player.direction, HoldShift.Y * player.gravDir);

        // В руке удочка рисуется нижним левым углом спрайта в itemLocation
        // (у смотрящего влево — нижним правым, отражённой)
        private Vector2 RingFrom(Player player, Vector2 itemLocation)
            => itemLocation + new Vector2(RingPixel.X * player.direction, (RingPixel.Y - SpriteSize.Y) * player.gravDir);

        // Поплавок вылетает из кольца, а не из груди персонажа. В момент броска удочка
        // ещё в замахе, поэтому берём позу, в которой она окажется после него.
        // Если кольцо ушло в стену, бросаем из центра, как ванилла
        public override void ModifyShootStats(Player player, ref Vector2 position, ref Vector2 velocity,
            ref int type, ref int damage, ref float knockback)
        {
            Vector2 hold = FishingRodPose.VanillaGrip(player, SpriteSize.X)
                + new Vector2(HoldShift.X * player.direction, HoldShift.Y);
            Vector2 tip = RingFrom(player, hold);
            if (Collision.CanHitLine(player.MountedCenter, 0, 0, tip, 0, 0))
                position = tip;
        }

        // tML считает точку лески от центра персонажа: polePos = MountedCenter + offset
        // (по X — с учётом направления). Ванилла рисует каждый сегмент лески со сдвигом на
        // половину текстуры лески вниз-вправо, его тоже вычитаем — иначе леска висит ниже кольца.
        // Точка — от хватки в покое: сдвиг кисти, изгиб и поворот добавит FishingRodPose
        public override void ModifyFishingLine(Projectile bobber, ref Vector2 lineOriginOffset, ref Color lineColor)
        {
            Player player = Main.player[bobber.owner];
            Vector2 grip = player.itemLocation - player.GetModPlayer<FishingRodMotion>().GripShift;
            Vector2 target = RingFrom(player, grip) - TextureAssets.FishingLine.Size() / 2f;
            Vector2 delta = target - player.MountedCenter;
            if (player.direction < 0)
                delta.X += LeftFacingQuirk;

            lineOriginOffset = new Vector2(delta.X * player.direction, delta.Y * player.gravDir);
            lineColor = LineColor;
        }
    }
}
