using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;

namespace SoADev.Content.Projectiles
{
    // Волна за игроком во время приливного рывка и пике (RoyalRegaliaPlayer).
    // Только визуал: урона нет. Путь не синхронизируется — каждый клиент сам пишет,
    // где был хозяин, поэтому волну видят все, а не только тот, кто рвётся.
    // Путь ломаный (рывок к точке над курсором, затем пике вниз): копим его вершины, и вся
    // волна рисуется одним квадом (TideSpear.fx, DashPass). Встал — она рвётся на куски и
    // опадает от старта к концу. До пике копьё ещё не брошено, поэтому в руке его рисует след.
    public class RoyalRegaliaDashTrail : ModProjectile
    {
        // Быстрее этого (px/тик) игрок считается «в рывке» и волна растёт
        private const float MovingThreshold = 6f;

        // Рывок начинается не мгновенно: первые тики живём, даже если хозяин ещё стоит
        private const int StartupTicks = 4;
        private const int MaxLifeTicks = 140;
        private const int CoolTicks = 34;
        private const int IdleTicksToStop = 4;

        // Поворот пути круче этого — новая вершина
        private const float BendAngle = 0.45f;
        private const float HalfWidth = 18f;
        private const float LightStep = 40f;

        // Копьё в руке во время рывка: насколько середина древка вынесена вперёд от героя
        private const float SpearReach = 22f;
        private const float SpearScale = 1.2f;

        private readonly Vector2[] points = new Vector2[TideSpearFx.DashPoints];
        private int count;      // вершин в пути, 0 — ещё не двинулся
        private Vector2 turnedDirection;
        private Vector2 lastOwnerCenter;
        private int age;
        private int stoppedAt = -1;
        private int idleTicks;

        public override string Texture => "SoADev/Content/Projectiles/RoyalRegalia/RoyalRegaliaProjectile";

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
            Projectile.hide = true; // рисуется из DrawBehind
        }

        // Под остальными снарядами: копьё в пике ложится поверх волны, какой бы слот ему ни достался
        public override void DrawBehind(int index, List<int> behindNPCsAndTiles, List<int> behindNPCs,
            List<int> behindProjectiles, List<int> overPlayers, List<int> overWiresUI)
            => behindProjectiles.Add(index);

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

            // Между рывком и пике игрок на тик-другой почти замирает: волна остывает, только
            // если стоит несколько тиков подряд
            if (stoppedAt < 0 && (moving || age <= StartupTicks))
            {
                idleTicks = 0;
                Extend(lastOwnerCenter, center);
                EmitSpray(owner, center - lastOwnerCenter);
                if (moving)
                    turnedDirection = (center - lastOwnerCenter).SafeNormalize(Vector2.UnitX);
                if (HoldingSpear(owner))
                    RoyalRegaliaPlayer.ReachAlong(owner, DashDirection);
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

        // Куда смотрит копьё: по фактическому движению, до первого шага — куда рвёмся
        private Vector2 DashDirection => turnedDirection != Vector2.Zero
            ? turnedDirection
            : Projectile.velocity.SafeNormalize(Vector2.UnitX);

        // Копьё ещё у героя: рывок идёт, а бросок пике не случился
        private static bool HoldingSpear(Player owner) => RoyalRegaliaThrown.FindOwned(owner) == null;

        // Тянем последний отрезок или ставим новую вершину, если путь круто повернул
        private void Extend(Vector2 from, Vector2 to)
        {
            if ((to - from).LengthSquared() < 1f)
                return;
            if (count == 0)
            {
                points[0] = from;
                points[1] = to;
                count = 2;
                return;
            }

            Vector2 lastDir = points[count - 1] - points[count - 2];
            float bend = Math.Abs(MathHelper.WrapAngle((to - from).ToRotation() - lastDir.ToRotation()));
            if (bend > BendAngle && lastDir.LengthSquared() > 64f && count < points.Length)
                points[count++] = to;
            else
                points[count - 1] = to;
        }

        // Брызги с кромок волны, пока игрок несётся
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

        // Волна светит; опадая, роняет капли
        private void EmitWhileCooling()
        {
            float life = 1f - Cool;
            for (int s = 1; s < count; s++)
            {
                Vector2 start = points[s - 1];
                Vector2 end = points[s];
                float length = Vector2.Distance(start, end);
                for (float along = LightStep * 0.5f; along < length; along += LightStep)
                {
                    Vector2 at = Vector2.Lerp(start, end, along / length);
                    Lighting.AddLight(at, TideSpearFx.Crest.ToVector3() * (0.35f * life));
                    if (!Main.dedServ && stoppedAt >= 0 && Main.rand.NextBool(6) && life > 0.15f)
                    {
                        SoAParticles.SpawnDroplet(at + Main.rand.NextVector2Circular(HalfWidth, HalfWidth * 0.6f),
                            new Vector2(Main.rand.NextFloatDirection() * 0.8f, Main.rand.NextFloat(0.5f, 2f)),
                            TideSpearFx.SprayColor(), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(24, 40));
                    }
                }
            }
        }

        // Волна — под персонажем и под копьём
        public override bool PreDraw(ref Color lightColor)
        {
            Player owner = Main.player[Projectile.owner];
            float seed = Projectile.identity * 0.6180339f % 1f;
            if (count > 0)
            {
                SpriteBatch sb = Main.spriteBatch;
                SoAVfx.BeginPixelImmediate(sb);
                TideSpearFx.DrawDash(points, count, Cool, HalfWidth, seed);
                SoAVfx.EndPixelBatch(sb);
            }

            if (stoppedAt < 0 && HoldingSpear(owner))
                DrawSpearInHand(owner, lightColor, seed);
            return false;
        }

        // Копьё вперёд по ходу рывка, с буром на наконечнике
        private void DrawSpearInHand(Player owner, Color light, float seed)
        {
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            Vector2 direction = DashDirection;
            Vector2 center = owner.MountedCenter + direction * SpearReach + new Vector2(0f, owner.gfxOffY);
            Vector2 tip = center + direction * (tex.Height * 0.5f * SpearScale);
            float angle = direction.ToRotation();
            float spin = age * 0.055f;

            SpriteBatch sb = Main.spriteBatch;
            SoAVfx.BeginPixelImmediate(sb);
            TideSpearFx.DrawSheath(tip, angle, 1f, spin, true, false, seed);
            SoAVfx.EndPixelBatch(sb);
            Main.EntitySpriteDraw(tex, center - Main.screenPosition, null, Color.Lerp(light, new Color(200, 235, 255), 0.35f),
                angle + MathHelper.PiOver2, tex.Size() / 2f, SpearScale, SpriteEffects.None, 0);
            SoAVfx.BeginPixelImmediate(sb);
            TideSpearFx.DrawSheath(tip, angle, 1f, spin, true, true, seed);
            SoAVfx.EndPixelBatch(sb);
        }
    }
}
