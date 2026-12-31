using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Content.Projectiles.LavaWorm
{
    // Горящая лужа на земле: стоять нельзя, перепрыгнуть можно. ai[0] = 1 — маленькая, от капли
    public class LavaPuddle : ModProjectile
    {
        private const int Frames = 8, FrameTicks = 4;
        private const int Life = 150, SmallLife = 96;
        private const int GrowTicks = 8, DryTicks = 36;
        private const int Width = 52, SmallWidth = 36;
        private const int SpriteFoot = 4;               // подошва лужи утоплена в землю

        private bool Small => Projectile.ai[0] == 1f;
        private ref float Age => ref Projectile.localAI[0];
        private int FullLife => Small ? SmallLife : Life;

        private float Spread => MathHelper.Clamp((Age + 1f) / GrowTicks, 0f, 1f) * MathHelper.Clamp((FullLife - Age) / DryTicks, 0f, 1f);

        internal static void Pour(Projectile from, int damage, bool small)
        {
            Point tile = from.Bottom.ToTileCoordinates();
            for (int y = tile.Y - 1; y <= tile.Y + 2; y++)
            {
                if (!WorldGen.SolidOrSlopedTile(tile.X, y))
                    continue;
                float ground = y * 16f + (Main.tile[tile.X, y].IsHalfBlock ? 8f : 0f);
                Projectile.NewProjectile(from.GetSource_FromAI(), new Vector2(from.Center.X, ground - 7f), Vector2.Zero,
                    ModContent.ProjectileType<LavaPuddle>(), damage, 0f, Main.myPlayer, small ? 1f : 0f);
                return;
            }
        }

        public override void SetStaticDefaults() => Main.projFrames[Type] = Frames;

        public override void SetDefaults()
        {
            Projectile.width = Width;
            Projectile.height = 14;
            Projectile.hostile = true;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = Life + 2;
        }

        public override void AI()
        {
            Age++;
            if (Age >= FullLife)
            {
                Projectile.Kill();
                return;
            }
            Projectile.frame = (int)(Age / FrameTicks) % Frames;
            Lighting.AddLight(Projectile.Center, 0.9f * Spread, 0.4f * Spread, 0.1f * Spread);
            if (!Main.dedServ && Main.rand.NextBool(10))
                SoAParticles.SpawnEmber(Projectile.Center + new Vector2(Main.rand.NextFloat(-20f, 20f) * Spread, 0f), new Vector2(0f, -1.4f), new Color(251, 122, 18), 2f, 40);
        }

        private int CurrentWidth => (int)((Small ? SmallWidth : Width) * Spread) / 4 * 4;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
            => new Rectangle((int)Projectile.Center.X - CurrentWidth / 2, projHitbox.Y, CurrentWidth, projHitbox.Height).Intersects(targetHitbox);

        public override bool CanHitPlayer(Player target) => Spread > 0.4f;
        public override void OnHitPlayer(Player target, Player.HurtInfo info) => target.AddBuff(BuffID.OnFire, 90);

        // Высыхая, сужается к середине: рисуется вырезанная середина кадра
        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D texture = TextureAssets.Projectile[Type].Value;
            Rectangle frame = texture.Frame(1, Frames, 0, Projectile.frame);
            int cut = (frame.Width - CurrentWidth) / 4 * 2;
            if (CurrentWidth < 4)
                return false;
            frame.X += cut;
            frame.Width -= cut * 2;
            var at = new Vector2((int)Projectile.Center.X / 2 * 2, Projectile.position.Y + Projectile.height + SpriteFoot) - Main.screenPosition;
            if (LavaWormFx.Open(Main.spriteBatch))
            {
                float half = CurrentWidth * 0.5f - 8f, ground = Projectile.position.Y + Projectile.height;
                var middle = new Vector2(Projectile.Center.X, ground - 2f);
                LavaWormFx.Flames(Main.spriteBatch, [middle - new Vector2(half, 0f), middle, middle + new Vector2(half, 0f)], [3f, 5f, 3f],
                    0.55f * Spread, (Small ? 20f : 30f) * Spread, 0.8f, -Vector2.UnitY, 1f, ground + SpriteFoot, Projectile.whoAmI * 0.31f);
                LavaWormFx.Piece(Main.spriteBatch, texture, texture, frame, new Vector2(frame.Width / 2f, frame.Height), at.Floor(), 0f, false, Color.White, new LavaWormFx.Look(0f, 0f, 0f, 0f), Vector2.Zero);
                LavaWormFx.Close(Main.spriteBatch);
            }
            return false;
        }
    }
}
