using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.Projectiles
{
    // Клык, выбитый Зубодробилкой: из бойка при ударе об землю на половине заряда или из цели
    // при добивании. Летит дугой, ранит одного врага и бьётся о блоки.
    // ai[0] — индекс цели + 1, из которой клык выбит: её он не трогает
    public class ToothbreakerFang : ModProjectile
    {
        public const float DamageMult = 0.35f;

        private static readonly Color TrailGlow = new(120, 205, 255, 0);

        private const float Gravity = 0.3f;
        private const float MaxFallSpeed = 14f;

        public override string Texture => "SoADev/Content/Projectiles/Toothbreaker/ToothbreakerFang";

        public static void Spawn(Projectile source, Vector2 at, Vector2 velocity, NPC from = null)
        {
            Projectile.NewProjectile(source.GetSource_FromThis(), at, velocity, ModContent.ProjectileType<ToothbreakerFang>(),
                (int)(source.damage * DamageMult), source.knockBack * 0.3f, source.owner, from == null ? 0f : from.whoAmI + 1);
        }

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailCacheLength[Type] = 5;
            ProjectileID.Sets.TrailingMode[Type] = 2;
        }

        public override void SetDefaults()
        {
            Projectile.width = 10;
            Projectile.height = 10;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Melee;
            Projectile.penetrate = 1;
            Projectile.timeLeft = 90;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
        }

        public override bool? CanHitNPC(NPC target) => target.whoAmI + 1 == (int)Projectile.ai[0] ? false : null;

        public override void AI()
        {
            Projectile.velocity.Y = System.Math.Min(Projectile.velocity.Y + Gravity, MaxFallSpeed);
            Projectile.rotation = Projectile.velocity.ToRotation() + MathHelper.PiOver2;
            if (Main.dedServ)
                return;
            // Выбитый клык сверкает в первый тик, дальше летит с голубым отсветом
            if (Projectile.localAI[0]++ == 0f)
                SoAParticles.SpawnGlint(Projectile.Center, Color.White, 14f, 10);
            Lighting.AddLight(Projectile.Center, 0.1f, 0.25f, 0.35f);
        }

        public override void OnKill(int timeLeft)
        {
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(SoundID.Tink with { Volume = 0.35f, Pitch = 0.4f, MaxInstances = 3 }, Projectile.Center);
            ToothbreakerClub.ToothChips(Projectile.Center, 3);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            DrawTrail(Projectile, tex);
            Main.EntitySpriteDraw(tex, Projectile.Center - Main.screenPosition, null, lightColor, Projectile.rotation,
                tex.Size() / 2f, 1f, SpriteEffects.None, 0);
            return false;
        }

        // Голубой след летящего зуба: силуэт спрайта по старым местам. Им же летит зуб с ожерелья (AncientTooth)
        internal static void DrawTrail(Projectile projectile, Texture2D tex)
        {
            Texture2D glow = SilhouetteCache.Get(tex);
            for (int i = projectile.oldPos.Length - 1; i >= 1; i--)
            {
                if (projectile.oldPos[i] == Vector2.Zero)
                    continue;
                float t = 1f - i / (float)projectile.oldPos.Length;
                Main.EntitySpriteDraw(glow, projectile.oldPos[i] + projectile.Size / 2f - Main.screenPosition, null,
                    TrailGlow * (t * 0.5f), projectile.oldRot[i], tex.Size() / 2f, 0.6f + 0.4f * t, SpriteEffects.None, 0);
            }
        }
    }
}
