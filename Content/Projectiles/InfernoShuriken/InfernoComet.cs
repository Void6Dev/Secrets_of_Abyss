using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Utils;
using SoADev.Content.Buffs;

namespace SoADev.Content.Projectiles
{
    // Огненная комета: три угольки, потраченные на бросок. Летят за сюрикеном по спирали
    // (кружат вокруг точки чуть позади него), а когда рядом враг — срываются каждая в свою
    // цель, врезаются и взрываются. Сюрикен исчез, а врагов нет — гаснут.
    // Решения (сорваться, сменить цель) принимает владелец и рассылает через netUpdate.
    //   ai[0] — identity сюрикена, ai[1] — номер кометы 0..2, ai[2] — цель + 1 (0 — ещё кружит)
    public class InfernoComet : ModProjectile
    {
        public override string Texture => "SoADev/Content/Projectiles/InfernoShuriken/InfernoComet";

        public const int Count = 3;
        private const float OrbitRadius = 24f;
        private const float OrbitSpin = 0.28f;
        private const float OrbitLag = 0.8f;           // центр орбиты отстаёт от сюрикена на столько его скоростей
        private const int FirstReleaseTicks = 12;
        private const int ReleaseStagger = 8;          // кометы срываются по очереди
        private const int MaxOrbitTicks = 150;
        private const float SpotRange = 300f;
        private const float RetargetRange = 500f;
        private const float SeekStartSpeed = 10f;
        private const float SeekMaxSpeed = 22f;
        private const float SeekAccel = 0.6f;
        private const float SeekSteer = 0.16f;
        private const int TrailLength = 8;

        // Спрайт: голова смотрит вправо, хвост влево. Кадры анимации — друг под другом по FrameHeight
        // пикселей; сколько их, код считает сам по высоте листа
        private const int FrameHeight = 14;
        private const int FrameTicks = 4;

        private const float BurstMult = 0.5f;
        private const float BurstRadius = 40f;
        private const int HellFireTicks = 300;
        private static readonly Vector3 LightColor = new(1f, 0.45f, 0.1f);

        private ref float Age => ref Projectile.localAI[0];
        private int Index => (int)Projectile.ai[1];
        private int TargetIndex => (int)Projectile.ai[2] - 1;
        private bool Seeking => Projectile.ai[2] > 0f;
        private bool IsOwner => Projectile.owner == Main.myPlayer;
        private float _seekTime;

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailCacheLength[Type] = TrailLength;
            ProjectileID.Sets.TrailingMode[Type] = 2;   // и повороты: копии хвоста смотрят вдоль пути
        }

        public override void SetDefaults()
        {
            Projectile.width = 12;
            Projectile.height = 12;
            Projectile.friendly = true;
            Projectile.hostile = false;
            Projectile.DamageType = DamageClass.Ranged;
            Projectile.penetrate = 1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.timeLeft = 360;
        }

