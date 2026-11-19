using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Content.NPCs.Bosses.KingCrab;

namespace SoA.Content.Projectiles
{
    // Клешня из песка: король под землёй бьёт снизу в точку, где стоял игрок. Как медвежий капкан:
    //   1. Предупреждение (ai[0] тиков): блоки трескаются всё глубже, песок кипит и начинает
    //      стягиваться к центру; под конец из грунта показываются кончики клешни и дрожат.
    //   2. Затишье: последние тики всё замирает.
    //   3. Удар: грунт взрывается, клешня вылетает распахнутой, в песке, на пике — КЛАЦ.
    //   4. С неё ссыпается песок, она медленно приоткрывается и уходит обратно в воронку.
    // Хитбокс и время удара считаются как раньше (Emerge): меняется только то, как это выглядит.
    // Ранит только та часть, что над грунтом, и только пока клешня поднята.
    // Рисуется позади тайлов и обрезается по линии грунта: полностью тёмные тайлы игра
    // не рисует, и одни тайлы нижнюю часть не прятали — в темноте она висела на чёрном.
    public class KingCrabSandClaw : ModProjectile
    {
        public override string Texture => "SoA/Content/NPCs/Bosses/KingCrab/KingCrabClawBase";

        public const int StrikeTicks = 40;      // подъём + захлоп + уход после предупреждения
        public const int HitboxHeight = 96;     // на сколько клешня возвышается над грунтом

        private const int RiseTicks = 8;
        private const int SnapTick = RiseTicks + 3;
        private const int HoldTicks = 16;
        private const int SinkTicks = StrikeTicks - RiseTicks - HoldTicks;
        private const float ClawScale = 1.15f;
        private const float BuriedDepth = 150f;  // запястье в начале подъёма — глубоко под грунтом
        private const float RaisedDepth = 20f;   // и на пике: основание пинцера остаётся в песке
        // Половины пинцера смотрят в разные стороны на разный угол, поэтому при раскрытии поворачивается
        // и основание: острия расходятся и сходятся симметрично вокруг вертикали, как капкан
        private const float ClawAxis = -1.796f;     // поворот основания при open = 0
        private const float AxisPerOpen = 0.525f;   // доворот основания на единицу раскрытия
        private const float OpenWide = 0.72f;       // распахнута: полный угол ~70°
        private const float OpenShut = -0.43f;      // острия сошлись
        private const float OpenClench = -0.15f;    // перелёт на клаце: ещё сильнее

        // ---------- ПОСТАНОВКА ----------
        private const int PeekTicks = 16;        // сколько в конце предупреждения торчат кончики
        private const int HushTicks = 5;         // затишье перед ударом: песок замирает
        private const float PeekHeight = 26f;    // на сколько кончики показываются из грунта
        private const float ClawTipHeight = 110f; // высота кончика над запястьем (= 96 px × масштаб)
        private const float OpenAngle = 1.05f;   // пасть капкана: шире, чем в риге короля
        private const float OvershootPx = 16f;   // перелёт вверх на пике
        private const float StartLean = 0.55f;   // с каким наклоном вылетает
        private const float LeanDrift = 26f;     // и насколько при этом смещается вбок
        private const int CrackRadiusTiles = 3;
        private const int CrackLife = 200;
        private const float ShakeRange = 1100f;

        // Анкеры текстур клешни — те же, что у рига короля (King_crab.Rig.cs)
        private static readonly Vector2 ClawBaseShoulder = new(57f, 15f);
        private static readonly Vector2 ClawBaseHinge = new(66f, 53f);
        private static readonly Vector2 ClawBaseTip = new(130f, 85f);
        private static readonly Vector2 ClawTipHinge = new(10f, 15f);
        private static readonly Vector2 ClawMovingTip = new(80f, 12f);
        private static readonly Vector2 WristFromCenter = new(-44f, 0f); // острия — над центром хитбокса

        private static Asset<Texture2D> _tip;

        private Vector3 _groundTint = new(0.26f, 0.29f, 0.74f);
        private int _crackStage = -1;

