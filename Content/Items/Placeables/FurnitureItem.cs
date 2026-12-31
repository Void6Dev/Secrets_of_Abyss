using SoADev.Content.Tiles.Furniture.Sets;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Placeables
{
    // Предмет мебельного набора: ставит свой тайл, цена и рецепт — как у ванильных наборов.
    // Регистрирует FurnitureSet, а не автозагрузка
    [Autoload(false)]
    public class FurnitureItem(FurnitureSet set, FurnitureKind kind) : ModItem
    {
        private const string Folder = "SoADev/Content/Items/Placeables/";

        [CloneByReference] private readonly FurnitureSet _set = set;
        private readonly FurnitureKind _kind = kind;

        protected override bool CloneNewInstances => true;

        public override string Name => _set.Name + _kind;
        public override string Texture => Folder + _set.Folder + "/" + Name;

        public override void SetStaticDefaults() => Item.ResearchUnlockCount = _kind == FurnitureKind.Platform ? 200 : 1;

        public override void SetDefaults()
        {
            Item.DefaultToPlaceableTile(_set.TileType(_kind));
            Item.value = _kind switch
            {
                FurnitureKind.Bed => 2000,
                FurnitureKind.Candelabra => 1500,
                FurnitureKind.Chandelier => 3000,
                FurnitureKind.Chest or FurnitureKind.Lamp => 500,
                FurnitureKind.Door => 200,
                FurnitureKind.Chair or FurnitureKind.Toilet or FurnitureKind.WorkBench => 150,
                FurnitureKind.Candle => 60,
                FurnitureKind.Lantern or FurnitureKind.Platform => 0,
                _ => 300,
            };
        }

        public override void AddRecipes()
        {
            if (_set.Block == null)
                return;
            int block = _set.Block();
            if (_kind == FurnitureKind.Platform)
            {
                CreateRecipe(2).AddIngredient(block).Register();
                Recipe.Create(block).AddIngredient(Type, 2).DisableDecraft().Register();
                return;
            }

            Recipe recipe = CreateRecipe();
            switch (_kind)
            {
                case FurnitureKind.WorkBench:
                    recipe.AddIngredient(block, 10);
                    break;
                case FurnitureKind.Table:
                    recipe.AddIngredient(block, 8).AddTile(TileID.WorkBenches);
                    break;
                case FurnitureKind.Chair:
                    recipe.AddIngredient(block, 4).AddTile(TileID.WorkBenches);
                    break;
                case FurnitureKind.Door:
                    recipe.AddIngredient(block, 6).AddTile(TileID.WorkBenches);
                    break;
                case FurnitureKind.Chest:
                    recipe.AddIngredient(block, 8).AddRecipeGroup(RecipeGroupID.IronBar, 2).AddTile(TileID.WorkBenches);
                    break;
                case FurnitureKind.Sink:
                    recipe.AddIngredient(block, 6).AddIngredient(ItemID.WaterBucket).AddTile(TileID.WorkBenches);
                    break;
                case FurnitureKind.Candle:
                    recipe.AddIngredient(block, 4).AddIngredient(ItemID.Torch).AddTile(TileID.WorkBenches);
                    break;
                case FurnitureKind.Candelabra:
                    recipe.AddIngredient(block, 5).AddIngredient(ItemID.Torch, 3).AddTile(TileID.WorkBenches);
                    break;
                case FurnitureKind.Lantern:
                    recipe.AddIngredient(block, 6).AddIngredient(ItemID.Torch).AddTile(TileID.WorkBenches);
                    break;
                case FurnitureKind.Lamp:
                    recipe.AddIngredient(block, 3).AddIngredient(ItemID.Torch).AddTile(TileID.WorkBenches);
                    break;
                case FurnitureKind.Chandelier:
                    recipe.AddIngredient(block, 4).AddIngredient(ItemID.Torch, 4).AddIngredient(ItemID.Chain).AddTile(TileID.Anvils);
                    break;
                case FurnitureKind.Bed:
                    recipe.AddIngredient(block, 15).AddIngredient(ItemID.Silk, 5).AddTile(TileID.Sawmill);
                    break;
                case FurnitureKind.Sofa:
                    recipe.AddIngredient(block, 5).AddIngredient(ItemID.Silk, 2).AddTile(TileID.Sawmill);
                    break;
                case FurnitureKind.Bathtub:
                    recipe.AddIngredient(block, 14).AddTile(TileID.Sawmill);
                    break;
                case FurnitureKind.Toilet:
                    recipe.AddIngredient(block, 6).AddTile(TileID.Sawmill);
                    break;
                case FurnitureKind.Bookcase:
                    recipe.AddIngredient(block, 20).AddIngredient(ItemID.Book, 10).AddTile(TileID.Sawmill);
                    break;
                case FurnitureKind.Dresser:
                    recipe.AddIngredient(block, 16).AddTile(TileID.Sawmill);
                    break;
                case FurnitureKind.Piano:
                    recipe.AddIngredient(block, 15).AddIngredient(ItemID.Bone, 4).AddIngredient(ItemID.Book).AddTile(TileID.Sawmill);
                    break;
                case FurnitureKind.Clock:
                    recipe.AddIngredient(block, 10).AddRecipeGroup(RecipeGroupID.IronBar, 3).AddIngredient(ItemID.Glass, 6).AddTile(TileID.Sawmill);
                    break;
            }
            recipe.Register();
        }
    }
}
