using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems.Fishing;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Tools.FishingRods
{
    // Пелагиевая удочка: снасть Древних, которая дошла с ними до дна. Ловится легендарным уловом
    // в зоне V (после Лунного лорда) и изредка лежит в ящике бездны того же времени.
    // Сильнейшая удочка мода: на дне рыба самая тяжёлая, и снасть под неё.
    // Спрайт — Docs/art_sources/PelagiumRod.aseprite (экспорт --scale 2)
    public class PelagiumRod : RingRod
    {
        private const int PolePower = 60;
        private const float BobberThrowSpeed = 18f;

        public override FishingRodStats FightBonus => new(LineStrength: 1.25f, ReelSpeed: 1.2f, Sensitivity: 1.3f);
        public override int BaitSaveChancePercent => 30;
        public override int BiomeFishingBonus => 5;

        // Спрайт 56x48, дырка кольца — арт-пиксель (25, 3), то есть (50..51, 6..7)
        protected override Point SpriteSize => new(56, 48);
        protected override Vector2 RingPixel => new(51f, 7f);
        protected override Vector2 HoldShift => new(-6f, 4f);
        // Пелагиум — холодный серо-синий металл
        protected override Color LineColor => new(150, 185, 215);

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
            Item.shoot = ModContent.ProjectileType<PelagiumBobber>();
            Item.rare = ItemRarityID.Red;
            Item.value = Item.sellPrice(gold: 15);
        }
    }
}
