using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Common.Systems;
using SoADev.Content.Items.Materials;

namespace SoADev.Content.Items.Accessories
{
    // Налобник: лампа, в которой вместо огня синеглазка. Луч длиннее и ярче фонаря на шлеме, а мотыльки на него не летят.
    // Светит и без шлема: тогда лампа сидит на лбу (HeadlampLayer). По врагам в его луче хозяин бьёт сильнее (DivingSuitPlayer)
    public class Headlamp : ModItem
    {
        private const int BerriesPerLamp = 12, RubberPerLamp = 4, BarsPerLamp = 6;

        public override string Texture => "SoADev/Content/Items/Accessories/BlackForest/Headlamp";

        public override void SetDefaults()
        {
            Item.width = 40;
            Item.height = 36;
            Item.accessory = true;
            Item.rare = ItemRarityID.Orange;
            Item.value = Item.sellPrice(gold: 2);
        }

        public override void UpdateAccessory(Player player, bool hideVisual) => player.GetModPlayer<DivingSuitPlayer>().WearBrightLamp(hideVisual);

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ModContent.ItemType<BlueEyedBerry>(), BerriesPerLamp)
                .AddIngredient(ModContent.ItemType<Rubber>(), RubberPerLamp)
                .AddRecipeGroup(SoARecipeGroups.SilverBar, BarsPerLamp)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
