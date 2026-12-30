using Microsoft.Xna.Framework;
using SoADev.Content.Items.Placeables;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles.Nature
{
    // Корневой камень: порода Чёрного леса, глыбы, оплетённые корнями ламинарии
    public class Rootstone_tile : ZoneStoneTile
    {
        protected override Color MapColor => new(44, 78, 72);
        protected override Color GapColor => new(8, 15, 18);
        protected override int StoneDust => DustID.Stone;
        protected override float Resist => 1.5f;
        protected override int PickPower => 100;
        protected override int StoneItem => ModContent.ItemType<Rootstone>();
    }
}
