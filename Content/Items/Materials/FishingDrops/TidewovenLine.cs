using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Materials.MonsterDrops;

namespace SoADev.Content.Items.Materials.FishingDrops
{
    // Приливная леска: сети деревни, распущенные и пропитанные Тёмным люминофором.
    // Компонент Удочки прилива, из неё леска и получает лиловое свечение.
    // Спрайт — сгенерированная заглушка (pixelgen) до собственного арта
    public class TidewovenLine : ModItem
    {
        public override void SetDefaults()
        {
            Item.width = 26;
            Item.height = 26;
            Item.maxStack = 9999;
            Item.value = Item.sellPrice(silver: 40);
            Item.rare = ItemRarityID.Blue;
        }

        public override void PostUpdate()
        {
            Lighting.AddLight(Item.Center, 0.2f, 0.08f, 0.35f);
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ModContent.ItemType<SunkenTackle>(), 10)
                .AddIngredient(ModContent.ItemType<DarkLumen>(), 8)
                .AddTile(TileID.Loom)
                .Register();
        }
    }
}
