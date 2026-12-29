using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.Projectiles
{
    // Разряд с меченого врага в соседнего (LiveWireTagNPC). Летит только в свою цель
    // и сам по себе не прислужник: иначе разряд снова давал бы разряд.
    // Вид — пиксельная молния (PixelLightning): пока разряд летит, от врага-источника к нему
    // тянется тусклый ветвистый лидер; попав, канал вспыхивает целиком (белое ядро, ореол),
    // на цели вспышка, искры и треск, потом канал StrikeTicks мерцает и гаснет.
    // Попадание видят все: у владельца его отмечает OnHitNPC, у остальных — близость к цели
    public class LiveWireSpark : ModProjectile
    {
        private const float Speed = 9f;
        private const float Steer = 0.35f;
        private const int Updates = 4;                 // extraUpdates + 1
        private const int LifeTicks = 90;               // в обновлениях
        private const int StrikeTicks = 9;
        private const float StrikeReach = 10f;          // у чужих клиентов: ближе к цели — попал
        private const int FlickerUpdates = 6;           // форма канала меняется раз в столько обновлений

        private Vector2 _from;
        private bool _started;
        private bool _struck;
        private int _seed;

        public override string Texture => "SoADev/Assets/Textures/Vfx/SoftGlow"; // рисуется молнией

        private int TargetIndex => (int)Projectile.ai[0];

        public override void SetDefaults()
        {
            Projectile.width = 8;
            Projectile.height = 8;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Summon;
            Projectile.penetrate = -1;                 // после удара канал ещё мерцает; бьёт один раз (CanHitNPC)
            Projectile.tileCollide = false;
            Projectile.extraUpdates = Updates - 1;
            Projectile.timeLeft = LifeTicks;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
        }

        public override void AI()
        {
            if (!_started)
            {
                _started = true;
                _from = Projectile.Center;
                _seed = Main.rand.Next(1 << 20);
            }

            NPC target = Main.npc[TargetIndex];
            if (_struck)
            {
                Projectile.velocity = Vector2.Zero;
                if (target.active)
                    Projectile.Center = target.Center;
                return;
            }
            if (!target.active || target.dontTakeDamage)
            {
                Projectile.Kill();
                return;
            }

            Vector2 wanted = Projectile.DirectionTo(target.Center) * Speed;
            Projectile.velocity = Vector2.Lerp(Projectile.velocity, wanted, Steer);
            if (Projectile.owner != Main.myPlayer && Projectile.Distance(target.Center) < StrikeReach)
                Strike(target);

            if (!Main.dedServ)
                Lighting.AddLight(Projectile.Center, 0.25f, 0.4f, 0.6f);
        }

        public override bool? CanHitNPC(NPC target) => !_struck && target.whoAmI == TargetIndex ? null : false;

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone) => Strike(target);

        private void Strike(NPC target)
        {
            _struck = true;
            Projectile.timeLeft = StrikeTicks * Updates;
            Projectile.Center = target.Center;
            Projectile.velocity = Vector2.Zero;
            if (Main.dedServ)
                return;
            Vector2 at = target.Center;
            SoAImpactFx.Burst(at, 28f, LiveWireProjectile.ArcCore, LiveWireProjectile.ArcEdge, 7);
            SoAParticles.AddLight(at, LiveWireProjectile.ArcEdge, 1.2f, 10);
            SoAParticles.AddLight(_from, LiveWireProjectile.ArcEdge, 0.6f, 8);
            for (int i = 0; i < 7; i++)
                SoAParticles.SpawnStreak(at, Main.rand.NextVector2Unit() * Main.rand.NextFloat(2.5f, 6f), LiveWireProjectile.SparkColor,
                    2f, 0.15f, Main.rand.Next(10, 18), 2f);
            for (int i = 0; i < 6; i++)
            {
                Dust spark = Dust.NewDustDirect(target.position, target.width, target.height, DustID.Electric, 0f, 0f, 0, default, 0.8f);
                spark.noGravity = true;
                spark.velocity *= 2f;
            }
            SoundEngine.PlaySound(SoundID.Item93 with { Volume = 0.4f, Pitch = 0.3f, PitchVariance = 0.2f }, at);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (!_started)
                return false;
            Vector2 to = Projectile.Center;
            float length = Vector2.Distance(_from, to);
            if (length < 4f)
                return false;
            int flicker = Projectile.timeLeft / FlickerUpdates;

            if (!_struck)
            {
                // Лидер: тусклый, ветвистый, канал дёргается
                PixelLightning.Draw(_from, to, _seed + flicker, SoAVfx.Additive(LiveWireProjectile.ArcEdge) * 0.85f,
                    LiveWireProjectile.ArcHalo * 0.6f, 12f, 8f, 0.35f, width: 1, twigs: false);
                return false;
            }

            // Удар: канал в пиксель с ореолом вспыхивает и гаснет, мерцая
            float power = Projectile.timeLeft / (float)(StrikeTicks * Updates);
            if (power < 0.6f && flicker % 2 == 1)
                power *= 0.5f;
            PixelLightning.Draw(_from, to, _seed, SoAVfx.Additive(Color.Lerp(LiveWireProjectile.ArcEdge, LiveWireProjectile.ArcCore, power)) * Math.Min(1f, power * 1.4f),
                SoAVfx.Additive(LiveWireProjectile.ArcEdge) * power, 12f, 8f, 0.3f * power, width: 1,
                halo: LiveWireProjectile.ArcHalo * (0.7f * power), haloWidth: 1);
            return false;
        }
    }
}
