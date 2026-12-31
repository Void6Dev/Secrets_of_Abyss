using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Animation;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;

namespace SoADev.Content.Projectiles
{
    // Брошенная гроздь (BerryBunch): в воде быстро теряет ход, повисает, качается и светит, пока не выгорит. На суше просто
    // лежит. Попал в неё ягодой из рогатки (SlingBerry) — вздувается и лопается на всю округу.
    // Для леса это чужой свет (ForestLights), для змея — приманка (DeepBeastLure). ai[0] — тики до взрыва, 0 — висит
    public class BerryBunchLight : ModProjectile
    {
        private const int LifeTicks = 3600, FadeTicks = 200;
        private const float WaterDrag = 0.95f, BobSpeed = 0.035f, BobPull = 0.012f, Gravity = 0.25f, MaxFall = 9f;
        private static readonly Vector3 Glow = new(0.30f, 0.72f, 0.80f);

        private const int FuseTicks = 16, BurstRadius = 130;
        private const int BurstShare = 3;                        // во сколько раз сильнее ягоды, которая её задела

        private ref float Fuse => ref Projectile.ai[0];
        private bool _bursting, _wasWet;
        private Spring1 _swing;

        public override string Texture => "SoADev/Content/Items/Weapons/BlackForest/BerryBunch";

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 22;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Ranged;
            Projectile.timeLeft = LifeTicks;
            Projectile.penetrate = -1;
            Projectile.ignoreWater = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
        }

        public override bool? CanDamage() => _bursting ? null : false;

        // Дотлевая, мигает
        private float Strength
        {
            get
            {
                if (Fuse > 0f)
                    return 1.15f + 0.5f * (1f - Fuse / FuseTicks);
                float breath = 0.95f + 0.05f * MathF.Sin(Projectile.timeLeft * 0.05f + Projectile.identity);
                if (Projectile.timeLeft > FadeTicks)
                    return breath;
                float left = Projectile.timeLeft / (float)FadeTicks;
                return MathF.Sqrt(left) * (0.75f + 0.25f * MathF.Sin(Projectile.timeLeft * 0.6f));
            }
        }

        // Задела ягода из рогатки. Зовёт её владелец
        internal bool Prime(int berryDamage)
        {
            if (Fuse > 0f)
                return false;
            Fuse = FuseTicks;
            Projectile.damage = berryDamage * BurstShare;
            Projectile.knockBack = 7f;
            Projectile.netUpdate = true;
            return true;
        }

        public override void AI()
        {
            bool wet = BerryJuice.Wet(Projectile.Center);
            if (wet)
            {
                Projectile.velocity *= WaterDrag;
                Projectile.velocity.Y += MathF.Sin(Projectile.timeLeft * BobSpeed) * BobPull;
            }
            else
            {
                Projectile.velocity.Y = Math.Min(Projectile.velocity.Y + Gravity, MaxFall);
            }
            if (wet && !_wasWet && Projectile.velocity.Length() > 2f)
                Plunge();
            _wasWet = wet;

            // Маятник: ход отклоняет, вода раскачивает
            float lean = MathHelper.Clamp(Projectile.velocity.X * 0.13f, -1f, 1f) + (wet ? 0.1f * MathF.Sin(Projectile.timeLeft * 0.041f + Projectile.identity) : 0f);
            _swing.Step(lean, 0.035f, 0.07f);
            Projectile.rotation = _swing.Value;
            Lighting.AddLight(Projectile.Center, Glow * Strength);

            if (Fuse > 0f && --Fuse <= 0f)
                Burst();
            else if (!Main.dedServ)
                Shed();
        }

        private void Plunge()
        {
            if (Main.dedServ)
                return;
            for (int i = 0; i < 10; i++)
                SoAParticles.SpawnBubble(Projectile.Center + Main.rand.NextVector2Circular(8f, 8f), Projectile.velocity * 0.25f + Main.rand.NextVector2Circular(1.4f, 1.4f),
                    Main.rand.NextFloat(3f, 6f), BerryJuice.Pale, 50);
        }

