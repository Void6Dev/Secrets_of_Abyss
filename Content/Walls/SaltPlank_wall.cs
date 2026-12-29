using Microsoft.Xna.Framework;
using SoADev.Content.Items.Placeables;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Walls
{
    // Просоленные доски порта: выцветшее дерево с гвоздями, солью и балянусами
    public class SaltPlank_wall : TideWall
    {
        public override void SetStaticDefaults()
        {
            Main.wallHouse[Type] = true;
            DustType = DustID.t_BorealWood;
            HitSound = SoundID.Dig;
            AddMapEntry(new Color(84, 76, 71));
            RegisterItemDrop(ModContent.ItemType<SaltPlankWall>());
        }
    }
}
