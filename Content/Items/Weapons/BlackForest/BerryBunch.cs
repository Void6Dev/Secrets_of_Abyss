using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Materials;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Weapons
{
    // Гроздь синеглазки: брошенная в воде, повисает и светит. На неё с фонаря слетают мотыльки, от неё сворачивается Горгона,
    // и на неё же, как на световую палочку, плывёт змей. Ягода из рогатки лопает её вместе с округой (BerryBunchLight)
    public class BerryBunch : ModItem
    {
        public override string Texture => "SoADev/Content/Items/Weapons/BlackForest/BerryBunch";

        public override void SetDefaults()
        {
            Item.width = 36;
            Item.height = 48;
            Item.maxStack = 9999;
            Item.useStyle = ItemUseStyleID.Swing;
            Item.useTime = Item.useAnimation = 20;
            Item.UseSound = SoundID.Item1;
            Item.consumable = true;
            Item.noMelee = true;
            Item.noUseGraphic = true;
            Item.shoot = ModContent.ProjectileType<BerryBunchLight>();
            Item.shootSpeed = 9f;
            Item.rare = ItemRarityID.Green;
            Item.value = Item.sellPrice(silver: 3);
        }

        public override void AddRecipes()
        {
            CreateRecipe(2)
                .AddIngredient(ModContent.ItemType<BlueEyedBerry>(), 3)
                .AddIngredient(ItemID.Rope)
                .Register();
        }
    }
}
