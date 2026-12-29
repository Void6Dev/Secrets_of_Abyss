using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Materials.Fishes
{
    // Светлячковая гуппи: мелочь верхних зон, светится в руках и идёт в зелья света.
    // Спрайт — Docs/art_sources/GlowGuppy.aseprite (экспорт --scale 2)
    public class GlowGuppy : ModItem
    {
        private const int ShinePotionsPerFish = 2;

        public override void SetDefaults()
        {
            Item.width = 32;
            Item.height = 32;
            Item.maxStack = 9999;
            Item.value = Item.sellPrice(silver: 12);
            Item.rare = ItemRarityID.Blue;
            Item.material = true;
        }

        public override void PostUpdate()
        {
            Lighting.AddLight(Item.Center, 0.15f, 0.35f, 0.4f);
        }

        public override void AddRecipes()
        {
            Recipe.Create(ItemID.ShinePotion, ShinePotionsPerFish)
                .AddIngredient(Type)
                .AddIngredient(ItemID.BottledWater, ShinePotionsPerFish)
                .AddTile(TileID.Bottles)
                .Register();
        }
    }
}
