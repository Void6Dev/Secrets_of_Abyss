using Microsoft.Xna.Framework;
using SoADev.Content.Dusts;
using SoADev.Content.Items.Placeables;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Walls
{
    // Слежавшийся песок: волнистые слои с вдавленными ракушками. Ставится там, где порода
    // в клетке — Tidesand, чтобы стена за спиной совпадала с тем, во что упирается кирка.
    public class Tidesand_wall : TideWall
    {
        protected override int BlendWith => ModContent.WallType<Tidestone_wall>();

        public override void SetStaticDefaults()
        {
            DustType = ModContent.DustType<TidesandGrain>();
            HitSound = SoundID.Dig;
            AddMapEntry(new Color(26, 29, 96));
        }
    }

    // Та же стена, поставленная игроком: годится для жилья
    public class TidesandPlaced_wall : TideWall
    {
        public override string Texture => ModContent.GetInstance<Tidesand_wall>().Texture;

        public override void SetStaticDefaults()
        {
            Main.wallHouse[Type] = true;
            DustType = ModContent.DustType<TidesandGrain>();
            HitSound = SoundID.Dig;
            AddMapEntry(new Color(26, 29, 96));
            RegisterItemDrop(ModContent.ItemType<TidesandWall>());
        }
    }
}
