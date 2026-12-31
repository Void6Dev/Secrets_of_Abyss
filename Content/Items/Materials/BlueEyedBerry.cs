using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Materials
{
    // Синеглазка: светящийся плод лозы Чёрного леса. Растёт только там, срывают её руками (VineBerries).
    // Идёт на гроздь-светильник, налобник и рогатку, для рогатки она же и снаряд
    public class BlueEyedBerry : ModItem
    {
        public override void SetDefaults()
        {
            Item.width = 34;
            Item.height = 38;
            Item.maxStack = 9999;
            Item.value = Item.sellPrice(silver: 2);
            Item.rare = ItemRarityID.Green;
            Item.damage = 8;
            Item.DamageType = DamageClass.Ranged;
            Item.knockBack = 1f;
            Item.shoot = ModContent.ProjectileType<SlingBerry>();
            Item.shootSpeed = 2f;
            Item.ammo = Item.type;
            Item.consumable = true;
        }

        public override void PostUpdate() => Lighting.AddLight(Item.Center, new Vector3(0.10f, 0.30f, 0.42f));
    }
}
