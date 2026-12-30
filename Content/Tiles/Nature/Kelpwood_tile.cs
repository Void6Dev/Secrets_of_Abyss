using Microsoft.Xna.Framework;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Placeables;

namespace SoADev.Content.Tiles.Nature
{
    // Древесина ламинарии: перекрученные одеревеневшие стебли, из них сложены полые деревья Чёрного леса
    // (TideOceanPass.HollowTrees). Исходник листа — ~/.cache/soa-art/black_forest/kelpwood.py
    public class Kelpwood_tile : ZoneStoneTile
    {
        protected override Color MapColor => new(92, 84, 52);
        protected override Color GapColor => new(12, 12, 9);
        protected override int StoneDust => DustID.t_BorealWood;
        protected override float Resist => 1.2f;
        protected override int PickPower => 35;
        protected override int StoneItem => ModContent.ItemType<Kelpwood>();

        public override void SetStaticDefaults()
        {
            base.SetStaticDefaults();
            HitSound = SoundID.Dig;
        }
    }
}
