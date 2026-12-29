using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Projectiles.Harpooner;

namespace SoADev.Content.Items.Tools
{
    // Гарпун-хук: крюк, который вцепляется и во врагов (HarpoonHookProjectile).
    // Выпадает из Утонувшего гарпунщика. Спрайт — Docs/art_sources/HarpoonHook.aseprite (экспорт --scale 2)
    public class HarpoonHook : ModItem
    {
        public override void SetDefaults()
        {
            Item.CloneDefaults(ItemID.AmethystHook);
            Item.shoot = ModContent.ProjectileType<HarpoonHookProjectile>();
            Item.shootSpeed = 15f;
            Item.value = Item.sellPrice(silver: 50);
            Item.rare = ItemRarityID.Green;
        }
    }
}
