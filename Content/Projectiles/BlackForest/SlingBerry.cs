using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.Projectiles
{
    // Синеглазка из рогатки (Slingshot): прилипает к тому, во что попала, светится и сочится, пока не вытечет.
    //   • Третья ягода на одном враге — спелая: все его ягоды вздуваются и лопаются одна за другой, доставая и соседей.
    //   • Попала в гроздь (BerryBunchLight) — лопается вся гроздь.
    // Прилипшая — тоже чужой свет (ForestLights): Горгону сворачивает, мотыльков уводит на врага
    public class SlingBerry : ModProjectile
    {
        private const int FlyTicks = 240, StickTicks = 360, FadeTicks = 60, ShownTrail = 9;
        private const float Gravity = 0.09f, WaterGravity = 0.03f;

        private const int BerriesToBurst = 3, FuseTicks = 14, FuseGap = 5;
        private const int BurstSize = 92;
        private const float BurstShare = 0.6f;              // доля урона выстрела на каждую лопнувшую

        // 0 — летит, 1 — сидит в стене, 2 + номер врага — сидит на нём, ещё + Ripe — вот-вот лопнет
        private const int OnNpc = 2, Ripe = 1000;
        private ref float Stuck => ref Projectile.ai[0];
        private ref float Shown => ref Projectile.localAI[0];
        private ref float Fuse => ref Projectile.localAI[1];
        private bool _bursting;

        private Vector2 Offset
        {
            get => new(Projectile.ai[1], Projectile.ai[2]);
            set => (Projectile.ai[1], Projectile.ai[2]) = (value.X, value.Y);
        }

        private bool IsRipe => Stuck >= Ripe;
        private NPC Prey => (int)Stuck % Ripe >= OnNpc ? Main.npc[(int)Stuck % Ripe - OnNpc] : null;

        private static Asset<Texture2D> _ripe;

        public override string Texture => "SoADev/Content/Projectiles/BlackForest/SlingBerry";

        public override void Load() => _ripe = ModContent.Request<Texture2D>(Texture + "_Ripe");
        public override void Unload() => _ripe = null;

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailCacheLength[Type] = ShownTrail;
            ProjectileID.Sets.TrailingMode[Type] = 0;
            ProjectileID.Sets.NoLiquidDistortion[Type] = true;       // рябь воды рвала бы хвост на лоскуты
        }

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 10;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Ranged;
            Projectile.penetrate = -1;
            Projectile.timeLeft = FlyTicks;
            Projectile.ignoreWater = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
        }

        public override bool? CanDamage() => _bursting || Stuck == 0f ? null : false;

        public override void AI()
        {
            // Срок жизни по сети не ходит: прилипшей его продлевает каждый у себя
            if (Shown != Stuck)
            {
                Shown = Stuck;
                Projectile.timeLeft = StickTicks;
                Projectile.tileCollide = false;
            }
            if (Stuck == 0f)
            {
                Fly();
                return;
            }

            Projectile.velocity = Vector2.Zero;
            if (Prey is { } npc)
            {
                if (!npc.active)
                {
                    Projectile.Kill();
                    return;
                }
                Projectile.Center = npc.Center + Offset;
            }
            float strength = Math.Min(Projectile.timeLeft / (float)FadeTicks, 1f);
            Lighting.AddLight(Projectile.Center, BerryJuice.Glow * (strength * (IsRipe ? 1.6f : 0.9f + 0.15f * MathF.Sin(Projectile.timeLeft * 0.12f))));
            if (IsRipe)
                Swell();
            else if (!Main.dedServ && Main.rand.NextBool(26))
                BerryJuice.Drop(Projectile.Center, new Vector2(Main.rand.NextFloatDirection() * 0.3f, 0.5f), 2f, 40);
        }

        private void Fly()
        {
            bool wet = BerryJuice.Wet(Projectile.Center);
            Projectile.velocity.Y += wet ? WaterGravity : Gravity;
            Projectile.rotation = Projectile.velocity.ToRotation();
            Lighting.AddLight(Projectile.Center, BerryJuice.Glow * 0.8f);
            if (Projectile.owner == Main.myPlayer && HitBunch())
                return;
            if (Main.dedServ || Projectile.timeLeft > FlyTicks - 3)
                return;
            if (wet && Projectile.timeLeft % 3 == 0)
                SoAParticles.SpawnBubble(Projectile.Center, -Projectile.velocity * 0.06f, Main.rand.NextFloat(2f, 4f), BerryJuice.Pale, 36);
            else if (Projectile.timeLeft % 4 == 0)
                BerryJuice.Drop(Projectile.Center, Projectile.velocity * 0.15f + Main.rand.NextVector2Circular(0.4f, 0.4f), 2f, 24);
        }

        private bool HitBunch()
        {
            foreach (Projectile other in Main.ActiveProjectiles)
            {
                if (other.owner != Projectile.owner || other.ModProjectile is not BerryBunchLight bunch
                    || !other.Hitbox.Intersects(Projectile.Hitbox) || !bunch.Prime(Projectile.damage))
                    continue;
                Projectile.Kill();
                return true;
            }
            return false;
        }

        // Ягоды одного врага лопаются по очереди: порядок берём из номера, он у всех клиентов один
        private void Swell()
        {
            if (++Fuse < FuseTicks + Projectile.identity % BerriesToBurst * FuseGap)
                return;
            Vector2 at = Projectile.Center;
            _bursting = true;
            Projectile.Resize(BurstSize, BurstSize);
            Projectile.ResetLocalNPCHitImmunity();
            Projectile.Damage();
            BerryJuice.Pop(at, BurstSize / 2f, 1f, Projectile.identity % BerriesToBurst == BerriesToBurst - 1);
            if (!Main.dedServ)
                BerryJuice.PopSound(at, 0.5f + Main.rand.NextFloat(0.2f), 0.55f);
            Projectile.Kill();
        }

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            if (!_bursting)
                return;
            modifiers.SourceDamage *= BurstShare;
            modifiers.HitDirectionOverride = target.Center.X >= Projectile.Center.X ? 1 : -1;
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (_bursting || Stuck != 0f)
                return;
            Splat();
            // Ягоды одного стрелка летят в одну точку: раскидываем, чтобы было видно каждую
            Offset = (Projectile.Center - target.Center) * 0.6f + new Vector2(Main.rand.NextFloatDirection() * target.width, Main.rand.NextFloatDirection() * target.height) * 0.22f;
            Stick(OnNpc + target.whoAmI);
            RipenOn(target);
        }

        private void RipenOn(NPC target)
        {
            int stuck = OnNpc + target.whoAmI, count = 0;
            foreach (Projectile other in Main.ActiveProjectiles)
            {
                if (other.type == Type && other.owner == Projectile.owner && (int)other.ai[0] == stuck)
                    count++;
            }
            if (count < BerriesToBurst)
                return;
            foreach (Projectile other in Main.ActiveProjectiles)
            {
                if (other.type != Type || other.owner != Projectile.owner || (int)other.ai[0] != stuck)
                    continue;
                other.ai[0] += Ripe;
                other.netUpdate = true;
            }
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            if (Stuck == 0f)
            {
                Projectile.position += oldVelocity.SafeNormalize(Vector2.Zero) * 4f;
                Projectile.velocity = oldVelocity;
                Splat();
                Stick(1);
            }
            return false;
        }

        private void Stick(int to)
        {
            Stuck = to;
            Projectile.velocity = Vector2.Zero;
            Projectile.netUpdate = true;
        }

        private void Splat()
        {
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(SoundID.NPCHit13 with { Pitch = 0.7f, PitchVariance = 0.2f, Volume = 0.4f, MaxInstances = 4 }, Projectile.Center);
            BerryJuice.Splash(Projectile.Center, Projectile.velocity, 12, 4.2f);
        }

        // Вытекла или слетела с убитого
        public override void OnKill(int timeLeft)
        {
            if (!_bursting)
                BerryJuice.Splash(Projectile.Center, -Vector2.UnitY, 5, 1.6f);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Vector2 at = Projectile.Center;
            if (Stuck == 0f)
                DrawTail(at);
            float seen = Stuck == 0f ? 1f : Math.Min(Projectile.timeLeft / (float)FadeTicks, 1f);
            Color color = Color.Lerp(lightColor, Color.White, 0.85f) * seen;
            if (IsRipe)
            {
                // Вздувается ступенями: своя, полная, добела
                int stage = Fuse < FuseTicks * 0.4f ? 0 : Fuse % 6f < 3f ? 0 : 1;
                Rectangle frame = _ripe.Value.Frame(1, 2, 0, stage);
                at += Main.rand.NextVector2Circular(1.5f, 1.5f);
                Main.EntitySpriteDraw(_ripe.Value, Snap(at), frame, Color.White, 0f, frame.Size() / 2f, 1f, SpriteEffects.None);
                return false;
            }
            Texture2D berry = TextureAssets.Projectile[Type].Value;
            Main.EntitySpriteDraw(berry, Snap(at), null, color, 0f, berry.Size() / 2f, 1f, SpriteEffects.None);
            return false;
        }

        private static Vector2 Snap(Vector2 world) => new Vector2(MathF.Floor(world.X / 2f), MathF.Floor(world.Y / 2f)) * 2f - Main.screenPosition;

        private void DrawTail(Vector2 head)
        {
            Span<Vector2> path = stackalloc Vector2[ShownTrail + 1];
            path[0] = head;
            int count = 1;
            foreach (Vector2 old in Projectile.oldPos)
            {
                if (old == Vector2.Zero || count > ShownTrail)
                    break;
                path[count++] = old + Projectile.Size / 2f;
            }
            if (count < 3)
                return;
            CellStroke.Draw(Main.spriteBatch, path[..count], along => along < 0.3f ? 3 : along < 0.65f ? 2 : 1,
                along => along < 0.22f ? BerryJuice.Pale : along < 0.5f ? BerryJuice.Body : along < 0.78f ? BerryJuice.Deep : BerryJuice.Rind);
        }
    }
}
