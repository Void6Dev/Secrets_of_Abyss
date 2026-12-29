using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Projectiles
{
    // Звуковая волна Поющей раковины: невидимый урон под нарисованными серпами (CrabPaladinConchFx.Blast).
    // Стоит у раструба, фронт растёт по той же кривой, что серп в шейдере (CrabImpact.fx, HornPS),
    // и бьёт всех в конусе, до кого дошёл. Волна не разовый удар: кого накрыло — того бьёт серией
    // (ЛКМ — 6 тиков, ПКМ — 12), отбрасывает только первый. Сквозь стены не проходит.
    //   ai[0] — угол оси, ai[1] — дальность фронта (px), ai[2] — полуширина конуса (рад)
    public class ConchSoundWave : ModProjectile
    {
        public override string Texture => "SoADev/Assets/Textures/Vfx/SoftGlow";

        private float AxisAngle => Projectile.ai[0];
        private float Reach => Projectile.ai[1];
        private float Spread => Projectile.ai[2];

        // Большая волна (ПКМ) идёт дольше; кривая роста одна
        public const float BigReach = 300f;
        private bool Big => Reach >= BigReach;
        private int Growth => Big ? 34 : 22;

        // Серия ударов по каждому накрытому: столько раз, раз в HitEvery тиков
        public const int SongHits = 6;
        public const int RoarHits = 12;
        private const int HitEvery = 4;
        private int MaxHits => Big ? RoarHits : SongHits;
        // Волна живёт, пока фронт растёт, и ещё столько, чтобы дальний враг успел получить всю серию
        private int Life => Growth + MaxHits * HitEvery + 2;

        private byte[] _hits;

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 16;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Magic;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.hide = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = HitEvery;
            Projectile.timeLeft = 60;
        }

        public override void AI()
        {
            if (Projectile.localAI[0] == 0f)
                Projectile.timeLeft = Life;
            Projectile.localAI[0]++;
            Projectile.velocity = Vector2.Zero;
        }

        // Радиус фронта сейчас: как у серпа — быстрый выход и торможение, гаснет к 0.72 жизни
        private float FrontRadius()
        {
            float t = Math.Min(1f, Projectile.localAI[0] / Growth);
            float grow = 1f - MathF.Pow(1f - t, 2.2f);
            return Reach * (0.08f + 0.92f * grow) + 10f;
        }

        public override bool PreDraw(ref Color lightColor) => false;

        public override bool? CanHitNPC(NPC target)
        {
            _hits ??= new byte[Main.maxNPCs];
            return _hits[target.whoAmI] >= MaxHits ? false : null;
        }

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            Vector2 center = Projectile.Center;
            Vector2 nearest = Vector2.Clamp(center, targetHitbox.TopLeft(), targetHitbox.BottomRight());
            float dist = Vector2.Distance(center, nearest);
            if (dist > FrontRadius())
                return false;

            // В конусе: угол до центра цели с поправкой на её размер (крупных задевает краем)
            Vector2 to = targetHitbox.Center.ToVector2() - center;
            float len = Math.Max(to.Length(), 1f);
            float off = MathF.Abs(MathHelper.WrapAngle(to.ToRotation() - AxisAngle));
            float allowance = MathF.Atan2(Math.Max(targetHitbox.Width, targetHitbox.Height) * 0.5f, len);
            if (dist > 24f && off > Spread + allowance)
                return false;

            return Collision.CanHitLine(center, 1, 1, targetHitbox.Center.ToVector2(), 1, 1);
        }

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            // Отбрасывает вдоль волны, а не от точки появления
            modifiers.HitDirectionOverride = MathF.Cos(AxisAngle) >= 0f ? 1 : -1;
            // Отбрасывает первый удар серии, дальше волна только бьёт
            if (_hits != null && _hits[target.whoAmI] > 0)
                modifiers.Knockback *= 0f;
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            _hits ??= new byte[Main.maxNPCs];
            bool first = _hits[target.whoAmI]++ == 0;
            if (Main.dedServ)
                return;
            // Попадание — ванильные брызги и пузыри по ходу волны
            Vector2 axis = AxisAngle.ToRotationVector2();
            bool big = Big;
            int count = first ? (big ? 12 : 7) : (big ? 3 : 2);
            for (int i = 0; i < count; i++)
            {
                Dust d = Dust.NewDustDirect(target.position, target.width, target.height,
                    i % 3 == 0 ? DustID.BubbleBurst_White : DustID.Water);
                d.velocity = axis.RotatedByRandom(0.6f) * Main.rand.NextFloat(2f, big ? 7f : 4.5f);
                d.noGravity = i % 3 == 0;
                d.scale = Main.rand.NextFloat(1f, 1.4f);
            }
        }
    }
}
