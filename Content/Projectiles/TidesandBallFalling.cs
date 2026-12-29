using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Dusts;
using SoADev.Content.Items.Placeables;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Content.Projectiles
{
    // Падающий блок Tidesand: ванильный ИИ падающего тайла,
    // при приземлении ставит обратно Tidesand_tile (маппинг в TileID.Sets.FallingBlockProjectile)
    public class TidesandBallFalling : ModProjectile
    {
        public override string Texture => "SoADev/Content/Items/Placeables/Tidesand";

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.FallingBlockDoesNotFallThroughPlatforms[Type] = true;
            ProjectileID.Sets.ForcePlateDetection[Type] = true;
            // Без этого маппинга ванильный ИИ при приземлении ставит землю (тайл 0)
            ProjectileID.Sets.FallingBlockTileItem[Type] = new ProjectileID.Sets.FallingBlockTileItemInfo(
                ModContent.TileType<Tidesand_tile>(), ModContent.ItemType<Tidesand>());
        }

        public override void SetDefaults()
        {
            Projectile.width = 10;
            Projectile.height = 10;
            Projectile.knockBack = 6f;
            Projectile.friendly = false;
            Projectile.hostile = true;
            Projectile.penetrate = -1;
            Projectile.aiStyle = ProjAIStyleID.FallingTile;
        }

        // Ванильный ИИ сыплет шлейф песчинок только за ванильным песком (тип 31) —
        // повторяем то же самое своими синими песчинками
        public override void PostAI()
        {
            if (Main.dedServ || !Main.rand.NextBool(2))
                return;
            Dust d = Dust.NewDustDirect(Projectile.position, Projectile.width, Projectile.height,
                ModContent.DustType<TidesandGrain>(), 0f, Projectile.velocity.Y / 2f);
            d.velocity.X *= 0.4f;
        }
    }
}
