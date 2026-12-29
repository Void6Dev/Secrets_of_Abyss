using Terraria.ModLoader;

namespace SoADev.Content.Items.Placeables
{
    // Реликвия Утонувшего старосты (DrownedElder.ModifyNPCLoot, мимо мешка)
    public class DrownedElderRelic : BossRelic
    {
        protected override int RelicTile => ModContent.TileType<Tiles.Trophies.DrownedElderRelic>();
    }
}
