using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.NPCs.Enemies;
using SoADev.Content.Projectiles.DrownedElderFight;

namespace SoADev.Content.Projectiles
{
    // Волна от сваи игрока: та же, что у старосты (ElderWave), только бьёт врагов — каждого один раз.
    // Задела вбитую сваю (DeadweightPlanted) — та гудит и гонит свои волны. ai[0] = 1 — волна самой сваи:
    // её она не слышит, иначе гул шёл бы без конца
    public class DeadweightWave : ElderWave
    {
        private const float KnockbackMult = 0.7f;

        private bool _rang;

        // Только у владельца source; ground — точка на земле, откуда бежит волна
        public static void Spawn(Projectile source, Vector2 ground, int side, float damageMult, bool fromPost = false)
            => Projectile.NewProjectile(source.GetSource_FromThis(), ground + new Vector2(side * 12f, -20f),
                new Vector2(side * Speed, 0f), ModContent.ProjectileType<DeadweightWave>(),
                (int)(source.damage * damageMult), source.knockBack * KnockbackMult, source.owner, fromPost ? 1f : 0f);

        public override void SetDefaults()
        {
            base.SetDefaults();
            Projectile.hostile = false;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Melee;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
        }

        public override void AI()
        {
            base.AI();
            if (Projectile.owner == Main.myPlayer && Projectile.ai[0] == 0f && !_rang)
                _rang = DeadweightPlanted.TryRing(Projectile);
        }

        // Волна разбивается о врага брызгами и катится дальше
        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (Main.dedServ)
                return;
            Vector2 at = new(Projectile.Center.X + Projectile.direction * 12f, MathHelper.Clamp(target.Center.Y, Projectile.position.Y, Projectile.Bottom.Y));
            for (int i = 0; i < 14; i++)
                SoAParticles.SpawnBloodDrop(at, new Vector2(Projectile.direction * Main.rand.NextFloat(-2f, 5f), -Main.rand.NextFloat(1f, 5.5f)),
                    Main.rand.NextBool(3) ? DrownedHauler.BloodFoam : DrownedHauler.BloodWater, Main.rand.NextBool(3) ? 4f : 2f, 32);
        }
    }
}
