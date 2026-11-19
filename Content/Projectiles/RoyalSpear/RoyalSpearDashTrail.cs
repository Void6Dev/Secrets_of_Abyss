using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;

namespace SoA.Content.Projectiles
{
    // Водяной рукав за игроком во время приливного рывка и пике (RoyalSpearPlayer).
    // Только визуал: урона нет. Путь не синхронизируется — каждый клиент сам пишет,
    // где был хозяин, поэтому рукав видят все, а не только тот, кто рвётся.
    // Путь ломаный (рывок к точке над курсором, затем пике вниз), поэтому он режется на
    // прямые отрезки, и каждый рисуется своим квадом (TideSpear.fx, DashPass). Встал —
    // рукав опадает от старта к концу и уходит пузырями.
    public class RoyalSpearDashTrail : ModProjectile
    {
        // Быстрее этого (px/тик) игрок считается «в рывке» и рукав растёт
        private const float MovingThreshold = 6f;

        // Рывок начинается не мгновенно: первые тики живём, даже если хозяин ещё стоит
        private const int StartupTicks = 4;
        private const int MaxLifeTicks = 140;
        private const int CoolTicks = 44;
        private const int IdleTicksToStop = 4;

        // Поворот пути круче этого — новый отрезок
        private const float BendAngle = 0.45f;
        private const int MaxSegments = 4;
        private const float HalfWidth = 13f;
        private const float BubbleStep = 30f;

        private struct Segment
        {
            public Vector2 Start;
            public Vector2 End;
        }

        private readonly Segment[] segments = new Segment[MaxSegments];
        private int count;
        private Vector2 lastOwnerCenter;
        private int age;
        private int stoppedAt = -1;
        private int idleTicks;

        public override string Texture => "SoA/Content/Projectiles/RoyalSpear/RoyalSpearProjectile";

        public override void SetDefaults()
        {
            Projectile.width = 2;
            Projectile.height = 2;
            Projectile.aiStyle = -1;
            Projectile.friendly = false;
            Projectile.hostile = false;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.timeLeft = MaxLifeTicks;
        }

        private float Cool => stoppedAt < 0 ? 0f : MathHelper.Clamp((age - stoppedAt) / (float)CoolTicks, 0f, 1f);

        public override void AI()
        {
            Player owner = Main.player[Projectile.owner];
            if (!owner.active || owner.dead)
            {
                Projectile.Kill();
                return;
            }

            Vector2 center = owner.MountedCenter;
            if (age == 0)
                lastOwnerCenter = center;
            bool moving = Vector2.Distance(center, lastOwnerCenter) > MovingThreshold;
            age++;

            // Между рывком и пике игрок на тик-другой почти замирает: рукав остывает, только
            // если стоит несколько тиков подряд
            if (stoppedAt < 0 && (moving || age <= StartupTicks))
            {
                idleTicks = 0;
                Extend(lastOwnerCenter, center);
                EmitSpray(owner, center - lastOwnerCenter);
            }
            else if (stoppedAt < 0 && ++idleTicks >= IdleTicksToStop)
            {
                stoppedAt = age;
            }
            lastOwnerCenter = center;

            if (Cool >= 1f)
            {
                Projectile.Kill();
                return;
            }

            Projectile.Center = center;
            EmitWhileCooling();
        }

        // Тянем последний отрезок или начинаем новый, если путь круто повернул
        private void Extend(Vector2 from, Vector2 to)
        {
            if ((to - from).LengthSquared() < 1f)
                return;
            if (count == 0)
            {
                segments[count++] = new Segment { Start = from, End = to };
                return;
            }

            ref Segment last = ref segments[count - 1];
            Vector2 lastDir = last.End - last.Start;
            float bend = Math.Abs(MathHelper.WrapAngle((to - from).ToRotation() - lastDir.ToRotation()));
            if (bend > BendAngle && lastDir.LengthSquared() > 64f && count < MaxSegments)
                segments[count++] = new Segment { Start = last.End, End = to };
            else
                last.End = to;
        }

        // Брызги с кромок рукава, пока игрок несётся
        private void EmitSpray(Player owner, Vector2 step)
        {
            if (Main.dedServ)
                return;
            Vector2 dir = step.SafeNormalize(Vector2.UnitX);
            Vector2 side = dir.RotatedBy(MathHelper.PiOver2);
            for (int i = 0; i < 3; i++)
            {
                float sign = Main.rand.NextBool() ? 1f : -1f;
                Vector2 at = owner.MountedCenter - step * Main.rand.NextFloat() + side * sign * HalfWidth;
                SoAParticles.SpawnDroplet(at, side * sign * Main.rand.NextFloat(1f, 3f) - dir * Main.rand.NextFloat(1f, 3f),
                    TideSpearFx.SprayColor(), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(24, 40));
            }
            SoAParticles.SpawnStreak(owner.MountedCenter, -dir * Main.rand.NextFloat(3f, 6f), TideSpearFx.Crest, 2f,
                gravity: 0f, life: 10, lengthPerSpeed: 2.6f);
        }

        // Остывая, рукав светит и отпускает пузыри вверх
        private void EmitWhileCooling()
        {
            float life = 1f - Cool;
            for (int s = 0; s < count; s++)
            {
                Segment seg = segments[s];
                float length = Vector2.Distance(seg.Start, seg.End);
                for (float along = BubbleStep * 0.5f; along < length; along += BubbleStep)
                {
                    Vector2 at = Vector2.Lerp(seg.Start, seg.End, along / length);
                    Lighting.AddLight(at, TideSpearFx.Crest.ToVector3() * (0.35f * life));
                    if (!Main.dedServ && stoppedAt >= 0 && Main.rand.NextBool(9) && life > 0.2f)
                    {
                        SoAParticles.SpawnBubble(at + Main.rand.NextVector2Circular(HalfWidth, HalfWidth),
                            new Vector2(Main.rand.NextFloatDirection() * 0.3f, -Main.rand.NextFloat(0.6f, 1.4f)),
                            Main.rand.NextBool() ? 4f : 6f, TideSpearFx.Crest, Main.rand.Next(20, 40));
                    }
                }
            }
        }

        // Рукав рисуется в проходе снарядов — раньше игроков, поэтому ложится под персонажа.
        // Старые отрезки остывают раньше новых: рукав опадает от старта к голове
        public override bool PreDraw(ref Color lightColor)
        {
            if (count == 0)
                return false;

            SpriteBatch sb = Main.spriteBatch;
            float cool = Cool;
            float seed = Projectile.identity * 0.6180339f % 1f;
            SoAVfx.BeginPixelImmediate(sb);
            for (int s = 0; s < count; s++)
            {
                Segment seg = segments[s];
                if (Vector2.DistanceSquared(seg.Start, seg.End) < 16f)
                    continue;
                float lag = (count - 1 - s) * 0.25f;
                float segCool = MathHelper.Clamp(cool * (1f + lag) + lag * 0.15f * (stoppedAt >= 0 ? 1f : 0f), 0f, 1f);
                if (segCool >= 1f)
                    continue;
                TideSpearFx.DrawDash(seg.Start, seg.End, 1f, segCool, HalfWidth, seed + s * 0.37f);
            }
            SoAVfx.EndPixelBatch(sb);
            return false;
        }
    }
}
