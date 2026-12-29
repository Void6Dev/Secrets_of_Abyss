using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Buffs;

namespace SoADev.Content.Projectiles
{
    // Горящая земля за огненным колесом Инферно-сюрикена: язык пламени на грунте, жжёт
    // тех, кто в нём стоит. Вид — как у ванильного огня: кадры в цветах пыли факела и сама пыль.
    //   ai[0] — время горения в тиках, ai[1] — сдвиг фазы анимации
    public class InfernoGroundFire : ModProjectile
    {
        public override string Texture => "SoADev/Content/Projectiles/InfernoShuriken/InfernoGroundFire";

        private const int Frames = 4;
        private const int FrameTicks = 5;
        private const int FadeTicks = 24;
        private const int HitCooldown = 30;
        private const int HellFireTicks = 120;
        private static readonly Vector3 LightColor = new(1f, 0.3f, 0.1f);

        private int Duration => Math.Max(1, (int)Projectile.ai[0]);
        private ref float Age => ref Projectile.localAI[0];

        public override void SetStaticDefaults() => Main.projFrames[Type] = Frames;

        public override void SetDefaults()
        {
            Projectile.width = 16;
            Projectile.height = 20;
            Projectile.friendly = true;
            Projectile.hostile = false;
            Projectile.DamageType = DamageClass.Ranged;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = false;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = HitCooldown;
            Projectile.timeLeft = 600;
        }

        // Разгорается и гаснет: 0..1
        private float Life => Math.Min(Math.Min(Age / 6f, 1f), Math.Min((Duration - Age) / FadeTicks, 1f));

        public override void AI()
        {
            if (Age == 0f)
                Projectile.timeLeft = Duration;
            Age++;
            Projectile.velocity = Vector2.Zero;

            // В воде не горит
            if (Projectile.wet && Age > 1f)
            {
                Projectile.Kill();
                return;
            }

            int frame = (int)(Age / FrameTicks + Projectile.ai[1]) % Frames;
            Projectile.frame = frame;

            if (Main.dedServ)
                return;
            float life = Math.Max(Life, 0f);
            Lighting.AddLight(Projectile.Center, LightColor * (0.7f * life));
            if (Main.rand.NextFloat() < 0.18f * life)
            {
                Dust d = Dust.NewDustDirect(Projectile.position, Projectile.width, Projectile.height, DustID.Torch,
                    0f, -1.5f, 100, default, Main.rand.NextFloat(1.2f, 2f));
                d.noGravity = true;
                d.velocity.X *= 0.4f;
            }
        }

        public override bool? CanHitNPC(NPC target) => Life > 0.3f ? null : false;

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            target.AddBuff(ModContent.BuffType<HellFireDebuff>(), HellFireTicks);
            InfernoEmberGlobalNPC.Mark(target, Projectile.owner, HellFireTicks);
        }

        // Огонь светится сам; гаснет, опускаясь в землю — без масштабирования пикселей
        public override bool PreDraw(ref Color lightColor)
        {
            float life = Math.Max(Life, 0f);
            if (life <= 0f)
                return false;

            Texture2D tex = TextureAssets.Projectile[Type].Value;
            int frameHeight = tex.Height / Frames;
            int visible = (int)(frameHeight * life / 2f) * 2;
            if (visible <= 0)
                return false;
            Rectangle source = new(0, Projectile.frame * frameHeight + frameHeight - visible, tex.Width, visible);
            Vector2 bottom = new(MathF.Floor(Projectile.Center.X / 2f) * 2f, MathF.Floor(Projectile.Bottom.Y / 2f) * 2f);
            Main.EntitySpriteDraw(tex, bottom - Main.screenPosition, source, Color.White * 0.9f, 0f,
                new Vector2(tex.Width / 2f, visible), 1f, SpriteEffects.None, 0);
            return false;
        }
    }
}
