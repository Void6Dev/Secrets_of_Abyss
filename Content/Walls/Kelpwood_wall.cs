using Microsoft.Xna.Framework;
using SoADev.Content.Items.Placeables;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Walls
{
    // Нутро полого дерева Чёрного леса. Жильём не считается. Исходник листа — ~/.cache/soa-art/black_forest/kelpwood.py
    public class Kelpwood_wall : TideWall
    {
        public override void SetStaticDefaults()
        {
            DustType = DustID.t_BorealWood;
            HitSound = SoundID.Dig;
            AddMapEntry(new Color(46, 42, 28));
        }
    }

    // Та же стена, поставленная игроком: годится для жилья
    public class KelpwoodPlaced_wall : TideWall
    {
        public override string Texture => ModContent.GetInstance<Kelpwood_wall>().Texture;

        public override void SetStaticDefaults()
        {
            Main.wallHouse[Type] = true;
            DustType = DustID.t_BorealWood;
            HitSound = SoundID.Dig;
            AddMapEntry(new Color(46, 42, 28));
            RegisterItemDrop(ModContent.ItemType<KelpwoodWall>());
        }
    }
}
