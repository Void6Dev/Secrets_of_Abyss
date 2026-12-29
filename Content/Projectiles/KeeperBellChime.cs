using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Projectiles
{
    // Звон колокольчика Смотрительницы маяка: невидимый круг расходится от колокольчика,
    // бьёт каждую тварь по одному разу и отталкивает от смотрительницы. Сквозь стены не проходит.
    // Видно его только по ванильной пыли на фронте и по звуку колокольчика.
    // Пока колокольчика в игре нет, снаряд не регистрируется: см. IsLoadingEnabled
    public class KeeperBellChime : ModProjectile
    {
        public override string Texture => "SoADev/Assets/Textures/Vfx/SoftGlow";

        // Когда HasBell станет флагом мира, эту проверку убрать: загрузка мода идёт раньше любого мира
        public override bool IsLoadingEnabled(Mod mod) => NPCs.Town.LighthouseKeeper.HasBell;

        private const float Reach = 7f * 16f;
        private const int Growth = 18;

        private float Age => Projectile.localAI[0];

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 16;
            Projectile.friendly = true;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.hide = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;   // каждого — один раз
            Projectile.timeLeft = Growth + 2;
        }

        public override void AI()
        {
            if (Age == 0f && !Main.dedServ)
                SoundEngine.PlaySound(SoundID.Item35 with { Volume = 0.8f, PitchVariance = 0.15f }, Projectile.Center);

            Projectile.localAI[0]++;
            Projectile.velocity = Vector2.Zero;
            Lighting.AddLight(Projectile.Center, new Vector3(0.25f, 0.35f, 0.6f) * (1f - Age / Growth));

            if (!Main.dedServ && (int)Age % 3 == 1)
                RingDust(FrontRadius());
        }

        // Фронт быстро выходит и тормозит у края
        private float FrontRadius()
        {
            float t = Math.Min(1f, Age / Growth);
            return Reach * (1f - MathF.Pow(1f - t, 2f)) + 8f;
        }

        private void RingDust(float radius)
        {
            int count = 10 + (int)(radius / 8f);
            for (int i = 0; i < count; i++)
            {
                float a = MathHelper.TwoPi * i / count + Main.rand.NextFloat(-0.1f, 0.1f);
                Vector2 dir = a.ToRotationVector2();
                Dust d = Dust.NewDustPerfect(Projectile.Center + dir * radius, DustID.MagicMirror, dir * 1.2f);
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(0.9f, 1.2f) * (1f - Age / (Growth + 4f));
            }
        }

        public override bool PreDraw(ref Color lightColor) => false;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            Vector2 center = Projectile.Center;
            Vector2 nearest = Vector2.Clamp(center, targetHitbox.TopLeft(), targetHitbox.BottomRight());
            if (Vector2.Distance(center, nearest) > FrontRadius())
                return false;
            return Collision.CanHitLine(center, 1, 1, targetHitbox.Center.ToVector2(), 1, 1);
        }

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            // От неё, а не по ходу снаряда: снаряд стоит на месте
            modifiers.HitDirectionOverride = target.Center.X >= Projectile.Center.X ? 1 : -1;
        }
    }
}
