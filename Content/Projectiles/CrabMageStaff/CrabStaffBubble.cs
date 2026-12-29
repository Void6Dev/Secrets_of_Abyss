using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.Projectiles
{
    // Пузырь посоха краба-мага: тот же пузырь, что у мага из свиты, только меньше и свой.
    // Летит веером, первые HomingTicks тиков подтягивается к ближайшему врагу,
    // лопается о врага, о тайл или в конце жизни. Попадание промачивает цель.
    // Из сферы навершия выдувается маленьким и за InflateTicks надувается с лёгким перехлёстом;
    // лопнув о врага, плещет по ходу полёта (CrabStaffFx.HitSplash).
    // ai[0]: 0 — летит, ModePopping — лопается (ставит владелец при попадании, остальным приходит по сети)
    public class CrabStaffBubble : ModProjectile
    {
        public override string Texture => "SoADev/Content/Projectiles/KingCrab/KingCrabBubble";

        private const float ModePopping = 1f;
        private const float VisualWidth = 11f;   // пузырь короля — 18
        private const int Lifetime = 71;         // летит ~57 тиков, остальное — лопание
        private const int PopTicks = 14;         // длительность разлёта (шейдер BubblePop)
        private const int HomingTicks = 50;
        private const float HomingRange = 360f;
        private const float HomingStrength = 0.075f;
        private const float Drag = 0.988f;
        private const float MinSpeed = 3f;
        private const float PopFxScale = 0.6f;
        private const int InflateTicks = 7;
        private const float InflateFrom = 0.35f;

        private ref float PopTimer => ref Projectile.localAI[0];
        private bool Popping => PopTimer > 0f;
        private int Age => Lifetime - Projectile.timeLeft;

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailingMode[Type] = 2;
            ProjectileID.Sets.TrailCacheLength[Type] = 10;
        }

        public override void SetDefaults()
        {
            Projectile.width = 20;
            Projectile.height = 20;
            Projectile.friendly = true;
            Projectile.hostile = false;
            Projectile.DamageType = DamageClass.Magic;
            Projectile.tileCollide = true;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;            // гибель снаряда — по лопанию, а не по счётчику
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
            Projectile.timeLeft = Lifetime;
        }

        public override void AI()
        {
            if (Popping)
            {
                PopTimer++;
                Projectile.velocity *= 0.85f;
                if (PopTimer > PopTicks)
                    Projectile.Kill();
                return;
            }

            // Лопаемся заранее, чтобы успеть проиграть разлёт до конца жизни
            if (Projectile.ai[0] == ModePopping || Projectile.timeLeft <= PopTicks)
            {
                StartPop();
                return;
            }

            if (Age < HomingTicks)
            {
                NPC target = SoACombat.FindClosestNPC(Projectile.Center, HomingRange, requireLineOfSight: true);
                if (target != null)
                {
                    Vector2 desired = (target.Center - Projectile.Center).SafeNormalize(Vector2.UnitX) * Projectile.velocity.Length();
                    Projectile.velocity = Vector2.Lerp(Projectile.velocity, desired, HomingStrength);
                }
            }

            if (Projectile.velocity.Length() > MinSpeed)
                Projectile.velocity *= Drag;

            Projectile.rotation += 0.05f * (Projectile.velocity.X < 0f ? -1f : 1f);
            Lighting.AddLight(Projectile.Center, 0.07f, 0.18f, 0.3f);

            if (!Main.dedServ && Main.rand.NextBool(14))
            {
                Dust d = Dust.NewDustDirect(Projectile.position, Projectile.width, Projectile.height, DustID.Water);
                d.noGravity = true;
                d.velocity *= 0.3f;
                d.scale = 0.8f;
            }
        }

        public override bool? CanDamage() => Popping ? false : null;

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers) => SoACombat.ApplySoakBonus(target, ref modifiers);

        // OnHitNPC зовётся у владельца: он и решает, что пузырь лопнул, остальным уходит ai[0]
        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            SoACombat.Soak(target);
            Projectile.ai[0] = ModePopping;
            Projectile.netUpdate = true;
            StartPop();
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            StartPop();
            return false;
        }

        private void StartPop()
        {
            if (Popping)
                return;
            PopTimer = 1f;
            // Лопнул о врага (ai[0] ставит владелец, остальным приходит по сети): всплеск по ходу
            if (Projectile.ai[0] == ModePopping)
                CrabStaffFx.HitSplash(Projectile.Center, Projectile.velocity.SafeNormalize(Vector2.UnitX), 24f, false);
            Projectile.velocity *= 0.2f;
            SoundEngine.PlaySound(CrabSounds.BubblePop with { Volume = 0.3f, Pitch = 0.3f }, Projectile.Center);
            KingCrabBubble.PopFx(Projectile.Center, PopFxScale);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            float seed = Projectile.identity * 0.613f;
            if (Popping)
            {
                KingCrabBubble.DrawPop(Projectile.Center, PopTimer / PopTicks, seed, VisualWidth);
                return false;
            }

            float inflate = Age >= InflateTicks ? 1f : SoAEasing.BackOut(Age / (float)InflateTicks);
            float width = VisualWidth * MathHelper.Lerp(InflateFrom, 1f, inflate);
            KingCrabBubble.DrawUnderlay(Projectile.Center, width);
            SoAVfx.BeginAdditive(Main.spriteBatch);
            KingCrabBubble.DrawTrail(Projectile, 4f);
            SoAVfx.EndAdditive(Main.spriteBatch);
            KingCrabBubble.DrawShell(Projectile.Center, seed, width);
            return false;
        }
    }
}
