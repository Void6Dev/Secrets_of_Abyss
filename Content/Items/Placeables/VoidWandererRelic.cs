using Terraria.ModLoader;

namespace SoA.Content.Items.Placeables
{
    // Реликвия Пустотного скитальца (VoidWanderer.ModifyNPCLoot)
    public class VoidWandererRelic : BossRelic
    {
        protected override int RelicTile => ModContent.TileType<Tiles.Trophies.VoidWandererRelic>();
    }
}
