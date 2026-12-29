using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Common.Systems.Loot
{
    // Серая нажимная плита из камня: в ванили её только покупают у Механика или находят в ловушках
    public class PressurePlateRecipe : ModSystem
    {
        public override void AddRecipes()
        {
            Recipe.Create(ItemID.GrayPressurePlate)
                .AddIngredient(ItemID.StoneBlock, 5)
                .AddTile(TileID.WorkBenches)
                .Register();
        }
    }

    // Ванильная плита продаётся за 10 серебра — с крафтом из камня это бесконечные деньги.
    // Поэтому продать её нельзя ни за сколько, а у торговцев цена прежняя
    public class PressurePlatePrice : GlobalItem
    {
        public const int VanillaPrice = 5000;

        public override bool AppliesToEntity(Item item, bool lateInstantiation) => item.type == ItemID.GrayPressurePlate;

        public override void SetDefaults(Item item) => item.value = 0;

        // Купленная плита уносит магазинную цену с собой: доложил к ней скрафченные — и продал всю стопку
        public override void OnCreated(Item item, ItemCreationContext context)
        {
            if (context is BuyItemCreationContext)
                item.shopCustomPrice = null;
        }
    }

    public class PressurePlateShopPrice : GlobalNPC
    {
        public override void ModifyShop(NPCShop shop)
        {
            foreach (NPCShop.Entry entry in shop.Entries)
            {
                if (entry.Item.type == ItemID.GrayPressurePlate)
                    entry.Item.shopCustomPrice ??= PressurePlatePrice.VanillaPrice;
            }
        }
    }
}
