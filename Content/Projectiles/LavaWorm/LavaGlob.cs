using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Content.Projectiles.LavaWorm
{
    // Сгусток лавы из пасти червя: летит дугой, на земле разливается горящей лужей. ai[0] — урон лужи
    public class LavaGlob : ModProjectile
    {
        internal const float Gravity = 0.14f;
        private const int Frames = 2;
        private const float Spin = 0.2f;
        private static readonly Color Slag = new(255, 164, 92);      // ком темнее огня вокруг, иначе похож на мяч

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
            SoundEngine.PlaySound(LavaWormSounds.Splat, Projectile.Center);
            if (Main.dedServ)
                return;
            LavaWormFx.Burst(Projectile.Center + new Vector2(0f, 8f), 86f, 26, ground: Projectile.velocity.Y >= 0f, tall: 0.3f);
            for (int i = 0; i < 16; i++)
                SoAParticles.SpawnMolten(Projectile.Center, new Vector2(Main.rand.NextFloat(-3f, 3f), Main.rand.NextFloat(-4.4f, -0.8f)), 2f * Main.rand.Next(1, 3), 60);
            SoAParticles.AddLight(Projectile.Center, new Color(255, 120, 40), 1.4f, 12);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D texture = TextureAssets.Projectile[Type].Value;
            Rectangle frame = texture.Frame(1, Frames, 0, Projectile.frame);
            float speed = Projectile.velocity.Length();
            if (speed > 0.1f && LavaWormFx.Open(Main.spriteBatch))
            {
                Vector2 way = Projectile.velocity / speed;
                LavaWormFx.Tail(Main.spriteBatch, Projectile.Center + way * 5f, way, 54f + speed * 7f, 23f, 0.95f, Projectile.whoAmI * 0.31f);
                LavaWormFx.Close(Main.spriteBatch);
            }
            SoAVfx.BeginPixelDeferred(Main.spriteBatch);
            Main.spriteBatch.Draw(texture, Projectile.Center - Main.screenPosition, frame, Slag, Projectile.rotation, frame.Size() / 2f, 1f, SpriteEffects.None, 0f);
            SoAVfx.EndPixelBatch(Main.spriteBatch);
            return false;
        }
    }
}
