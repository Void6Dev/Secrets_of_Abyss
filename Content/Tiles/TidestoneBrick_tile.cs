using Microsoft.Xna.Framework;
using SoADev.Content.Items.Placeables;
using SoADev.Content.Tiles.Nature;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles
{
    // Приливный кирпич: складывается из треснувшей кладки. Тёсаные блоки, каждый четвёртый ряд мира — резной пояс с волной.
    // Раскладка листа — ZoneStoneTile, исходник — ~/.cache/soa-art/zone_stones/bricks.py
    public class TidestoneBrick_tile : ZoneStoneTile
    {
        protected override Color MapColor => new(80, 98, 118);
        protected override Color GapColor => new(14, 18, 25);
        protected override int StoneDust => DustID.Stone;
        protected override float Resist => 1.2f;
        protected override int PickPower => 35;
        protected override int StoneItem => ModContent.ItemType<TidestoneBrick>();

        public override void SetStaticDefaults()
        {
            base.SetStaticDefaults();
            Main.tileBrick[Type] = true;
        }
    }
}
