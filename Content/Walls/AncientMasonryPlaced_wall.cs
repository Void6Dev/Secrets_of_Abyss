using Microsoft.Xna.Framework;
using SoADev.Content.Items.Placeables;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Walls
{
    // Треснувшая кладка Древних: тёсаные блоки с выбитой волной, сколы и водоросли в швах.
    // Только из рук игрока: годится для жилья. В мире раньше стояла на арках — теперь там ReefCoral_wall
    public class AncientMasonryPlaced_wall : TideWall
    {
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
