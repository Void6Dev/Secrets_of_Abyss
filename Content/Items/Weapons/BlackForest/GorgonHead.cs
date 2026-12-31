using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Weapons
{
    // Голова горгоны: малая звезда, свёрнутая в клубок. Брошенная, раскрывается на первом же враге, держит его и давит,
    // а с мёртвого прыгает на соседа (GorgonHeadProjectile)
    public class GorgonHead : ModItem
    {
        public override string Texture => "SoADev/Content/Items/Weapons/BlackForest/GorgonHead";

        public override void SetDefaults()
        {
            Item.width = 52;
            Item.height = 52;
            Item.damage = 30;
            Item.DamageType = DamageClass.Ranged;
            Item.useStyle = ItemUseStyleID.Swing;
            Item.useTime = Item.useAnimation = 26;
            Item.UseSound = SoundID.Item1;
            Item.noMelee = true;
            Item.noUseGraphic = true;
            Item.shoot = ModContent.ProjectileType<GorgonHeadProjectile>();
            Item.shootSpeed = 14f;
            Item.rare = ItemRarityID.Orange;
            Item.value = Item.sellPrice(gold: 3);
        }

        // Звезда одна: пока не вернулась, бросать нечего
        public override bool CanUseItem(Player player) => player.ownedProjectileCounts[Item.shoot] == 0;
    }
}
