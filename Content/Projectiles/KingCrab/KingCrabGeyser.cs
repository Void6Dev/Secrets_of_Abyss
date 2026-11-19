using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Content.NPCs.Bosses.KingCrab;

namespace SoA.Content.Projectiles
{
    // СТОЛБ ВОДЫ МАГА: одна настоящая колонна с хитбоксом по видимой воде, а не поток пузырей.
    //   1. Предупреждение (ai[0] тиков): лужица кипит на грунте, зона показывает всю высоту.
    //   2. Подъём и удар: вода бьёт вверх за RiseTicks, пенный гребень, брызги у основания.
    //   3. Спад: столб оседает сверху вниз, урона уже нет, вода стекает лужей.
    // ai[0] — предупреждение, ai[1] — сколько тиков столб стоит (с подъёмом и спадом).
    public class KingCrabGeyser : ModProjectile
    {
        public const int HitWidth = 52;
        public const int HitHeight = 380;
        private const int RiseTicks = 10;
        private const int FallTicks = 16;
        private static readonly Color Water = new(120, 200, 255);

        public override string Texture => "SoA/Content/Projectiles/KingCrab/KingCrabBubble";

        private int WarnTicks => Math.Max(1, (int)Projectile.ai[0]);
        private int ColumnTicks => Math.Max(RiseTicks + FallTicks, (int)Projectile.ai[1]);
        private int Age => (int)Projectile.localAI[0];
        protected int ColumnAge => Age - WarnTicks;
        private Vector2 Ground => Projectile.Bottom;

        // Столб из посоха краба-мага (CrabStaffGeyser) наследует всё, кроме угрозы игроку:
        // ему не нужна зона опасности и такая сильная тряска
        protected virtual bool ShowWarnZone => true;
        protected virtual float EruptShake => 3f;
        protected virtual float WidthScale => 1f;   // столб посоха шире от заряда

        public override void SetDefaults()
        {
            Projectile.width = HitWidth;
            Projectile.height = HitHeight;
            Projectile.hostile = true;
            Projectile.friendly = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = 900;
        }

        public override void AI()
        {
            Projectile.velocity = Vector2.Zero;
            Projectile.localAI[0]++;
            if (ColumnAge >= ColumnTicks)
            {
                Projectile.Kill();
                return;
            }

            if (ColumnAge < 0)
            {
                if (!Main.dedServ)
                    WarnFx(Age / (float)WarnTicks);
                return;
            }

            if (Main.dedServ)
                return;

            Lighting.AddLight(Ground - new Vector2(0f, 40f), 0.2f, 0.45f, 0.75f);
            if (ColumnAge == 0)
                EruptFx();
            if (ColumnAge == ColumnTicks - FallTicks)
                SoundEngine.PlaySound(CrabSounds.GeyserFall, Ground);
            ColumnFx();
        }

        private void WarnFx(float t)
        {
            Lighting.AddLight(Ground - new Vector2(0f, 8f), 0.08f + 0.15f * t, 0.2f + 0.3f * t, 0.35f + 0.45f * t);
            if (Age == 1)
                SoundEngine.PlaySound(CrabSounds.GeyserWarn, Ground);
            if (Main.rand.NextFloat() < 0.35f + 0.65f * t)
                SoAParticles.SpawnDroplet(Ground + new Vector2(Main.rand.NextFloatDirection() * (34f - 18f * t), -2f),
                    new Vector2(Main.rand.NextFloatDirection() * 0.5f, -Main.rand.NextFloat(1f, 2f + 5f * t)), Water, 2f, Main.rand.Next(16, 28));
            if (t > 0.6f && Age % 4 == 0)
                SoAParticles.SpawnGlow(Ground - new Vector2(0f, 6f), Vector2.Zero, Water * 0.3f, 40f, 90f, 12);
        }

        private void EruptFx()
        {
            SoundEngine.PlaySound(CrabSounds.GeyserBurst, Ground);
            if (EruptShake > 0f)
                ScreenShake.Punch(Ground, -Vector2.UnitY, EruptShake, 8f, 12, 1100f);
            SoAParticles.AddLight(Ground - new Vector2(0f, 30f), Water, 1.6f, 16);
            for (int i = 0; i < 26; i++)
                SoAParticles.SpawnDroplet(Ground + new Vector2(Main.rand.NextFloatDirection() * 22f, -4f),
                    new Vector2(Main.rand.NextFloatDirection() * 3.5f, -Main.rand.NextFloat(6f, 15f)), Water, Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(26, 46));
            for (int side = -1; side <= 1; side += 2)
                SoAParticles.SpawnPuff(Ground + new Vector2(side * 26f, -8f), new Vector2(side * 2f, -0.2f), new Color(215, 240, 255), 2, 0.8f, 28, drag: 0.92f);
        }

        private void ColumnFx()
        {
            float rise = MathHelper.Clamp(ColumnAge / (float)RiseTicks, 0f, 1f);
            float height = rise * HitHeight;
            if (Age % 2 == 0)
                SoAParticles.SpawnDroplet(Ground + new Vector2(Main.rand.NextFloatDirection() * 30f, -3f),
                    new Vector2(Main.rand.NextFloatDirection() * 2f, -Main.rand.NextFloat(1f, 4f)), Water * 0.9f, 2f, Main.rand.Next(14, 24));
            if (rise >= 1f && Age % 3 == 0)
                SoAParticles.SpawnDroplet(Ground - new Vector2(Main.rand.NextFloatDirection() * 18f, height),
                    new Vector2(Main.rand.NextFloatDirection() * 2.4f, -Main.rand.NextFloat(1f, 3f)), Water, 2f, Main.rand.Next(20, 34));
        }

        // Вода ранит там, где она есть: хитбокс растёт вместе со столбом и гаснет на спаде
        protected float RiseAmount => MathHelper.Clamp(ColumnAge / (float)RiseTicks, 0f, 1f);
        protected float FallAmount => MathHelper.Clamp((ColumnAge - (ColumnTicks - FallTicks)) / (float)FallTicks, 0f, 1f);

        public override bool CanHitPlayer(Player target) => ColumnAge >= 0 && FallAmount < 0.5f;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            int height = (int)(HitHeight * RiseAmount);
            if (height <= 8)
                return false;
            Rectangle live = new(projHitbox.X, (int)Ground.Y - height, projHitbox.Width, height);
            return live.Intersects(targetHitbox);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            SoAVfx.BeginAlphaImmediate(Main.spriteBatch);
            if (ColumnAge < 0)
            {
                if (ShowWarnZone)
                    SoAVfx.DrawDangerZone(Main.spriteBatch, Ground, new Vector2(HitWidth + 8f, HitHeight), Age / (float)WarnTicks, 0.6f, style: SoAVfx.ZoneStyle.Mage);
            }
            else
            {
                // Квад шире и выше хитбокса: по бокам юбка пены у грунта, сверху гребень и брызги.
                // Тело в шейдере — 0.19 ширины квада на сторону, то есть ровно полуширина хитбокса
                SoAVfx.DrawGeyser(Main.spriteBatch, Ground, new Vector2(HitWidth * WidthScale * 2.6f, HitHeight * 1.18f), RiseAmount, FallAmount, Water);
            }
            SoAVfx.EndAdditive(Main.spriteBatch);
            return false;
        }
    }
}
