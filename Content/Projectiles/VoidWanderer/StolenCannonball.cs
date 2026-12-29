using System;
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

namespace SoADev.Content.Projectiles.VoidWandererFight
{
    // Ядро из краденой пушки: летит прямо, сквозь постройки, и рвётся на отметке. Ранит и самого скитальца, если
    // подвести его под выстрел. ai[0] — босс, ai[1], ai[2] — отметка.
    // Спрайт — 4 кадра вращения по кругу, тёмный чугун с огненной каймой: на космосе арены видна она
    public class StolenCannonball : ModProjectile
    {
        internal const float Speed = 17f;
        internal const float Blast = 74f;
        private const int BlastTicks = 28, HurtTicks = 4;      // ранит только вспышка, дальше догорает и дымит
        private const int SafeTicks = 8;

        private ref float Age => ref Projectile.localAI[0];
        private ref float Burst => ref Projectile.localAI[1];       // тики взрыва

        private Vector2 Mark => new(Projectile.ai[1], Projectile.ai[2]);

        public override string Texture => "SoADev/Content/Projectiles/VoidWanderer/StolenCannonball";

        public override void SetStaticDefaults()
        {
            Main.projFrames[Type] = 4;
        }

        public override void SetDefaults()
        {
            Projectile.width = 26;
            Projectile.height = 26;
            Projectile.hostile = true;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.timeLeft = 160;
        }

        public override void AI()
        {
            if (++Age == 1f && !Main.dedServ)
                SoundEngine.PlaySound(WandererSounds.CannonShot, Projectile.Center);
            Lighting.AddLight(Projectile.Center, new Vector3(0.9f, 0.5f, 0.2f) * MathF.Max(0f, 1f - Burst / 14f));
            if (Burst > 0f)
            {
                Projectile.velocity = Vector2.Zero;
                if (++Burst > BlastTicks)
                    Projectile.Kill();
                return;
            }
            Projectile.frameCounter++;
            Projectile.frame = Projectile.frameCounter / 4 % 4;
            if (Main.rand.NextBool(2) && !Main.dedServ)
                SoAParticles.SpawnEmber(Projectile.Center + Main.rand.NextVector2Circular(8f, 8f), -Projectile.velocity * 0.12f, new Color(255, 118, 44), 2f, 24);

            // долетело до отметки: следующий шаг её уже перескочит
            if (Vector2.Dot(Mark - Projectile.Center, Projectile.velocity) <= Projectile.velocity.LengthSquared() * 0.5f)
            {
                Explode(Mark);
                return;
            }
            VoidWanderer boss = VoidWanderer.Of(Projectile.ai[0]);
            if (boss != null && Age > SafeTicks && Projectile.Hitbox.Intersects(boss.NPC.Hitbox))
            {
                if (Main.netMode != NetmodeID.MultiplayerClient)
                    boss.HitByBall(Math.Sign(Projectile.velocity.X));
                Explode(Projectile.Center);
            }
        }

        private void Explode(Vector2 at)
        {
            Burst = 1f;
            Projectile.Center = at;
            Projectile.velocity = Vector2.Zero;
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(WandererSounds.CannonBlast, at);
            SoAParticles.AddLight(at, new Color(255, 160, 84), 2.6f, 14);
            for (int i = 0; i < 9; i++)
                SoAParticles.SpawnEmber(at, Main.rand.NextVector2CircularEdge(7f, 7f) * Main.rand.NextFloat(0.4f, 1f), new Color(255, 118, 44), i < 4 ? 4f : 2f, Main.rand.Next(30, 58));
            for (int i = 0; i < 4; i++)
                SoAParticles.SpawnMolten(at, new Vector2(Main.rand.NextFloat(-5f, 5f), Main.rand.NextFloat(-6f, -1f)), 4f, 60);
            for (int i = 0; i < 5; i++)
                VoidWanderer.Spark(at, Main.rand.NextVector2Circular(6f, 6f), 1.1f);
        }

        public override bool CanHitPlayer(Player target) => Burst <= HurtTicks;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
            => Burst <= 0f ? null : Vector2.Distance(Vector2.Clamp(Projectile.Center, targetHitbox.TopLeft(), targetHitbox.BottomRight()), Projectile.Center) < Blast;

        public override void OnHitPlayer(Player target, Player.HurtInfo info)
        {
            if (Burst <= 0f)
                Explode(Projectile.Center);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            SpriteBatch sb = Main.spriteBatch;
            SoAVfx.BeginPixelDeferred(sb);
            if (Burst > 0f)
            {
                WandererGunFx.Fire(sb, () => WandererGunFx.Blast(sb, Projectile.Center, (Burst - 1f) / BlastTicks, Blast));
                SoAVfx.EndPixelBatch(sb);
                return false;
            }

            float speed = MathF.Max(Projectile.velocity.Length(), 0.1f);
            Vector2 way = Projectile.velocity / speed;
            float left = Vector2.Distance(Mark, Projectile.Center) / speed, spent = VoidWanderer.CannonLock + Age;
            WandererGunFx.Fire(sb, () => WandererGunFx.Mark(sb, Mark, Blast, spent / (spent + left), 1f));
            // Хвост растёт из дула и не длиннее пройденного
            AscentBlaze.Fire(sb, () => AscentBlaze.Tail(sb, Projectile.Center, way, MathF.Min(Age * speed + 20f, 170f), 21f, 1f, WandererGunFx.SeedOf(Mark)));

            Texture2D sheet = TextureAssets.Projectile[Type].Value;
            Rectangle frame = sheet.Frame(1, 4, 0, Projectile.frame);
            sb.Draw(sheet, (VoidWanderer.Snap(Projectile.Center) - Main.screenPosition).Floor(), frame, Color.White, 0f, frame.Size() / 2f, 1f, SpriteEffects.None, 0f);
            SoAVfx.EndPixelBatch(sb);
            return false;
        }
    }
}
