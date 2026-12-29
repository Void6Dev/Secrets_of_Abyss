using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Placeables
{
    // Реликвия Короля-краба (King_crab.ModifyNPCLoot)
    public class KingCrabRelic : BossRelic
    {
        protected override int RelicTile => ModContent.TileType<Tiles.Trophies.KingCrabRelic>();

        public override void SetStaticDefaults()
        {
            base.SetStaticDefaults();
            // В мерцании превращается в альтернативную реликвию и обратно
            ItemID.Sets.ShimmerTransformToItem[Type] = ModContent.ItemType<KingCrabRelicAlt>();
        }
    }

    // Альтернативная реликвия: только из обычной через мерцание (и обратно в обычную)
    public class KingCrabRelicAlt : BossRelic
    {
        public override string Texture => "SoADev/Content/Items/Placeables/KingCrabRelic_alt";

        protected override int RelicTile => ModContent.TileType<Tiles.Trophies.KingCrabRelicAlt>();

        public override void SetStaticDefaults()
        {
            base.SetStaticDefaults();
            ItemID.Sets.ShimmerTransformToItem[Type] = ModContent.ItemType<KingCrabRelic>();
        }
    }
}