        private int WarnTicks => Math.Max(1, (int)Projectile.ai[0]);
        private int Age => (int)Projectile.localAI[0];
        private int StrikeAge => Age - WarnTicks;  // < 0 — ещё предупреждение
        private bool Flip => Projectile.identity % 2 == 0; // зеркалим через раз — не все удары одинаковые
        private float Side => Flip ? 1f : -1f;
        private float Ground => Projectile.Bottom.Y;
        private Vector2 Surface => new(Projectile.Center.X, Ground);
        private Color GroundColor => new(_groundTint);

        public override void SetDefaults()
        {
            Projectile.width = 64;
            Projectile.height = HitboxHeight;
            Projectile.hostile = true;
            Projectile.friendly = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = 600; // реальную жизнь задаёт AI: предупреждение + удар
            Projectile.hide = true;    // рисуется в DrawBehind, позади тайлов
        }

        public override void AI()
        {
            Projectile.velocity = Vector2.Zero;
            Projectile.localAI[0]++;

            if (StrikeAge >= StrikeTicks)
            {
                Projectile.Kill();
                return;
            }

            if (Main.dedServ)
                return;

            if (Age == 1)
                _groundTint = King_crab.GetGroundTint(Surface);

            int s = StrikeAge;
            if (s < 0)
                WarnFx(Age / (float)WarnTicks);
            else if (s == 0)
                BurstFx();
            else if (s == SnapTick)
                SnapFx();
            else if (s == RiseTicks + HoldTicks)
                RetreatFx();

            if (s >= 0 && s < RiseTicks + HoldTicks + SinkTicks / 2)
                ShedSand(s);
        }

        // ---------- ЭФФЕКТЫ ----------

        private void WarnFx(float t)
        {
            Vector2 surface = Surface;
            Lighting.AddLight(surface - new Vector2(0f, 8f), 0.6f * t, 0.25f * t, 0.08f * t);

            if (Age == 1)
                SoundEngine.PlaySound(CrabSounds.KingBurrow with { Pitch = 0.2f, Volume = 0.6f }, surface);
            if (Age == WarnTicks - 12)
                SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = -0.3f, Volume = 0.5f }, surface);

            // Трещины растут ступенями: стадия блока показывает, сколько осталось до удара
            int stage = (int)(t * 3.99f);
            if (stage != _crackStage)
            {
                _crackStage = stage;
                CrackGround(stage, Math.Max(1, CrackRadiusTiles * (stage + 1) / 4));
            }

            // Затишье: песок замирает, и удар приходит из тишины
            if (-StrikeAge <= HushTicks)
                return;

            Color pale = Color.Lerp(GroundColor, Color.White, 0.2f);
            if (Main.rand.NextFloat() < 0.3f + 0.65f * t)
            {
                Vector2 velocity = new(Main.rand.NextFloatDirection() * 0.8f, -Main.rand.NextFloat(1.5f, 3f + 5f * t));
                SoAParticles.SpawnGrain(surface + new Vector2(Main.rand.NextFloatDirection() * 36f, -3f), velocity, pale, Main.rand.Next(18, 30));
            }

            // Камешки подпрыгивают и катятся
            if (Main.rand.NextFloat() < 0.04f + 0.14f * t)
            {
                Vector2 velocity = new(Main.rand.NextFloatDirection() * 1.2f, -Main.rand.NextFloat(2f, 3.5f + 3f * t));
                SoAParticles.SpawnClod(surface + new Vector2(Main.rand.NextFloatDirection() * 44f, -3f), velocity,
                    new Color(GroundColor.ToVector3() * 0.8f), 2f + 2f * Main.rand.Next(2), Main.rand.Next(24, 38));
            }

