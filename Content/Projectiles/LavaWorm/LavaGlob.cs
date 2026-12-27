using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;

namespace SoA.Content.Projectiles.LavaWorm
{
    // Сгусток лавы из пасти червя: летит дугой, на земле разливается горящей лужей. ai[0] — урон лужи
    public class LavaGlob : ModProjectile
    {
        internal const float Gravity = 0.14f;
        private const int Frames = 2;
        private const float Spin = 0.2f;

        public override void SetStaticDefaults() => Main.projFrames[Type] = Frames;

        public override void SetDefaults()
        {
            Projectile.width = 20;
            Projectile.height = 20;
            Projectile.hostile = true;
            Projectile.ignoreWater = true;
            Projectile.timeLeft = 300;
        }

        public override void AI()
        {
            Projectile.velocity.Y += Gravity;
            Projectile.rotation += Spin * (Projectile.velocity.X < 0f ? -1f : 1f);
            if (++Projectile.frameCounter % 8 == 0)
                Projectile.frame = (Projectile.frame + 1) % Frames;
            Lighting.AddLight(Projectile.Center, 1f, 0.45f, 0.12f);
            if (!Main.dedServ && Main.rand.NextBool(2))
                SoAParticles.SpawnMolten(Projectile.Center + Main.rand.NextVector2Circular(7f, 7f), Projectile.velocity * 0.2f, 2f, 30);
            Tile here = Framing.GetTileSafely(Projectile.Center);
            if (Projectile.velocity.Y > 0f && here.LiquidAmount > 0 && here.LiquidType == LiquidID.Lava)
                Projectile.Kill();
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            // Об стену или потолок просто разбивается
            if (oldVelocity.Y > 0f && Projectile.velocity.Y != oldVelocity.Y && Projectile.owner == Main.myPlayer)
                LavaPuddle.Pour(Projectile, (int)Projectile.ai[0], small: false);
            return true;
        }

        public override void OnHitPlayer(Player target, Player.HurtInfo info) => target.AddBuff(BuffID.OnFire, 120);

        public override void OnKill(int timeLeft)
        {
            SoundEngine.PlaySound(SoundID.Item74 with { Pitch = -0.2f, Volume = 0.55f, MaxInstances = 3 }, Projectile.Center);
            if (Main.dedServ)
                return;
            for (int i = 0; i < 16; i++)
                SoAParticles.SpawnMolten(Projectile.Center, new Vector2(Main.rand.NextFloat(-3f, 3f), Main.rand.NextFloat(-4.4f, -0.8f)), 2f * Main.rand.Next(1, 3), 60);
            SoAParticles.AddLight(Projectile.Center, new Color(255, 120, 40), 1.4f, 12);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D texture = TextureAssets.Projectile[Type].Value;
            Rectangle frame = texture.Frame(1, Frames, 0, Projectile.frame);
            SoAVfx.BeginPixelDeferred(Main.spriteBatch);
            Main.spriteBatch.Draw(texture, Projectile.Center - Main.screenPosition, frame, Color.White, Projectile.rotation, frame.Size() / 2f, 1f, SpriteEffects.None, 0f);
            SoAVfx.EndPixelBatch(Main.spriteBatch);
            return false;
        }
    }
}
