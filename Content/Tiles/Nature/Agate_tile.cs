using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Content.Items.Placeables;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles.Nature
{
    // Агат: стенки и островок пещеры с мерцанием (ShimmerVaultDecor). Мягкий, как приливный камень, на месте которого
    // лежит: пещеру держит скорлупа из печатного камня за ним
    public class Agate_tile : ZoneStoneTile
    {
        protected override Color MapColor => new(126, 84, 148);
        protected override Color GapColor => new(18, 12, 34);
        protected override int StoneDust => DustID.PurpleCrystalShard;
        protected override float Resist => 1.2f;
        protected override int PickPower => 35;
        protected override int StoneItem => ModContent.ItemType<Agate>();

        // Островок посреди озера — срез агата с кольцами по его очертаниям
        public override bool PreDraw(int i, int j, SpriteBatch spriteBatch)
            => !ShimmerVaultView.TryDrawIsland(spriteBatch, i, j) && base.PreDraw(i, j, spriteBatch);
    }
}