            // Под конец песок стягивается к центру: снизу что-то вдыхает грунт
            if (t > 0.6f && Main.rand.NextBool(2))
            {
                float side = Main.rand.NextBool() ? 1f : -1f;
                Vector2 from = surface + new Vector2(side * Main.rand.NextFloat(36f, 70f), -14f);
                SoAParticles.SpawnPuff(from, new Vector2(-side * 2.4f, 0f), GroundColor, 2, 0.75f, 18, drag: 0.98f);
            }
        }

        private void BurstFx()
        {
            Vector2 surface = Surface;
            SoundEngine.PlaySound(CrabSounds.KingSlam with { Pitch = 0.1f }, surface);
            ScreenShake.Punch(surface, -Vector2.UnitY, 4.5f, 6f, 14, ShakeRange);
            CrackGround(3, CrackRadiusTiles);

            SoAParticles.SpawnGlow(surface - new Vector2(0f, 10f), Vector2.Zero, new Color(255, 245, 225), 90f, 190f, 7);
            SoAParticles.AddLight(surface - new Vector2(0f, 12f), new Color(255, 225, 180), 1.8f, 14);

            Color ground = GroundColor;
            Color pale = Color.Lerp(ground, Color.White, 0.22f);

            // Столб: комья и песок идут узко и высоко, по следу вылетающей клешни
            for (int i = 0; i < 16; i++)
            {
                float spread = Main.rand.NextFloatDirection();
                SoAParticles.SpawnClod(surface + new Vector2(spread * 30f, -6f),
                    new Vector2(spread * 3.8f, -Main.rand.NextFloat(6f, 14f)),
                    Main.rand.NextBool(3) ? new Color(112, 106, 100) : new Color(ground.ToVector3() * Main.rand.NextFloat(0.65f, 0.95f)),
                    Main.rand.NextFloat(4f, 10f), Main.rand.Next(50, 85));
            }
            for (int i = 0; i < 34; i++)
            {
                float spread = Main.rand.NextFloatDirection();
                SoAParticles.SpawnGrain(surface + new Vector2(spread * 26f, -4f),
                    new Vector2(spread * 7f, -Main.rand.NextFloat(4f, 13f)), pale, Main.rand.Next(26, 46));
            }

            // Понизу расходится низкий вал пыли
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 3; i++)
                {
                    SoAParticles.SpawnPuff(surface + new Vector2(side * (14f + i * 16f), -14f),
                        new Vector2(side * (1.6f + i * 1.4f), -0.2f), ground, i == 0 ? 4 : 2, 0.92f, Main.rand.Next(30, 44), drag: 0.92f);
                }
            }
        }

        // Клац на пике: искры между половинками, осколки панциря, короткий толчок камеры
        private void SnapFx()
        {
            ClawPose(out Vector2 wrist, out float rot, out float open, out Vector2 scale);
            Vector2 gap = PincerGap(wrist, rot, open, scale);

            SoundEngine.PlaySound(CrabSounds.KingClawSnap, gap);
            ScreenShake.Punch(gap, Vector2.UnitY, 3f, 8f, 9, ShakeRange);
            SoAParticles.SpawnGlint(gap, new Color(255, 245, 225), 130f, 11);
            SoAParticles.AddLight(gap, new Color(255, 205, 140), 1.3f, 8);

            for (int i = 0; i < 12; i++)
            {
                Vector2 velocity = Main.rand.NextVector2Unit() * Main.rand.NextFloat(3f, 9f);
                SoAParticles.SpawnStreak(gap, velocity, new Color(255, 205, 140), Main.rand.NextFloat(2f, 3.2f),
                    gravity: 0.08f, life: Main.rand.Next(12, 22), lengthPerSpeed: 2.5f);
            }
            for (int i = 0; i < 5; i++)
            {
                Vector2 velocity = Main.rand.NextVector2Unit() * Main.rand.NextFloat(2f, 5.5f) - new Vector2(0f, 1.5f);
                SoAParticles.SpawnShard(gap, velocity, Color.Lerp(new Color(178, 44, 36), new Color(90, 18, 18), Main.rand.NextFloat()),
                    Main.rand.NextFloat(4f, 8f), Main.rand.Next(34, 56));
            }
        }

        // Песок ссыпается с поднятой клешни: сначала потоком, потом редкими крупинками
        private void ShedSand(int s)
        {
            float amount = 1f - MathHelper.Clamp(s / (float)(RiseTicks + HoldTicks), 0f, 1f);
            if (Main.rand.NextFloat() > 0.3f + 0.7f * amount)
                return;

            ClawPose(out Vector2 wrist, out float rot, out _, out Vector2 scale);
            float along = Main.rand.NextFloat(0.2f, 1f);
            Vector2 tip = wrist + TexOffset(ClawBaseTip - ClawBaseShoulder, scale, rot);
            Vector2 from = Vector2.Lerp(wrist, tip, along) + new Vector2(Main.rand.NextFloatDirection() * 16f, 0f);
            if (from.Y < Ground - 4f)
                SoAParticles.SpawnGrain(from, new Vector2(Main.rand.NextFloatDirection() * 0.6f, Main.rand.NextFloat(0.5f, 2f)),
                    Color.Lerp(GroundColor, Color.White, 0.2f), Main.rand.Next(20, 36));
        }

        // Уходит вниз: грунт осыпается следом, в воронку
        private void RetreatFx()
        {
            Vector2 surface = Surface;
            SoundEngine.PlaySound(CrabSounds.KingBurrow with { Pitch = 0.4f, Volume = 0.45f }, surface);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 2; i++)
                {
                    SoAParticles.SpawnPuff(surface + new Vector2(side * (46f + i * 18f), -12f), new Vector2(-side * 1.8f, -0.1f),
                        GroundColor, 2, 0.8f, Main.rand.Next(24, 36), drag: 0.95f);
                }
            }
        }

        // Трещины — ванильные, на настоящих блоках вокруг точки удара
        private void CrackGround(int stage, int radius)
        {
            int centerX = (int)(Projectile.Center.X / 16f);
            int surfaceY = (int)(Ground / 16f);
            for (int x = -radius; x <= radius; x++)
            {
                int falloff = Math.Abs(x) * 3 / (radius + 1);
                int crack = stage - falloff;
                if (crack < 0)
                    continue;
                SoAParticles.SpawnTileCrack(centerX + x, surfaceY, crack, CrackLife);
                if (crack >= 2)
                    SoAParticles.SpawnTileCrack(centerX + x, surfaceY + 1, crack - 2, CrackLife);
            }
        }

        // ---------- ДВИЖЕНИЕ КЛЕШНИ ----------

        // 0 — в песке, 1 — на пике. По этой кривой считается и хитбокс
        private float Emerge() => EmergeAt(StrikeAge);

        private static float EmergeAt(int s)
        {
            if (s < 0)
                return 0f;
            if (s < RiseTicks)
            {
                float t = s / (float)RiseTicks;
                return 1f - (1f - t) * (1f - t) * (1f - t); // выстреливает и тормозит на пике
            }
            if (s < RiseTicks + HoldTicks)
                return 1f;
            float sink = (s - RiseTicks - HoldTicks) / (float)SinkTicks;
            return 1f - sink * sink;
        }

        // Поза клешни — чистая функция времени: одинаково на всех клиентах и при любой частоте кадров
        private void ClawPose(out Vector2 wrist, out float rotation, out float open, out Vector2 scale)
            => ClawPoseAt(StrikeAge, out wrist, out rotation, out open, out scale);

        private void ClawPoseAt(int s, out Vector2 wrist, out float rotation, out float open, out Vector2 scale)
        {
            float side = Side;
            float depth;
            float lean = 0f;
            float stretch = 0f;
            float squash = 0f;

            if (s < 0)
            {
                // Кончики показались из грунта и дрожат; приоткрываются к удару
                float peek = MathHelper.Clamp((PeekTicks + s) / (float)(PeekTicks - HushTicks), 0f, 1f);
                peek = peek * peek * (3f - 2f * peek);
                depth = ClawTipHeight * ClawScale * 0.87f - PeekHeight * peek;
                open = OpenShut + 0.3f * peek;
                float tremble = -s <= HushTicks ? 0f : (Age % 2 == 0 ? 1f : -1f) * 1.5f * peek;
                wrist = new Vector2(Projectile.Center.X + (Flip ? -WristFromCenter.X : WristFromCenter.X) * ClawScale + tremble, Ground + depth);
                rotation = AxisRotation(open);
                scale = new Vector2(ClawScale);
                return;
            }

            depth = MathHelper.Lerp(BuriedDepth, RaisedDepth, EmergeAt(s));

            // Вылетает с наклоном, выпрямляется и чуть перелетает вверх
            lean = StartLean * (float)Math.Exp(-s * 0.32f) * (float)Math.Cos(s * 0.55f);
            stretch = 0.2f * (float)Math.Exp(-s * 0.45f);
            if (s >= RiseTicks && s < RiseTicks + 10)
            {
                float u = (s - RiseTicks) / 10f;
                depth -= OvershootPx * (float)Math.Sin(u * MathHelper.Pi) * (1f - u);
            }

            if (s < SnapTick - 2)
            {
                open = OpenWide;
            }
            else if (s < SnapTick)
            {
                float u = (s - (SnapTick - 2)) / 2f;
                open = MathHelper.Lerp(OpenWide, OpenShut + OpenClench, u * u);
            }
            else
            {
                // После клаца — отскок: половинки ударились и дрожат; голова клюёт вниз
                float after = s - SnapTick;
                float decay = (float)Math.Exp(-after * 0.42f);
                open = OpenShut + OpenClench * decay * (float)Math.Cos(after * 1.4f);
                lean += 0.24f * decay * (float)Math.Cos(after * 1.1f);
                depth += 8f * decay;
                squash = 0.1f * decay;
            }

            // Уход: приоткрывается, заваливается и утягивается в песок
            if (s >= RiseTicks + HoldTicks)
            {
                float sink = (s - RiseTicks - HoldTicks) / (float)SinkTicks;
                open = MathHelper.Lerp(open, 0.25f, sink);
                lean += sink * sink * 0.5f;
            }

            wrist = new Vector2(
                Projectile.Center.X + (Flip ? -WristFromCenter.X : WristFromCenter.X) * ClawScale + side * lean * LeanDrift,
                Ground + depth);
            rotation = AxisRotation(open) + side * lean;
            scale = new Vector2(ClawScale * (1f - stretch * 0.5f + squash), ClawScale * (1f + stretch - squash));
        }

        private float AxisRotation(float open) => AxisRotation(open, Flip);

        internal static float AxisRotation(float open, bool flip)
        {
            float axis = ClawAxis + AxisPerOpen * open;
            return flip ? -axis : axis;
        }

        private Vector2 TexOffset(Vector2 tex, Vector2 scale, float rotation)
            => (new Vector2(Flip ? -tex.X : tex.X, tex.Y) * scale).RotatedBy(rotation);

        // Точка между сомкнувшимися половинками: туда бьёт искра клаца
        private Vector2 PincerGap(Vector2 wrist, float rotation, float open, Vector2 scale)
        {
            Vector2 hinge = wrist + TexOffset(ClawBaseHinge - ClawBaseShoulder, scale, rotation);
            Vector2 fixedTip = wrist + TexOffset(ClawBaseTip - ClawBaseShoulder, scale, rotation);
            Vector2 movingTip = hinge + TexOffset(ClawMovingTip - ClawTipHinge, scale, rotation + Side * open * OpenAngle);
            return (fixedTip + movingTip) * 0.5f;
        }

        // ---------- УРОН ----------

        // Ранит только поднятая часть и только пока клешня идёт вверх и держится
        public override bool CanHitPlayer(Player target) => StrikeAge >= 0 && StrikeAge < RiseTicks + HoldTicks;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            int raised = (int)(HitboxHeight * Emerge());
            if (raised <= 4)
                return false;
            Rectangle live = new(projHitbox.X, (int)Ground - raised, projHitbox.Width, raised);
            return live.Intersects(targetHitbox);
        }

        public override void OnHitPlayer(Player target, Player.HurtInfo info) => King_crab.ReportAttackLanded((int)Projectile.ai[2]);

        // ---------- ОТРИСОВКА ----------

        public override void DrawBehind(int index, List<int> behindNPCsAndTiles, List<int> behindNPCs,
            List<int> behindProjectiles, List<int> overPlayers, List<int> overWiresUI)
            => behindNPCsAndTiles.Add(index);

        public override bool PreDraw(ref Color lightColor)
        {
            int s = StrikeAge;
            if (s < 0)
            {
                DrawWarning(Age / (float)WarnTicks);
                DrawGhostClaw(Age / (float)WarnTicks);
                if (-s <= PeekTicks)
                    DrawClaw(lightColor);
                return false;
            }

            DrawClaw(lightColor);
            if (s < BurstCloudTicks)
            {
                SoAVfx.BeginAlphaImmediate(Main.spriteBatch);
                SoAVfx.DrawBurrowBurst(Surface, 170f, 130f, s / (float)BurstCloudTicks, _groundTint);
                SoAVfx.EndAdditive(Main.spriteBatch);
            }
            return false;
        }

        private const int BurstCloudTicks = 26;

        // Зона удара ровно по хитбоксу клешни: залилась — клешня вылетает
        private void DrawWarning(float t)
        {
            SoAVfx.BeginAlphaImmediate(Main.spriteBatch);
            SoAVfx.DrawDangerZone(Main.spriteBatch, Surface, new Vector2(Projectile.width, HitboxHeight), t, 0.75f, style: SoAVfx.ZoneStyle.King);
            SoAVfx.EndAdditive(Main.spriteBatch);
        }

        // Призрак клешни в позе удара: зона даёт границы, а это показывает, ЧТО сейчас вылетит
        private void DrawGhostClaw(float t)
        {
            if (t < 0.3f)
                return;
            float alpha = (t - 0.3f) / 0.7f * 0.32f * (0.8f + 0.2f * (float)Math.Sin(Main.GameUpdateCount * 0.5f));
            Color ghost = new Color(255, 110, 50) * alpha;
            ghost.A = 0;
            ClawPoseAt(RiseTicks, out Vector2 wrist, out float rot, out float open, out Vector2 scale);
            DrawPincer(wrist, rot, open, scale, Flip, ghost, Ground);
        }

        // Сама клешня: два спрайта и шарнир. Срез по грунту — чтобы вылезала из земли, а не из воздуха.
        // Общая для клешни из песка, плавника и выхода короля
        internal static void DrawPincer(Vector2 wrist, float rotation, float open, Vector2 scale, bool flip, Color color, float groundY)
        {
            Texture2D baseTex = ModContent.Request<Texture2D>("SoA/Content/NPCs/Bosses/KingCrab/KingCrabClawBase").Value;
            _tip ??= ModContent.Request<Texture2D>("SoA/Content/NPCs/Bosses/KingCrab/KingCrabClawTip");
            Texture2D tipTex = _tip.Value;

            Vector2 hingeOffset = new Vector2(flip ? -(ClawBaseHinge.X - ClawBaseShoulder.X) : ClawBaseHinge.X - ClawBaseShoulder.X,
                ClawBaseHinge.Y - ClawBaseShoulder.Y) * scale;
            Vector2 hinge = wrist + hingeOffset.RotatedBy(rotation);
            SpriteEffects fx = flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            Vector2 baseOrigin = flip ? new Vector2(baseTex.Width - ClawBaseShoulder.X, ClawBaseShoulder.Y) : ClawBaseShoulder;
            Vector2 tipOrigin = flip ? new Vector2(tipTex.Width - ClawTipHinge.X, ClawTipHinge.Y) : ClawTipHinge;
            float side = flip ? 1f : -1f;

            SoAVfx.BeginClippedAbove(Main.spriteBatch, groundY);
            Main.EntitySpriteDraw(tipTex, hinge - Main.screenPosition, null, color, rotation + side * open * OpenAngle, tipOrigin, scale, fx, 0);
            Main.EntitySpriteDraw(baseTex, wrist - Main.screenPosition, null, color, rotation, baseOrigin, scale, fx, 0);
            SoAVfx.EndClipped(Main.spriteBatch);
        }

        private void DrawClaw(Color lightColor)
        {
            ClawPose(out Vector2 wrist, out float rot, out float open, out Vector2 scale);

            // Вылетает присыпанная песком и постепенно очищается
            float dusty = StrikeAge < 0 ? 0.55f : 0.55f * (1f - MathHelper.Clamp(StrikeAge / (float)(RiseTicks + HoldTicks), 0f, 1f));
            Color color = Color.Lerp(lightColor, lightColor.MultiplyRGB(GroundColor), dusty);
            DrawPincer(wrist, rot, open, scale, Flip, color, Ground);
        }
    }
}
