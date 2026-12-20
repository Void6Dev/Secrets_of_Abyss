using Microsoft.Xna.Framework;
using SoA.Content.Items.Placeables;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoA.Content.Walls
{
    // Треснувшая кладка Древних: тёсаные блоки с выбитой волной, сколы и водоросли в швах.
    // Ею набраны рукотворные силуэты — коралловая арка, кладка руин
    public class Tidestone_wall_cracked : TideWall
    {
        public override void SetStaticDefaults()
        {
            DustType = DustID.Stone;
            HitSound = SoundID.Tink;
            AddMapEntry(new Color(52, 66, 82));
        }
    }

    // Та же кладка, поставленная игроком: годится для жилья
    public class AncientMasonryPlaced_wall : TideWall
    {
        public override string Texture => ModContent.GetInstance<Tidestone_wall_cracked>().Texture;

        public override void SetStaticDefaults()
        {
            Main.wallHouse[Type] = true;
            DustType = DustID.Stone;
            HitSound = SoundID.Tink;
            AddMapEntry(new Color(52, 66, 82));
            RegisterItemDrop(ModContent.ItemType<AncientMasonryWall>());
        }
    }
}
