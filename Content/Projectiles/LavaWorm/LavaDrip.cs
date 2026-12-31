using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Content.Projectiles.LavaWorm
{
    // Лава, что льётся с червя в прыжке: падает прямо вниз, на земле горит недолго
    public class LavaDrip : ModProjectile
    {
        private const float Gravity = 0.22f, MaxFall = 11f;

        public override void SetDefaults()
        {
            Projectile.width = 12;
            Projectile.height = 18;
            Projectile.hostile = true;
            Projectile.ignoreWater = true;
            Projectile.timeLeft = 240;
        }

        public override void AI()
        {
            Projectile.velocity.Y = MathHelper.Min(Projectile.velocity.Y + Gravity, MaxFall);
            Lighting.AddLight(Projectile.Center, 0.8f, 0.35f, 0.1f);
            if (!Main.dedServ)
                SoAParticles.SpawnMolten(Projectile.Top + new Vector2(Main.rand.NextFloat(-5f, 5f), 0f), new Vector2(0f, 1f), 2f * Main.rand.Next(1, 3), 26);
            Tile here = Framing.GetTileSafely(Projectile.Center);
            if (here.LiquidAmount > 0 && here.LiquidType == LiquidID.Lava)
                Projectile.Kill();
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            if (Projectile.owner == Main.myPlayer)
                LavaPuddle.Pour(Projectile, Projectile.damage, small: true);
            return true;
        }

        public override void OnHitPlayer(Player target, Player.HurtInfo info) => target.AddBuff(BuffID.OnFire, 90);

        public override void OnKill(int timeLeft)
        {
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(LavaWormSounds.Splat with { Volume = 0.3f, Pitch = 0.35f, MaxInstances = 3 }, Projectile.Bottom);
            LavaWormFx.Burst(Projectile.Bottom, 40f, 18, ground: true);
            for (int i = 0; i < 6; i++)
                SoAParticles.SpawnMolten(Projectile.Bottom, new Vector2(Main.rand.NextFloat(-2f, 2f), Main.rand.NextFloat(-3f, -0.6f)), 2f, 40);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (!LavaWormFx.Open(Main.spriteBatch))
                return true;
            LavaWormFx.Tail(Main.spriteBatch, Projectile.Center + new Vector2(0f, 4f), Vector2.UnitY, 30f + Projectile.velocity.Y * 6f, 12f, MathHelper.Lerp(1f, 0.72f, LavaWormFx.Lake), Projectile.whoAmI * 0.31f);
            LavaWormFx.Close(Main.spriteBatch);
            return false;
        }

        public override Color? GetAlpha(Color lightColor) => Color.White;
    }
}
