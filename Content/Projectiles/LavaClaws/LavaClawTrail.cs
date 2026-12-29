using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Buffs;

namespace SoADev.Content.Projectiles
{
    // Раскалённый след когтей: жжёт всё, что коснулось разрезов, слабее самого удара и копит
    // в метке столько же, сколько нанёс. Отдельный снаряд, а не ветка в LavaClawSlash: у него
    // свой счётчик неуязвимости, поэтому коготь и след попадают по цели независимо, по разу за
    // взмах, и урон идёт по обычным правилам. Рисует и хранит разрезы сам удар, здесь только урон.
    //   ai[0] — whoAmI удара, ai[1] — его identity (слот могут занять другим снарядом)
    public class LavaClawTrail : ModProjectile
    {
        public override string Texture => "SoADev/Assets/Textures/Vfx/SoftGlow";

        public const float DamageFactor = 0.35f;   // доля урона удара; метка копит этот же уменьшенный урон

        private const int MaxLifeTicks = 40;       // страховка: обычно снаряд гаснет вместе со следом

        public override void SetDefaults()
        {
            Projectile.width = 16;
            Projectile.height = 16;
            Projectile.friendly = true;
            Projectile.hostile = false;
            Projectile.DamageType = DamageClass.Melee;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.ownerHitCheck = true;       // сквозь стену не жжёт
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;   // каждого — один раз за след
            Projectile.timeLeft = MaxLifeTicks;
        }

        // Только на машине хозяина: у остальных whoAmI удара другой, а урон считает он один
        private LavaClawSlash Slash
        {
            get
            {
                Projectile parent = Main.projectile[(int)Projectile.ai[0]];
                return parent.active && parent.owner == Projectile.owner && parent.identity == (int)Projectile.ai[1]
                    ? parent.ModProjectile as LavaClawSlash
                    : null;
            }
        }

        public override void AI()
        {
            Projectile.velocity = Vector2.Zero;
            Projectile.Center = Main.player[Projectile.owner].MountedCenter;

            if (Projectile.owner != Main.myPlayer)
                return;

            LavaClawSlash slash = Slash;
            if (slash == null || !slash.TrailIsHot)
                Projectile.Kill();
        }

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
            => Slash?.TrailHits(targetHitbox) ?? false;

        public override bool ShouldUpdatePosition() => false;

        public override bool PreDraw(ref Color lightColor) => false;

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            target.AddBuff(ModContent.BuffType<LavaExplosionDebuff>(), LavaClawSlash.MarkTicks);
            target.GetGlobalNPC<LavaExplosionGlobalNPC>().AddMark(target, Projectile.owner, Projectile.damage,
                Slash?.SweepAngle ?? 0f, heavy: false, weak: true);

            if (Main.dedServ)
                return;

            // Шипит на теле: без искры и стоп-кадра, это не удар, а ожог
            Vector2 at = Main.rand.NextVector2FromRectangle(target.Hitbox);
            for (int i = 0; i < 3; i++)
            {
                SoAParticles.SpawnEmber(at + Main.rand.NextVector2Circular(6f, 6f),
                    new Vector2(Main.rand.NextFloatDirection() * 0.6f, -Main.rand.NextFloat(0.6f, 2f)),
                    LavaClawFx.LavaOrange, 2f, Main.rand.Next(20, 36));
            }
            SoAParticles.SpawnGlow(at, Vector2.Zero, LavaClawFx.DeepRed * 0.6f, 14f, 36f, 8);
        }
    }
}
