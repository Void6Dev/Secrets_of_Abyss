using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.Utilities;
using SoADev.Common.Graphics;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Content.Projectiles
{
    // Разряд медузы-тени: поле телеграфа не гаснет, а на полторы секунды становится
    // настоящим — краснеет, трещит и бьёт всех внутри (с обычной неуязвимостью после удара).
    // Висит на медузе (ai0) и схлопывается, если её убить или оглушить: это и есть способ его прервать.
    // За камнем поле не достаёт
    public class ShadowJellyDischarge : ModProjectile
    {
        // Своего спрайта нет — всё рисуется в PreDraw
        public override string Texture => "SoADev/Content/NPCs/Enemies/ShadowJelly";

        private static int Lifetime => ShadowJelly.DischargeTicks;
        private const int BurstTicks = 16;       // вспышка и молнии в момент включения
        private const int FadeTicks = 12;        // в конце поле гаснет, а не обрывается
        private const int StateSyncGraceTicks = 10;
        private const int ArcCount = 7;
        private const int ArcSegments = 5;
        private const float ArcJitter = 14f;

        private static readonly Color FlashColor = new(150, 90, 255);
        private static readonly Color ArcColor = new(200, 185, 255);
        // Цвет телеграфа, сдвинутый к красному: та же зона, но теперь она опасна
        private static readonly Color ActiveColor = new(235, 120, 170);

        private static float Radius => ShadowJelly.DischargeRadius;

        private int Age => Lifetime - Projectile.timeLeft;

        private float Fade => Math.Min(1f, Projectile.timeLeft / (float)FadeTicks);

        public override void SetDefaults()
        {
            Projectile.width = (int)(Radius * 2f);
            Projectile.height = (int)(Radius * 2f);
            Projectile.hostile = true;
            Projectile.friendly = false;
            Projectile.tileCollide = false;
            Projectile.penetrate = -1;
            Projectile.timeLeft = Lifetime;
        }

        // Последние тики поле уже гаснет — не бьём, чтобы удар не пришёл от «пустого» круга
        public override bool CanHitPlayer(Player target) => Projectile.timeLeft > FadeTicks / 2;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            Vector2 closest = Vector2.Clamp(Projectile.Center, targetHitbox.TopLeft(), targetHitbox.BottomRight());
            return Vector2.Distance(Projectile.Center, closest) <= Radius
                && Collision.CanHitLine(Projectile.Center - new Vector2(4f), 8, 8, targetHitbox.TopLeft(), targetHitbox.Width, targetHitbox.Height);
        }

        public override void OnHitPlayer(Player target, Player.HurtInfo info)
        {
            target.AddBuff(BuffID.Electrified, 90);
        }

        public override void AI()
        {
            // Держимся на медузе; её нет или она вышла из разряда (оглушили) — поле схлопывается.
            // Первые тики стейт не проверяем: на клиенте снаряд может прийти раньше стейта медузы
            NPC jelly = Main.npc[(int)Projectile.ai[0]];
            if (!jelly.active || jelly.ModNPC is not ShadowJelly shadowJelly
                || Age > StateSyncGraceTicks && !shadowJelly.Discharging)
            {
                // Прервали — поле сразу безвредно (CanHitPlayer) и быстро гаснет, а не пропадает в один кадр
                Projectile.timeLeft = Math.Min(Projectile.timeLeft, FadeTicks / 2);
                return;
            }
            Projectile.Center = jelly.Center;

            float flash = Age < BurstTicks ? 1.6f * (1f - Age / (float)BurstTicks) : 0f;
            Lighting.AddLight(Projectile.Center, ActiveColor.ToVector3() * ((0.5f + flash) * Fade));

            if (Main.netMode == NetmodeID.Server)
                return;

            if (Projectile.localAI[0] == 0f)
            {
                Projectile.localAI[0] = 1f;
                for (int i = 0; i < 36; i++)
                {
                    Vector2 direction = (MathHelper.TwoPi * i / 36f).ToRotationVector2();
                    Dust ring = Dust.NewDustPerfect(Projectile.Center + direction * 10f,
                        i % 3 == 0 ? DustID.Electric : DustID.PurpleTorch, direction * Main.rand.NextFloat(5f, 8f));
                    ring.noGravity = true;
                    ring.scale = i % 3 == 0 ? 0.7f : 1.3f;
                }
            }

            // Пока поле стоит — искры по нему
            if (Main.rand.NextBool(3))
            {
                Vector2 at = Projectile.Center + Main.rand.NextVector2Circular(Radius * 0.9f, Radius * 0.9f);
                Dust spark = Dust.NewDustPerfect(at, DustID.Electric, Main.rand.NextVector2Circular(1.5f, 1.5f));
                spark.noGravity = true;
                spark.scale = 0.6f;
            }
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D soft = SoAVfx.SoftGlow;
            Vector2 at = Projectile.Center - Main.screenPosition;

            // Само поле — тот же шейдер, что и телеграф медузы, в активном режиме
            SoAVfx.BeginAlphaImmediate(Main.spriteBatch);
            SoAVfx.DrawElectricField(Main.spriteBatch, Projectile.Center, Radius * 2f, 1f, ActiveColor, Fade, active: true);
            SoAVfx.EndAdditive(Main.spriteBatch);

            // Красноватое свечение по всему полю, пока оно бьёт
            Main.EntitySpriteDraw(soft, at, null, SoAVfx.Additive(ActiveColor * (0.18f * Fade)), 0f, soft.Size() / 2f,
                Radius * 2.2f / soft.Width, SpriteEffects.None, 0);

            // Момент включения: вспышка и молнии от центра к краю
            if (Age < BurstTicks)
            {
                float burst = 1f - Age / (float)BurstTicks;
                float grow = Age / (float)BurstTicks;
                float flash = Radius * 2f * MathHelper.Lerp(0.5f, 1.15f, (float)Math.Sqrt(grow));
                Main.EntitySpriteDraw(soft, at, null, SoAVfx.Additive(FlashColor * (0.55f * burst)), 0f, soft.Size() / 2f,
                    flash / soft.Width, SpriteEffects.None, 0);
                DrawArcs(Radius * MathHelper.Lerp(0.6f, 1f, Math.Min(1f, grow * 3f)), SoAVfx.Additive(ArcColor * burst), ArcCount);
            }
            // Дальше — редкие одиночные молнии, излом меняется каждые 3 тика
            else if (Projectile.timeLeft / 3 % 3 == 0)
            {
                DrawArcs(Radius * 0.95f, SoAVfx.Additive(Color.Lerp(ArcColor, ActiveColor, 0.5f) * (0.8f * Fade)), 2);
            }

            return false;
        }

        // Молнии: ломаные от центра к краю. Излом от тика — разряд трещит, а не плывёт
        private void DrawArcs(float reach, Color color, int count)
        {
            var rand = new UnifiedRandom(Projectile.identity * 31 + Projectile.timeLeft / 3);
            for (int i = 0; i < count; i++)
            {
                float angle = MathHelper.TwoPi * (i + rand.NextFloat(0.8f)) / count;
                Vector2 direction = angle.ToRotationVector2();
                Vector2 normal = direction.RotatedBy(MathHelper.PiOver2);
                Vector2 previous = Projectile.Center;
                for (int s = 1; s <= ArcSegments; s++)
                {
                    float along = reach * s / ArcSegments;
                    float jitter = s == ArcSegments ? 0f : rand.NextFloat(-ArcJitter, ArcJitter);
                    Vector2 point = Projectile.Center + direction * along + normal * jitter;
                    Vector2 segment = point - previous;
                    SoAVfx.DrawTintedQuad(null, (previous + point) / 2f, new Vector2(segment.Length() + 4f, 4f),
                        segment.ToRotation(), color);
                    previous = point;
                }
            }
        }
    }
}
