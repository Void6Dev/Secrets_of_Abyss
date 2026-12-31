using Microsoft.Xna.Framework;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Walls
{
    // Природная стена пещеры с мерцанием. Поверх неё ShimmerVaultView рисует кольца агата и дальний грот; сам лист виден,
    // только пока их рисунок не готов. Жильём не считается. Исходник листа — ~/.cache/soa-art/shimmer_vault/tile.py
    public class Agate_wall : TideWall
    {
        public override void SetStaticDefaults()
        {
            DustType = DustID.PurpleCrystalShard;
            HitSound = SoundID.Tink;
            AddMapEntry(new Color(62, 42, 88));
        }
    }
}
