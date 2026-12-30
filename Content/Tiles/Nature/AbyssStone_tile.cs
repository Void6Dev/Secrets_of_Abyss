using Microsoft.Xna.Framework;
using SoADev.Content.Items.Placeables;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles.Nature
{
    // Камень бездны: гладкие чёрные глыбы на самом дне
    public class AbyssStone_tile : ZoneStoneTile
    {
        protected override Color MapColor => new(30, 32, 50);
        protected override Color GapColor => new(4, 4, 8);
        protected override int StoneDust => DustID.Obsidian;
        protected override float Resist => 2.5f;
        protected override int PickPower => 230;
        protected override int StoneItem => ModContent.ItemType<AbyssStone>();
    }
}
