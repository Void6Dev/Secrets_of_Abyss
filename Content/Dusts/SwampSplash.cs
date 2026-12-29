using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;

namespace SoADev.Content.Dusts
{
    // Брызги болотной воды (SwampWaterStyle): тяжёлые тёмные капли — взлетают невысоко, в
    // воздухе вязнут, падают быстро и, шлёпнувшись в озеро, толкают зеркало. Под светом мира
    public class SwampSplash : ModDust
    {
        private const float Lift = 0.55f;          // от ванильного взлёта брызг
        private const float Gravity = 0.26f;       // тяжелее воды
        private const float Drag = 0.95f;          // вбок вязнут
        private const float Shrink = 0.985f;
        private const float DropImpulse = -0.25f;  // толчок по зеркалу, когда капля падает обратно

        public override void OnSpawn(Dust dust)
        {
            dust.velocity.X *= 0.6f;
            dust.velocity.Y *= Lift;
            dust.noGravity = true;                  // тяжесть — своя, в Update
            dust.noLight = true;
            dust.scale = Main.rand.NextFloat(0.8f, 1.15f);
            dust.alpha = 0;
        }

        public override bool Update(Dust dust)
        {
            dust.velocity.X *= Drag;
            dust.velocity.Y += Gravity;
            dust.position += dust.velocity;
            dust.scale *= Shrink;

            Tile tile = Framing.GetTileSafely(dust.position.ToTileCoordinates());
            bool inWater = tile.LiquidAmount > 0 && dust.position.Y % 16f > 16f * (1f - tile.LiquidAmount / 255f);
            if (dust.velocity.Y > 0f && inWater)
            {
                SwampWaterSurface.Poke(dust.position.X, DropImpulse * dust.scale, 1);
                dust.active = false;
            }
            else if (dust.scale < 0.4f || tile.HasTile && Main.tileSolid[tile.TileType])
            {
                dust.active = false;
            }
            return false;
        }

        public override Color? GetAlpha(Dust dust, Color lightColor) => lightColor;
    }
}
