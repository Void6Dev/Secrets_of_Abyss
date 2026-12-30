using Microsoft.Xna.Framework;
using SoADev.Content.Items.Placeables;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles.Nature
{
    // Ракушечник: порода Погружённого города, толстые плиты с окаменевшими ракушками
    public class Shellstone_tile : ZoneStoneTile
    {
        protected override Color MapColor => new(92, 112, 130);
        protected override Color GapColor => new(14, 18, 25);
        protected override int StoneDust => DustID.Stone;
        protected override float Resist => 1.8f;
        protected override int PickPower => 180;
        protected override int StoneItem => ModContent.ItemType<Shellstone>();
    }
}