        private Projectile FindShuriken()
        {
            int identity = (int)Projectile.ai[0];
            int type = ModContent.ProjectileType<InfernoShurikenProjectile>();
            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (p.type == type && p.owner == Projectile.owner && p.identity == identity)
                    return p;
            }
            return null;
        }

        public override void AI()
        {
            Age++;
            if (Seeking)
                SeekTick();
            else
                OrbitTick();

            if (Main.dedServ)
                return;
            Lighting.AddLight(Projectile.Center, LightColor * 0.8f);
            Dust d = Dust.NewDustPerfect(Projectile.Center + Main.rand.NextVector2Circular(4f, 4f), DustID.Torch,
                -Projectile.velocity * 0.15f, 100, default, Main.rand.NextFloat(1.2f, 1.8f));
            d.noGravity = true;
        }

        private void OrbitTick()
        {
            Projectile.tileCollide = false;
            Projectile.friendly = false;
            Projectile shuriken = FindShuriken();
            if (shuriken != null)
            {
                float dir = shuriken.velocity.X < 0f ? -1f : 1f;
                float angle = Age * OrbitSpin * dir + MathHelper.TwoPi * Index / Count;
                float radius = OrbitRadius * Math.Min(Age / 10f, 1f);
                Vector2 center = shuriken.Center - shuriken.velocity * OrbitLag;
                Vector2 want = center + angle.ToRotationVector2() * radius;
                Projectile.velocity = want - Projectile.Center;
                if (Projectile.velocity.LengthSquared() > 0.01f)
                    Projectile.rotation = Projectile.velocity.ToRotation();   // хвостом назад и на орбите
            }
            else
            {
                Projectile.velocity *= 0.9f;
            }

            if (!IsOwner)
                return;

            bool ready = Age >= FirstReleaseTicks + ReleaseStagger * Index;
            NPC target = null;
            if (ready)
                target = PickTarget(SpotRange);
            if (target == null && (shuriken == null || Age >= MaxOrbitTicks))
            {
                // Сюрикен пропал или долго нет врагов — ищем шире, иначе гаснем
                target = PickTarget(RetargetRange);
                if (target == null)
                {
                    Fizzle();
                    return;
                }
            }
            if (target != null)
                Release(target);
        }

        // Ближайший враг, по возможности — не тот, в кого уже летит другая комета
        private NPC PickTarget(float range)
        {
            NPC best = null;
            float bestScore = float.MaxValue;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (!npc.CanBeChasedBy(Projectile))
                    continue;
                float distance = Vector2.Distance(npc.Center, Projectile.Center);
                if (distance > range || !Collision.CanHitLine(Projectile.Center, 1, 1, npc.position, npc.width, npc.height))
                    continue;
                float score = distance + (IsTakenBySibling(npc.whoAmI) ? 400f : 0f);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = npc;
                }
            }
            return best;
        }

        private bool IsTakenBySibling(int npc)
        {
            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (p.whoAmI != Projectile.whoAmI && p.type == Type && p.owner == Projectile.owner
                    && p.ai[0] == Projectile.ai[0] && (int)p.ai[2] - 1 == npc)
                    return true;
            }
            return false;
        }

        private void Release(NPC target)
        {
            Projectile.ai[2] = target.whoAmI + 1;
            Vector2 dir = (target.Center - Projectile.Center).SafeNormalize(Vector2.UnitX);
            Projectile.velocity = dir * SeekStartSpeed;
            Projectile.netUpdate = true;
        }

        private void SeekTick()
        {
            Projectile.friendly = true;
            Projectile.tileCollide = true;
            _seekTime++;
            if (_seekTime == 1f && !Main.dedServ)
                SoundEngine.PlaySound(SoundID.Item20 with { Volume = 0.5f, Pitch = 0.3f + 0.15f * Index }, Projectile.Center);

            int t = TargetIndex;
            NPC target = t >= 0 && t < Main.maxNPCs ? Main.npc[t] : null;
            if (target == null || !target.active || target.life <= 0 || target.friendly)
            {
                if (!IsOwner)
                    return;
                NPC next = PickTarget(RetargetRange);
                if (next == null)
                {
                    Fizzle();
                    return;
                }
                Release(next);
                target = next;
            }

            float speed = Math.Min(SeekStartSpeed + _seekTime * SeekAccel, SeekMaxSpeed);
            Vector2 want = (target.Center - Projectile.Center).SafeNormalize(Vector2.UnitX) * speed;
            Projectile.velocity = Vector2.Lerp(Projectile.velocity, want, SeekSteer);
            Projectile.rotation = Projectile.velocity.ToRotation();
        }

        private void Fizzle()
        {
            if (!Main.dedServ)
            {
                for (int i = 0; i < 4; i++)
                    Dust.NewDustPerfect(Projectile.Center, DustID.Smoke, new Vector2(Main.rand.NextFloatDirection(), -1f), 100, default, 1.2f);
            }
            Projectile.ai[2] = 0f;   // погасла, а не врезалась: OnKill не взрывает
            Projectile.Kill();
        }

        public override bool? CanHitNPC(NPC target) => Seeking ? null : false;

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            target.AddBuff(ModContent.BuffType<HellFireDebuff>(), HellFireTicks);
            InfernoEmberGlobalNPC.Mark(target, Projectile.owner, HellFireTicks);
        }

        public override bool OnTileCollide(Vector2 oldVelocity) => true;

        // Врезалась — взрыв (в цель или в стену)
        public override void OnKill(int timeLeft)
        {
            if (!Seeking)
                return;
            if (!Main.dedServ)
                SoundEngine.PlaySound(SoundID.Item14 with { Volume = 0.5f, Pitch = 0.3f }, Projectile.Center);
            if (IsOwner)
            {
                Projectile.NewProjectile(Projectile.GetSource_FromThis(), Projectile.Center, Vector2.Zero,
                    ModContent.ProjectileType<InfernoShurikenBurst>(), (int)(Projectile.damage * BurstMult), 2f,
                    Projectile.owner, BurstRadius, 0.1f);
            }
        }

        public override void SendExtraAI(BinaryWriter writer) => writer.Write((short)Age);
        public override void ReceiveExtraAI(BinaryReader reader) => Age = reader.ReadInt16();

        // Светится сам; хвост — копии по прошлым положениям
        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            int frames = Math.Max(1, tex.Height / FrameHeight);
            int frameHeight = tex.Height / frames;
            int frame = ((int)(Age / FrameTicks) + Index) % frames;   // кометы не мигают в такт
            Rectangle source = new(0, frame * frameHeight, tex.Width, frameHeight);
            Vector2 origin = new(tex.Width / 2f, frameHeight / 2f);
            for (int i = TrailLength - 1; i >= 1; i--)
            {
                if (Projectile.oldPos[i] == Vector2.Zero)
                    continue;
                float fade = (TrailLength - i) / (float)TrailLength;
                Main.EntitySpriteDraw(tex, Projectile.oldPos[i] + Projectile.Size / 2f - Main.screenPosition, source,
                    Color.White * (0.55f * fade), Projectile.oldRot[i], origin, 1f, SpriteEffects.None, 0);
            }
            Main.EntitySpriteDraw(tex, Projectile.Center - Main.screenPosition, source, Color.White, Projectile.rotation,
                origin, 1f, SpriteEffects.None, 0);
            return false;
        }
    }
}
