using Microsoft.Xna.Framework;
using SoADev.Content.Items.Placeables;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Walls
{
    // Природная стена глубин: валуны приливного камня, задник породы в зонах 3-5.
    // Небезопасная — жильём не считается: Main.wallHouse у модовых стен по умолчанию false
    public class Tidestone_wall : TideWall
    {
        protected override int BlendWith => ModContent.WallType<Tidesand_wall>();

        public override void SetStaticDefaults()
        {
            DustType = DustID.Stone;
            HitSound = SoundID.Tink;

            // Темнее и синее ванильного камня: на карте зоны 3-5 должны
            // отличаться от обычных пещер, иначе биом на ней теряется
            AddMapEntry(new Color(33, 44, 55));
        }
    }

    // Та же стена, поставленная игроком: годится для жилья
    public class TidestonePlaced_wall : TideWall
    {
        public override string Texture => ModContent.GetInstance<Tidestone_wall>().Texture;

        public override void SetStaticDefaults()
        {
            Main.wallHouse[Type] = true;
            DustType = DustID.Stone;
            HitSound = SoundID.Tink;
            AddMapEntry(new Color(33, 44, 55));
            RegisterItemDrop(ModContent.ItemType<TidestoneWall>());
        }
    }
}
