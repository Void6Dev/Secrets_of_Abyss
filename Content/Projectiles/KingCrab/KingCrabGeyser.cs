using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.Projectiles
{
    // СТОЛБ ВОДЫ МАГА: одна настоящая колонна с хитбоксом по видимой воде, а не поток пузырей.
    //   1. Предупреждение (ai[0] тиков): на грунте вспухает и кипит лужа, в будущей колонне снизу вверх
    //      поднимается полупрозрачная вода и пузыри: дошла до верха — бьёт. Наверху блик высоты, под
    //      конец по луже стягивается кольцо. Рамки нет (решение пользователя 2026-11-22: рамки только
    //      у прыжков и рывков).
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

        public override string Texture => "SoADev/Content/Projectiles/KingCrab/KingCrabBubble";

        private int WarnTicks => Math.Max(1, (int)Projectile.ai[0]);
        private int ColumnTicks => Math.Max(RiseTicks + FallTicks, (int)Projectile.ai[1]);
        private int Age => (int)Projectile.localAI[0];
        protected int ColumnAge => Age - WarnTicks;
        private Vector2 Ground => Projectile.Bottom;

        // Столб из посоха краба-мага (CrabStaffGeyser) наследует всё, кроме угрозы игроку:
        // ему не нужна такая сильная тряска
        protected virtual float EruptShake => 3f;
        protected virtual float WidthScale => 1f;   // столб посоха шире от заряда
        protected virtual bool HostileWarning => true; // столб мага предупреждает; столб посоха игрока — нет

        private static readonly Color WarnGlow = SoAVfx.MageZoneColor;
        private bool _warnRing;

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
            if (HostileWarning)
                ColumnWarnFx(t);
            if (Main.rand.NextFloat() < 0.35f + 0.65f * t)
                SoAParticles.SpawnDroplet(Ground + new Vector2(Main.rand.NextFloatDirection() * (34f - 18f * t), -2f),
                    new Vector2(Main.rand.NextFloatDirection() * 0.5f, -Main.rand.NextFloat(1f, 2f + 5f * t)), Water, 2f, Main.rand.Next(16, 28));
            if (t > 0.6f && Age % 4 == 0)
                SoAParticles.SpawnGlow(Ground - new Vector2(0f, 6f), Vector2.Zero, Water * 0.3f, 40f, 90f, 12);
        }

        // Пузыри поднимаются по будущей колонне, всё выше и чаще; под конец — бульканье и кольцо
        private void ColumnWarnFx(float t)
        {
            float half = HitWidth * WidthScale * 0.5f;
            if (Main.rand.NextFloat() < 0.25f + 0.6f * t)
            {
                Vector2 at = Ground + new Vector2(Main.rand.NextFloatDirection() * half * 0.8f, -Main.rand.NextFloat(4f, 40f + HitHeight * 0.6f * t));
                SoAParticles.SpawnBubble(at, new Vector2(Main.rand.NextFloatDirection() * 0.3f, -Main.rand.NextFloat(1.5f, 2.5f + 3f * t)),
                    Main.rand.NextFloat(4f, 8f + 4f * t), new Color(170, 225, 255), Main.rand.Next(20, 36));
            }
            if (Age % 6 == 0)
                SoAParticles.AddLight(Ground - new Vector2(0f, HitHeight * 0.5f), WarnGlow, 0.2f + 0.5f * t, 6);
            if (!_warnRing && WarnTicks - Age <= 16)
            {
                _warnRing = true;
                SoAImpactFx.Arc(Ground, 150f, King_crab.FoamCore, King_crab.FoamRim, Math.Max(8, WarnTicks - Age), half: true, reverse: true);
                SoundEngine.PlaySound(CrabSounds.GeyserWarn with { Pitch = 0.1f, Volume = 0.45f }, Ground);
            }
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
                SoAParticles.SpawnCloud(Ground + new Vector2(side * 26f, -8f), new Vector2(side * 2f, -0.2f), new Color(215, 240, 255), 2, 0.8f, 28, drag: 0.92f);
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
            // Призрак колонны гаснет, пока настоящая вода его догоняет: без этого между полной
            // колонной-предупреждением и началом удара был провал в пару кадров
            if (HostileWarning && ColumnAge < RiseTicks)
                DrawWarning(ColumnAge < 0 ? Age / (float)WarnTicks : 1f, ColumnAge < 0 ? 1f : 1f - RiseAmount);
            SoAVfx.BeginAlphaImmediate(Main.spriteBatch);
            if (ColumnAge >= 0) // до выброса рамки нет: столб предупреждает бурлением и звуком
            {
                // Квад шире и выше хитбокса: по бокам юбка пены у грунта, сверху гребень и брызги.
                // Тело в шейдере — 0.19 ширины квада на сторону, то есть ровно полуширина хитбокса
                SoAVfx.DrawGeyser(Main.spriteBatch, Ground, new Vector2(HitWidth * WidthScale * 2.6f, HitHeight * 1.18f), RiseAmount, FallAmount, Water);
            }
            SoAVfx.EndAdditive(Main.spriteBatch);
            return false;
        }
    
        // Предупреждение: лужа вспухает и кипит, а в будущей колонне поднимается полупрозрачная вода —
        // от грунта до верха ровно за время предупреждения. Видно ширину, высоту и момент удара
        private void DrawWarning(float t, float fade)
        {
            var sb = Main.spriteBatch;
            float width = HitWidth * WidthScale;
            float pulse = 0.85f + 0.15f * (float)Math.Sin(Age * (0.25f + 0.35f * t));

            SoAVfx.BeginAlphaImmediate(sb);
            if (fade >= 1f)
                CrabStaffFx.DrawPool(Ground, width * 0.5f, 0.3f + 0.7f * t, 0f, 0.6f + 0.4f * t);
            float level = 0.08f + 0.92f * t * t * (3f - 2f * t);
            SoAVfx.DrawGeyser(sb, Ground, new Vector2(width * 2.6f, HitHeight * 1.18f), level, 0f,
                new Color(160, 220, 255), (0.22f + 0.2f * t) * pulse * fade);
            SoAVfx.EndAdditive(sb);

            // Верх удара: блик там, докуда дотянется вода
            SoAVfx.BeginAdditive(sb);
            Color top = WarnGlow * ((0.3f + 0.35f * t) * pulse * fade);
            top.A = 0;
            SoAVfx.DrawTintedGlow(sb, Ground - new Vector2(0f, HitHeight), new Vector2(width * 1.6f, 18f), top);
            SoAVfx.EndAdditive(sb);
        }
    }
}
