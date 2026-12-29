using Microsoft.Xna.Framework;
using SoADev.Content.Items.Placeables;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Walls
{
    // Природная стена Погружённого города: плиты ракушечника, редкие вставки — завиток, гребешок, рыбий скелет.
    // Жильём не считается, как и Tidestone_wall. Исходник листа — ~/.cache/soa-art/zone_stones/walls3.py
    public class Shellstone_wall : TideWall
    {
        protected override int BlendWith => ModContent.WallType<Tidestone_wall>();

        public override void SetStaticDefaults()
        {
            DustType = DustID.Stone;
            HitSound = SoundID.Tink;
            AddMapEntry(new Color(40, 51, 64));
        }
    }

    // Та же стена, поставленная игроком: годится для жилья
    public class ShellstonePlaced_wall : TideWall
    {
        public override string Texture => ModContent.GetInstance<Shellstone_wall>().Texture;

        public override void SetStaticDefaults()
        {
            Main.wallHouse[Type] = true;
            DustType = DustID.Stone;
            HitSound = SoundID.Tink;
            AddMapEntry(new Color(40, 51, 64));
            RegisterItemDrop(ModContent.ItemType<ShellstoneWall>());
        }
    }
}