        // Живая: всплывают искры, вспыхивают блики, под конец капает сок
        private void Shed()
        {
            if (Main.rand.NextBool(16))
                SoAParticles.SpawnDroplet(BerryPoint(), new Vector2(Main.rand.NextFloatDirection() * 0.25f, -Main.rand.NextFloat(0.2f, 0.6f)),
                    Main.rand.NextBool(3) ? BerryJuice.Pale : BerryJuice.Body, 2f, Main.rand.Next(50, 90), -0.002f, 0.985f);
            if (Main.rand.NextBool(70))
            {
                Vector2 on = BerryPoint() - Projectile.Center;
                SoAParticles.SpawnGlint(Projectile.Center + on, BerryJuice.Pale, Main.rand.NextFloat(8f, 12f), 14, () => Projectile.Center + on);
            }
            if (Projectile.timeLeft < FadeTicks && Main.rand.NextBool(9))
                BerryJuice.Drop(BerryPoint(), new Vector2(0f, 0.4f), 2f, 40);
        }

        private Vector2 BerryPoint() => Projectile.Center + (new Vector2(0f, 8f) + Main.rand.NextVector2Circular(12f, 11f)).RotatedBy(Projectile.rotation);

        private void Burst()
        {
            Vector2 at = Projectile.Center;
            _bursting = true;
            Projectile.Resize(BurstRadius * 2, BurstRadius * 2);
            Projectile.Damage();
            if (!Main.dedServ)
            {
                BerryJuice.PopSound(at, 0.1f, 0.9f);
                SoundEngine.PlaySound(SoundID.Item85 with { Pitch = -0.3f, Volume = 0.8f }, at);
                BerryJuice.Pop(at, BurstRadius, 2.4f);
                SoAImpactFx.Arc(at, BurstRadius * 1.1f, BerryJuice.Body, BerryJuice.Rind, 16, delay: 4);
                ScreenShake.Punch(at, -Vector2.UnitY, 4f, 8f, 12, uniqueIdentity: "SoABerryBunch");
            }
            Projectile.Kill();
        }

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
            => modifiers.HitDirectionOverride = target.Center.X >= Projectile.Center.X ? 1 : -1;

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            if (Projectile.velocity.X != oldVelocity.X)
                Projectile.velocity.X = -oldVelocity.X * 0.4f;
            if (Projectile.velocity.Y != oldVelocity.Y)
                Projectile.velocity = new Vector2(Projectile.velocity.X * 0.8f, -oldVelocity.Y * 0.2f);
            return false;
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D bunch = TextureAssets.Projectile[Type].Value;
            Vector2 at = (Projectile.Center - Main.screenPosition).Floor();
            float strength = Strength;
            if (Fuse > 0f)
                at += Main.rand.NextVector2Circular(2f, 2f);
            var self = new Vector3(0.88f * Math.Min(strength, 1f));
            Main.EntitySpriteDraw(bunch, at, null, new Color(Vector3.Max(lightColor.ToVector3(), self)), Projectile.rotation, bunch.Size() / 2f, 1f, SpriteEffects.None);
            // Перед тем как лопнуть, наливается добела
            float hot = Fuse > 0f ? SoAEasing.QuadIn(1f - Fuse / FuseTicks) : 0f;
            for (int i = 0; i < 2 && hot > 0f; i++)
                Main.EntitySpriteDraw(bunch, at, null, SoAVfx.Additive(BerryJuice.Pale) * hot, Projectile.rotation, bunch.Size() / 2f, 1f, SpriteEffects.None);
            return false;
        }

        public override void OnKill(int timeLeft)
        {
            if (Main.dedServ || _bursting)
                return;
            BerryJuice.PopSound(Projectile.Center, 0.4f, 0.35f);
            for (int i = 0; i < 10; i++)
                BerryJuice.Drop(BerryPoint(), Main.rand.NextVector2Circular(1.4f, 1.4f), i % 4 == 0 ? 4f : 2f, 40);
        }
    }
}
