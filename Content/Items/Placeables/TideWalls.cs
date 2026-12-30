using SoADev.Content.Walls;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Placeables
{
    // Стены Ничьего берега в руках игрока: 4 стены из блока на верстаке и обратно
    public abstract class TideWallItem : ModItem
    {
        protected const int WallsPerBlock = 4;

        protected abstract int Wall { get; }
        protected abstract int Block { get; }

        public override void SetStaticDefaults() => Item.ResearchUnlockCount = 400;

        public override void SetDefaults()
        {
            Item.DefaultToPlaceableWall(Wall);
            Item.width = 24;
            Item.height = 24;
        }

        public override void AddRecipes()
        {
            CreateRecipe(WallsPerBlock).AddIngredient(Block).AddTile(TileID.WorkBenches).Register();
            Recipe.Create(Block).AddIngredient(Type, WallsPerBlock).AddTile(TileID.WorkBenches).DisableDecraft().Register();
        }
    }

    public class TidestoneWall : TideWallItem
    {
        protected override int Wall => ModContent.WallType<TidestonePlaced_wall>();
        protected override int Block => ModContent.ItemType<Tidestone>();
    }

    public class TidesandWall : TideWallItem
    {
        protected override int Wall => ModContent.WallType<TidesandPlaced_wall>();
        protected override int Block => ModContent.ItemType<Tidesand>();
    }

    public class ShellstoneWall : TideWallItem
    {
        protected override int Wall => ModContent.WallType<ShellstonePlaced_wall>();
        protected override int Block => ModContent.ItemType<Shellstone>();
    }

    public class KelpwoodWall : TideWallItem
    {
        protected override int Wall => ModContent.WallType<KelpwoodPlaced_wall>();
        protected override int Block => ModContent.ItemType<Kelpwood>();
    }

    // Из кладки складывается приливный кирпич, и его можно разобрать обратно
    public class AncientMasonryWall : TideWallItem
    {
        protected override int Wall => ModContent.WallType<AncientMasonryPlaced_wall>();
        protected override int Block => ModContent.ItemType<Tidestone>();

        public override void AddRecipes()
        {
            base.AddRecipes();
            int brick = ModContent.ItemType<TidestoneBrick>();
            Recipe.Create(brick).AddIngredient(Type, WallsPerBlock).AddTile(TileID.WorkBenches).Register();
            CreateRecipe(WallsPerBlock).AddIngredient(brick).AddTile(TileID.WorkBenches).DisableDecraft().Register();
        }
    }

    public class SaltPlankWall : TideWallItem
    {
        protected override int Wall => ModContent.WallType<SaltPlank_wall>();
        protected override int Block => ItemID.PalmWood;
    }
}
