using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.Projectiles
{
    // ПЕСЧАНЫЙ ШАР (Т5, «подземный залп»). Король из-под песка выбивает ком утрамбованного грунта
    // вверх по дуге, и тот падает в заранее известную точку:
    //   1. Выстрел: из грунта бьёт струя песка, ком уходит вверх. На подъёме проходит сквозь всё —
    //      и платформы, и грунт, из которого вылетел.
    //   2. Полёт: за комом сыплется песок, из раскалённой щели — искры. Точка падения горит на
    //      грунте с самого выстрела: трещина в блоке тлеет, жар над ней разгорается по мере
    //      снижения, под конец полукольцо стягивается к центру — «сейчас».
    //      Рамки зоны нет (решение пользователя: рамки только у прыжков и рывков).
    //   3. Падение: на спуске ком бьётся и о грунт, и о платформы, разлетается комьями и пылью,
    //      оставляет кучку песка. Короткий всплеск ранит рядом с точкой удара.
    // ai[0], ai[1] — точка падения (мир), ai[2] — метка атаки короля. Траекторию задаёт скорость
    // на выстреле (сервер), дальше — чистая баллистика, одинаковая на всех машинах.
    public class KingCrabSandBall : ModProjectile
    {
        public const float Gravity = 0.32f;
        private const float MaxFallSpeed = 18f;
        private const int Size = 28;              // хитбокс кома (спрайт 36x36, края — пыль)
        private const int BurstWidth = 88;        // всплеск на падении
        private const int BurstHeight = 44;
        private const int BurstHurtTicks = 5;
        private const int BurstLife = 10;

        private static readonly Color HotCore = King_crab.HotCore;
        private static readonly Color HotRim = King_crab.HotRim;
        // Палитра Tidesand — та же, что в спрайте (король дерётся только на нём)
        private static readonly Color[] Clods = { new(36, 39, 152), new(47, 52, 174), new(58, 66, 189), new(109, 134, 240) };

        private static Asset<Texture2D> _glow;

        private Vector2 Landing => new(Projectile.ai[0], Projectile.ai[1]);
        private int Age => (int)Projectile.localAI[0];
        private ref float BurstTimer => ref Projectile.localAI[1];
        private bool Bursting => BurstTimer > 0f;

        private float _flightTotal = -1f;  // тиков от выстрела до падения — по нему разгорается метка
        private int _crackStage = -1;
        private bool _closingRing;
        private Color _ground = new(47, 52, 174);

        public override string Texture => "SoADev/Content/Projectiles/KingCrab/KingCrabSandBall";

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailingMode[Type] = 2;
            ProjectileID.Sets.TrailCacheLength[Type] = 8;
        }

        public override void SetDefaults()
        {
            Projectile.width = Size;
            Projectile.height = Size;
            Projectile.hostile = true;
            Projectile.friendly = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = 360;
        }

        public override void AI()
        {
            Projectile.localAI[0]++;

            if (Bursting)
            {
                BurstTimer++;
                Projectile.velocity = Vector2.Zero;
                if (BurstTimer > BurstLife)
                    Projectile.Kill();
                return;
            }

            if (Age == 1)
            {
                _flightTotal = TicksToLand();
                if (!Main.dedServ)
                    LaunchFx();
            }

            // Подъём — сквозь всё; падение — о грунт и о платформы
            Projectile.tileCollide = Projectile.velocity.Y > 0f;
            Projectile.velocity.Y = Math.Min(Projectile.velocity.Y + Gravity, MaxFallSpeed);
            Projectile.rotation += Projectile.velocity.X * 0.025f + 0.03f * Math.Sign(Projectile.velocity.X);

            // Упал мимо грунта (обрыв, пропасть): рассыпается в воздухе ниже точки падения
            if (Projectile.Center.Y > Landing.Y + 600f || Projectile.timeLeft <= 2)
            {
                Burst(Projectile.Center, hitGround: false);
                return;
            }

            if (Main.dedServ)
                return;

            Lighting.AddLight(Projectile.Center, 0.35f, 0.16f, 0.05f);
            FlightFx();
            MarkerFx();
        }

        // Тиков до точки падения по текущей скорости (для разгорания метки)
        private float TicksToLand()
        {
            float vy = Projectile.velocity.Y;
            float h = Landing.Y - Projectile.Bottom.Y;
            float disc = vy * vy + 2f * Gravity * h;
            if (disc <= 0f)
                return 1f;
            return Math.Max(1f, (-vy + (float)Math.Sqrt(disc)) / Gravity);
        }

        private float Closeness => _flightTotal <= 0f ? 0f : MathHelper.Clamp(1f - TicksToLand() / _flightTotal, 0f, 1f);

        // ---------- ЭФФЕКТЫ ----------

        private void LaunchFx()
        {
            Vector2 at = Projectile.Center;
            _ground = King_crab.GroundColor(at + new Vector2(0f, 16f));
            SoundEngine.PlaySound(CrabSounds.SandBallLaunch, at);

            Vector2 dir = Projectile.velocity.SafeNormalize(-Vector2.UnitY);
            Color dust = King_crab.DustTone(at);
            // Струя песка вслед за комом — узкая и по направлению выстрела
            for (int i = 0; i < 22; i++)
            {
                Vector2 v = dir.RotatedBy(Main.rand.NextFloatDirection() * 0.25f) * Main.rand.NextFloat(3f, 12f);
                SoAParticles.SpawnGrain(at + Main.rand.NextVector2Circular(10f, 4f), v, Color.Lerp(_ground, Color.White, Main.rand.NextFloat(0.1f, 0.35f)), Main.rand.Next(24, 40));
            }
            for (int i = 0; i < 6; i++)
            {
                Vector2 v = dir.RotatedBy(Main.rand.NextFloatDirection() * 0.5f) * Main.rand.NextFloat(3f, 8f);
                SoAParticles.SpawnClod(at, v, Clods[Main.rand.Next(Clods.Length)], Main.rand.NextFloat(3f, 7f), Main.rand.Next(40, 70));
            }
            for (int side = -1; side <= 1; side += 2)
                SoAParticles.SpawnCloud(at + new Vector2(side * 14f, 2f), new Vector2(side * 1.6f, -0.6f), dust, 2, 0.85f, 30, drag: 0.92f);
            SoAImpactFx.Burst(at + new Vector2(0f, 8f), 70f, HotCore, HotRim, 6, half: true);
            SoAParticles.AddLight(at, HotRim, 0.9f, 10);
            int tx = (int)(at.X / 16f), ty = (int)((at.Y + 16f) / 16f);
            SoAParticles.SpawnTileCrack(tx, ty, 1, 120, 60);
        }

        private void FlightFx()
        {
            Vector2 back = -Projectile.velocity.SafeNormalize(Vector2.UnitY);
            if (Main.rand.NextBool(2))
                SoAParticles.SpawnGrain(Projectile.Center + Main.rand.NextVector2Circular(10f, 10f), back * Main.rand.NextFloat(0.5f, 1.5f),
                    Color.Lerp(_ground, Color.White, 0.25f), Main.rand.Next(18, 30), 0.18f);
            if (Age % 4 == 0)
                SoAParticles.SpawnEmber(Projectile.Center + Main.rand.NextVector2Circular(6f, 6f),
                    back * Main.rand.NextFloat(0.6f, 1.6f) + new Vector2(0f, -0.4f), HotRim, 2f, Main.rand.Next(16, 26));
        }

        // Метка на грунте: трещина тлеет и разгорается, под конец полукольцо стягивается к точке
        private void MarkerFx()
        {
            float c = Closeness;
            Vector2 g = Landing;

            int stage = c < 0.35f ? 0 : c < 0.7f ? 1 : 2;
            if (stage != _crackStage)
            {
                _crackStage = stage;
                int tx = (int)(g.X / 16f), ty = (int)(g.Y / 16f);
                SoAParticles.SpawnTileCrack(tx, ty, stage + 1, 90, (int)(90 * (0.4f + 0.3f * stage)));
            }

            // Песок подпрыгивает над точкой — чем ближе ком, тем чаще
            if (Main.rand.NextFloat() < 0.08f + 0.35f * c)
                SoAParticles.SpawnGrain(g + new Vector2(Main.rand.NextFloatDirection() * (18f + 10f * c), -2f),
                    new Vector2(Main.rand.NextFloatDirection() * 0.6f, -Main.rand.NextFloat(1f, 2.5f + 2.5f * c)),
                    Color.Lerp(_ground, Color.White, 0.3f), Main.rand.Next(14, 24));
            if (c > 0.5f && Main.rand.NextBool(5))
                SoAParticles.SpawnEmber(g + new Vector2(Main.rand.NextFloatDirection() * 16f, -3f),
                    new Vector2(Main.rand.NextFloatDirection() * 0.5f, -Main.rand.NextFloat(1f, 2.6f)), HotRim, 2f, Main.rand.Next(16, 28));

            // Пульс метки: маленькое полукольцо стягивается к точке — видно и днём, и издали
            if (!_closingRing && Age % 24 == 2)
                SoAImpactFx.Arc(g, 70f + 30f * c, HotCore, HotRim, 14, half: true, reverse: true);

            if (!_closingRing && c >= 0.62f)
            {
                _closingRing = true;
                float left = TicksToLand();
                SoAImpactFx.Arc(g, 150f, HotCore, HotRim, Math.Max(6, (int)left), half: true, reverse: true);
            }
            SoAParticles.AddLight(g - new Vector2(0f, 8f), HotRim, 0.2f + 0.7f * c, 2);
        }

        private void Burst(Vector2 at, bool hitGround)
        {
            if (Bursting)
                return;
            BurstTimer = 1f;
            Projectile.velocity = Vector2.Zero;
            Projectile.tileCollide = false;
            // Всплеск ранит низко над грунтом, шире самого кома
            Projectile.Resize(BurstWidth, BurstHeight);
            Projectile.Bottom = at;
            if (!hitGround)
                Projectile.hostile = false;

            if (Main.dedServ)
                return;

            SoundEngine.PlaySound(CrabSounds.SandBallShatter, at);
            Color dust = King_crab.DustTone(at);
            Color shade = King_crab.DustShade(at);

            for (int i = 0; i < 10; i++)
            {
                Vector2 v = new(Main.rand.NextFloatDirection() * 4.5f, -Main.rand.NextFloat(2.5f, 7.5f));
                SoAParticles.SpawnClod(at + new Vector2(Main.rand.NextFloatDirection() * 10f, -6f), v,
                    Clods[Main.rand.Next(Clods.Length)], Main.rand.NextFloat(3f, 8f), Main.rand.Next(40, 70));
            }
            for (int i = 0; i < 24; i++)
            {
                Vector2 v = new(Main.rand.NextFloatDirection() * 5f, -Main.rand.NextFloat(1f, 6f));
                SoAParticles.SpawnGrain(at + new Vector2(Main.rand.NextFloatDirection() * 12f, -4f), v,
                    Color.Lerp(_ground, Color.White, Main.rand.NextFloat(0.1f, 0.4f)), Main.rand.Next(22, 38));
            }
            int dustType = King_crab.GroundDustType(at);
            for (int i = 0; i < 12; i++)
            {
                Dust d = Dust.NewDustPerfect(at + new Vector2(Main.rand.NextFloatDirection() * 20f, -4f), dustType,
                    new Vector2(Main.rand.NextFloatDirection() * 3f, -Main.rand.NextFloat(1f, 4f)));
                d.scale = Main.rand.NextFloat(0.9f, 1.4f);
            }

            if (!hitGround)
            {
                SoAParticles.SpawnCloud(at, Vector2.Zero, dust, 2, 0.8f, 30);
                return;
            }

            SoAImpactFx.Burst(at, 96f, HotCore, HotRim, 8, half: true);
            SoAImpactFx.Dust(at, 170f, 34f, dust, shade, 40);
            SoAParticles.SpawnHeave(at.X, at.Y, 44f, 8f, _ground, 110, 0.08f); // кучка песка там, где разбился
            SoAParticles.AddLight(at - new Vector2(0f, 10f), HotCore, 1.2f, 12);
            SoAParticles.SpawnTileCrack((int)(at.X / 16f), (int)(at.Y / 16f), 2, 150, 70);
            ScreenShake.Punch(at, Vector2.UnitY, 2.4f, 6f, 10, 900f);
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            Burst(Projectile.Bottom, hitGround: true);
            return false;
        }

        // На спуске ловит и платформы: ком падает туда, где стоит игрок, а не сквозь настил
        public override bool TileCollideStyle(ref int width, ref int height, ref bool fallThrough, ref Vector2 hitboxCenterFrac)
        {
            fallThrough = false;
            return true;
        }

        public override bool CanHitPlayer(Player target) => !Bursting || BurstTimer <= BurstHurtTicks;

        public override void OnHitPlayer(Player target, Player.HurtInfo info) => King_crab.ReportAttackLanded((int)Projectile.ai[2]);

        // ---------- ОТРИСОВКА ----------

        public override bool PreDraw(ref Color lightColor)
        {
            SpriteBatch sb = Main.spriteBatch;
            if (!Bursting && _flightTotal > 0f)
                DrawMarker(sb);
            if (Bursting)
                return false;

            Texture2D tex = ModContent.Request<Texture2D>(Texture).Value;
            _glow ??= ModContent.Request<Texture2D>(Texture + "_Glow");
            Vector2 pos = Projectile.Center - Main.screenPosition;
            pos = new Vector2(MathF.Floor(pos.X / 2f) * 2f, MathF.Floor(pos.Y / 2f) * 2f);

            // Шлейф: два бледных силуэта позади — скорость читается и на тёмном фоне
            for (int i = 4; i >= 2; i -= 2)
            {
                if (Projectile.oldPos[i] == Vector2.Zero)
                    continue;
                Vector2 old = Projectile.oldPos[i] + Projectile.Size / 2f - Main.screenPosition;
                Main.EntitySpriteDraw(tex, old, null, lightColor * (0.18f * (6 - i) / 4f), Projectile.oldRot[i], tex.Size() / 2f, 1f, SpriteEffects.None, 0);
            }

            // Ком не пропадает в темноте: снизу его подсвечивает собственный жар
            Color lit = new(Math.Max(lightColor.R, (byte)70), Math.Max(lightColor.G, (byte)60), Math.Max(lightColor.B, (byte)90));
            Main.EntitySpriteDraw(tex, pos, null, lit, Projectile.rotation, tex.Size() / 2f, 1f, SpriteEffects.None, 0);

            float pulse = 0.75f + 0.25f * (float)Math.Sin(Age * 0.35f);
            Color hot = Color.White * pulse;
            hot.A = 0;
            Main.EntitySpriteDraw(_glow.Value, pos, null, hot, Projectile.rotation, tex.Size() / 2f, 1f, SpriteEffects.None, 0);
            return false;
        }

        // Жар над точкой падения: плоское свечение у грунта, разгорается к падению
        private void DrawMarker(SpriteBatch sb)
        {
            float c = Closeness;
            Vector2 g = Landing - new Vector2(0f, 4f);
            float pulse = 0.85f + 0.15f * (float)Math.Sin(Age * (0.2f + 0.3f * c));
            SoAVfx.BeginAdditive(sb);
            Color rim = HotRim * ((0.45f + 0.55f * c) * pulse);
            rim.A = 0;
            SoAVfx.DrawTintedGlow(sb, g, new Vector2(66f + 56f * c, 22f + 12f * c), rim);
            Color core = HotCore * ((0.4f + 0.6f * c) * pulse);
            core.A = 0;
            SoAVfx.DrawTintedGlow(sb, g, new Vector2(24f + 18f * c, 10f + 5f * c), core);
            // Столбик жара над точкой: в густой траве и на светлом песке пятно у земли теряется
            Color column = HotRim * ((0.12f + 0.3f * c) * pulse);
            column.A = 0;
            SoAVfx.DrawTintedQuad(sb, g - new Vector2(0f, 30f + 10f * c), new Vector2(60f + 20f * c, 10f), MathHelper.PiOver2, column);
            SoAVfx.EndAdditive(sb);
        }
    }
}
