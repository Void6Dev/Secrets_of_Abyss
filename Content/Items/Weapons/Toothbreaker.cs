using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Weapons;
using SoADev.Content.Items.Materials.MonsterDrops;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Weapons
{
    // Зубодробилка: молот из клыков. Весь цикл удара ведёт ToothbreakerClub
    public class Toothbreaker : ClubItem
    {
        public const string TexturePath = "SoADev/Content/Items/Weapons/Toothbreaker";

        public override void SetDefaults()
        {
            DefaultToClub(ModContent.ProjectileType<ToothbreakerClub>(), damage: 42, knockback: 7f);
            Item.width = 60;
            Item.height = 56;
            Item.value = Item.sellPrice(silver: 60);
            Item.rare = ItemRarityID.Blue;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ModContent.ItemType<Ichthyofang>(), 10)
                .AddRecipeGroup(SoARecipeGroups.SilverBar, 12)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
