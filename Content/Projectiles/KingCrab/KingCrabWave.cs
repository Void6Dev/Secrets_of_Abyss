using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Common.Utils;
using SoA.Content.NPCs.Bosses.KingCrab;

namespace SoA.Content.Projectiles
{
    // Водяной вал Короля-краба. Режимы через ai[0]:
    //   0 — бежит по земле (Tsunami Clap): прижат к полу, гаснет об стены. Рисуется спрайтом
    //   ≥ 1 — кусок приливной стены (Tide Call): летит по прямой сквозь тайлы. Код из WallCode:
    //       номер вала снизу и есть ли над/под ним брешь. Стену рисует шейдер SoA:TideCurtain —
    //       каждый вал свой кусок одной сплошной завесы, спрайт не нужен
    // ai[1] > 0 — сколько тиков вал идёт, потом оседает (вал за рывком — короче, стена прилива —
    // длиннее, через всю арену); 0 — стандартная жизнь Lifetime
    public class KingCrabWave : ModProjectile
    {
        private const int FrameTicks = 5;
        private const float MaxStepUp = 36f; // вал по грунту взбирается на уступ до двух блоков
        private const int Lifetime = 240;
        private const int RiseTicks = 10;     // вал вырастает из грунта, а не появляется готовым
        private const int SinkTicks = 16;     // и оседает в конце, а не исчезает
        private const int TrailCopies = 2;

        private static readonly Color FoamColor = new(190, 240, 255);

        // Приливная стена. Верхний вал отстаёт от нижнего на WallLag px — передний край наклонён;
        // шейдер продолжает этот наклон внутри куска, и ступенек между валами нет
        public const float WallLag = King_crab.TideWallSpeed * 2f;
        private const float WallSlant = WallLag / King_crab.TideWallSpacing;
        private const float WallThickness = 46f;   // толща завесы; хитбокс 40 + рваная спина
        private const int WallRiseTicks = 30;      // стена встаёт из грунта снизу вверх
        private const int WallSinkTicks = 24;      // и оседает сверху вниз
        private const float WallCrestPx = 30f;     // гребень и брызги над верхним валом
        private const float WallGapGlowPx = 56f;   // подсветка бреши от кромки внутрь
        private const float WallWakePx = 124f;      // = WakePx в TideCurtain.fx: шлейф брызг за спиной

        public static float WallCode(int index, bool openAbove, bool openBelow)
            => 1 + index * 4 + (openAbove ? 1 : 0) + (openBelow ? 2 : 0);

        private bool IsWall => Projectile.ai[0] >= 1f;
        private int WallBits => (int)Projectile.ai[0] - 1;
        private int WallIndex => WallBits >> 2;
        private bool OpenAbove => (WallBits & 1) != 0;
        private bool OpenBelow => (WallBits & 2) != 0;
        private bool IsCrest => WallIndex == King_crab.TideWallCount - 1;
        private bool OnGround => WallIndex == 0;
        private int Sink => IsWall ? WallSinkTicks : SinkTicks;

        // Возраст считаем сами: жизнь вала задаётся снаружи (ai[1]), и от timeLeft его не вывести
        private float Age => Projectile.localAI[0];

        public override string Texture => "SoA/Content/NPCs/Bosses/KingCrab/KingCrabWave";

        public override void SetStaticDefaults()
        {
            Main.projFrames[Type] = 4;
            ProjectileID.Sets.TrailCacheLength[Type] = 6;
            ProjectileID.Sets.TrailingMode[Type] = 0;
        }

        public override void SetDefaults()
        {
            Projectile.width = 40;
            Projectile.height = 56;
            Projectile.hostile = true;
            Projectile.friendly = false;
            Projectile.tileCollide = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = Lifetime;
        }

        public override void AI()
        {
            // Длина хода задана — жизнь под неё: ход и оседание в конце
            if (Age == 0f && Projectile.ai[1] > 0f)
                Projectile.timeLeft = (int)Projectile.ai[1] + Sink;
            Projectile.localAI[0]++;

            if (IsWall)
            {
                Projectile.tileCollide = false;
                WallAI();
                return;
            }
            Projectile.velocity.Y += 0.5f; // прижимаем вал к земле

            if (++Projectile.frameCounter >= FrameTicks)
            {
                Projectile.frameCounter = 0;
                Projectile.frame = (Projectile.frame + 1) % Main.projFrames[Type];
            }

            Projectile.spriteDirection = Projectile.velocity.X >= 0f ? 1 : -1;
            Lighting.AddLight(Projectile.Center, 0.15f, 0.3f, 0.45f);

            if (Main.netMode != NetmodeID.Server)
            {
                // Брызги с гребня и пена у подножия
                if (Main.rand.NextBool(2))
                {
                    Dust spray = Dust.NewDustDirect(Projectile.position, Projectile.width, 12, DustID.Water);
                    spray.velocity = new Vector2(Projectile.velocity.X * 0.3f, -Main.rand.NextFloat(1.5f, 4f));
                    spray.noGravity = true;
                    spray.scale = Main.rand.NextFloat(1.1f, 1.6f);
                }
                if (Main.rand.NextBool(3))
                {
                    Dust foam = Dust.NewDustDirect(
                        Projectile.position + new Vector2(0f, Projectile.height - 10f), Projectile.width, 10, DustID.BreatheBubble);
                    foam.velocity *= 0.3f;
                    foam.noGravity = true;
                }
            }
        }

        // Ранит только выросший вал: пока он поднимается из грунта или оседает, картинка
        // ниже хитбокса — бить невидимой частью нечестно. Кусок стены — когда вода поднялась
        // выше его середины
        public override bool CanHitPlayer(Player target)
        {
            if (IsWall)
                return WallWaterTopY() < Projectile.Center.Y;
            return Age >= RiseTicks / 2 && Projectile.timeLeft > SinkTicks / 2;
        }

        // Грунт, из которого встала стена: центр нижнего вала. Его знает каждый вал по своему номеру
        private float WallGroundY => Projectile.Center.Y + WallIndex * King_crab.TideWallSpacing;

        // Выше этого Y воды нет: стена встаёт из грунта, в конце оседает сверху вниз.
        // Только от возраста — клиенты видят то же, что сервер
        private float WallWaterTopY()
        {
            float full = (King_crab.TideWallCount - 0.5f) * King_crab.TideWallSpacing + WallCrestPx;
            float rise = MathHelper.Clamp(Age / WallRiseTicks, 0f, 1f);
            rise = 1f - (1f - rise) * (1f - rise);
            float sink = MathHelper.Clamp(Projectile.timeLeft / (float)WallSinkTicks, 0f, 1f);
            return WallGroundY - full * rise * sink;
        }

        private int WallDir => Projectile.velocity.X >= 0f ? 1 : -1;
        private float WallFrontX => Projectile.Center.X + WallDir * Projectile.width * 0.5f;
        private float ChunkTop => Projectile.Center.Y - King_crab.TideWallSpacing * 0.5f;
        private float ChunkBottom => OnGround ? Projectile.Center.Y + 2f : Projectile.Center.Y + King_crab.TideWallSpacing * 0.5f;

        private void WallAI()
        {
            float waterTop = WallWaterTopY();
            bool risen = waterTop < Projectile.Center.Y;
            Lighting.AddLight(Projectile.Center, 0.12f, 0.28f, 0.42f);
            if (!risen || Main.netMode == NetmodeID.Server)
                return;

            int dir = WallDir;
            float frontX = WallFrontX;
            float top = Math.Max(ChunkTop, waterTop);

            // Брызги срываются с переднего края: капли летят вперёд и вверх, стена «дышит» пеной
            if (Main.rand.NextBool(2))
            {
                Vector2 at = new(frontX, Main.rand.NextFloat(top, ChunkBottom));
                SoAParticles.SpawnDroplet(at, new Vector2(dir * Main.rand.NextFloat(1.5f, 5f), -Main.rand.NextFloat(0.5f, 3.5f)),
                    King_crab.FoamRim * Main.rand.NextFloat(0.7f, 1f), Main.rand.NextBool(4) ? 4f : 2f, Main.rand.Next(16, 30));
            }

            // Гребень: вода рвётся вверх и назад — шлейф брызг над стеной
            if (IsCrest)
            {
                for (int i = 0; i < 2; i++)
                {
                    Vector2 at = new(frontX - dir * Main.rand.NextFloat(0f, WallThickness), top - 8f);
                    SoAParticles.SpawnDroplet(at, new Vector2(-dir * Main.rand.NextFloat(0.5f, 3.5f), -Main.rand.NextFloat(2f, 6f)),
                        King_crab.FoamCore * Main.rand.NextFloat(0.7f, 1f), Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(22, 40));
                }
                if (Main.rand.NextBool(5))
                    SoAParticles.SpawnPuff(new Vector2(frontX - dir * 30f, top - 14f), new Vector2(-dir * 1.2f, -0.6f), new Color(214, 240, 255), 2, 0.7f, 30);
            }

            // Брешь — воздушный карман: из кромок выбиваются пузыри, кромки светятся
            bool gapAbove = OpenAbove && !IsCrest;
            if (gapAbove || OpenBelow)
            {
                Lighting.AddLight(new Vector2(frontX - dir * WallThickness * 0.5f, gapAbove ? top - 20f : ChunkBottom + 20f), 0.2f, 0.45f, 0.55f);
                if (Main.rand.NextBool(3))
                {
                    float y = gapAbove && (!OpenBelow || Main.rand.NextBool()) ? top - 2f : ChunkBottom + 2f;
                    Vector2 at = new(frontX - dir * Main.rand.NextFloat(4f, WallThickness - 6f), y);
                    Dust bubble = Dust.NewDustPerfect(at, DustID.BreatheBubble, new Vector2(Main.rand.NextFloatDirection() * 0.6f, -Main.rand.NextFloat(0.3f, 1.2f)));
                    bubble.noGravity = true;
                    bubble.scale = Main.rand.NextFloat(0.8f, 1.2f);
                }
            }

            // Нижний вал кипит у грунта
            if (OnGround && Main.rand.NextBool(2))
            {
                Vector2 at = new(frontX - dir * Main.rand.NextFloat(0f, WallThickness), ChunkBottom - 4f);
                Dust foam = Dust.NewDustPerfect(at, DustID.BreatheBubble, new Vector2(dir * Main.rand.NextFloat(0.5f, 2f), -Main.rand.NextFloat(0.2f, 1f)));
                foam.noGravity = true;
            }
            // Белая вода у подножия: пенный бурун катится перед стеной и остаётся за ней
            if (OnGround && Projectile.timeLeft % 3 == 0)
            {
                SoAParticles.SpawnPuff(new Vector2(frontX + dir * Main.rand.NextFloat(-6f, 18f), ChunkBottom - 14f),
                    new Vector2(dir * Main.rand.NextFloat(1.5f, 4f), -Main.rand.NextFloat(0.2f, 1f)), new Color(222, 244, 255), Main.rand.NextBool(3) ? 4 : 2, 0.85f, 26, drag: 0.92f);
                for (int i = 0; i < 2; i++)
                    SoAParticles.SpawnDroplet(new Vector2(frontX, ChunkBottom - 6f), new Vector2(dir * Main.rand.NextFloat(2f, 7f), -Main.rand.NextFloat(2f, 7f)),
                        King_crab.FoamCore * Main.rand.NextFloat(0.7f, 1f), 2f, Main.rand.Next(16, 28));
            }
        }

        // Достал игрока — атака короля засчитана, оглушения за промах не будет
        public override void OnHitPlayer(Player target, Player.HurtInfo info) => King_crab.ReportAttackLanded((int)Projectile.ai[2]);

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            // Упёрся в невысокий уступ — взбирается; в настоящую стену — гаснет;
            // коснулся пола — продолжает катиться
            if (Projectile.velocity.X != oldVelocity.X)
                return !SoAPhysics.TryStepUp(Projectile, oldVelocity, MaxStepUp);
            Projectile.velocity.Y = 0f;
            return false;
        }

        public override void OnKill(int timeLeft)
        {
            // Стена к концу уже осела — на пустом месте брызгам взяться неоткуда
            if (Main.netMode == NetmodeID.Server || IsWall)
                return;
            for (int i = 0; i < 10; i++)
            {
                Dust d = Dust.NewDustDirect(Projectile.position, Projectile.width, Projectile.height, DustID.Water);
                d.velocity = new Vector2(Main.rand.NextFloatDirection() * 2f, -Main.rand.NextFloat(1f, 4f));
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(1.2f, 1.8f);
            }
        }

        public override Color? GetAlpha(Color lightColor)
        {
            return new Color(200, 230, 255, 180);
        }

        // Низ спрайта на низ хитбокса: гребень возвышается над «телом» волны.
        // Кадры спрайта пока одинаковые, поэтому жизнь вала даёт отрисовка: растёт из грунта,
        // дышит гребнем, клонится вперёд по ходу, тянет за собой след и пену, оседает в конце
        public override bool PreDraw(ref Color lightColor)
        {
            if (IsWall)
            {
                DrawWall();
                return false;
            }

            Texture2D tex = TextureAssets.Projectile[Type].Value;
            int frameHeight = tex.Height / Main.projFrames[Type];
            Rectangle frame = new(0, frameHeight * Projectile.frame, tex.Width, frameHeight);
            SpriteEffects fx = Projectile.spriteDirection >= 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
            Vector2 origin = new(tex.Width / 2f, frameHeight);

            float age = Age;
            float rise = MathHelper.Clamp(age / RiseTicks, 0f, 1f);
            float sink = MathHelper.Clamp(Projectile.timeLeft / (float)SinkTicks, 0f, 1f);
            float height = (1f - (1f - rise) * (1f - rise)) * sink;
            float breathe = 1f + 0.06f * (float)Math.Sin(age * 0.35f);
            Vector2 scale = new Vector2(1.08f - 0.08f * height, height * breathe); // низкий вал шире
            float lean = Projectile.spriteDirection * 0.07f * (float)Math.Sin(age * 0.2f + 1f);
            Color body = Projectile.GetAlpha(lightColor);

            // След: вал оставляет за собой гаснущие копии — скорость читается без пыли
            for (int i = TrailCopies; i >= 1; i--)
            {
                Vector2 old = Projectile.oldPos[i * 2];
                if (old == Vector2.Zero)
                    continue;
                Vector2 oldBase = new Vector2(old.X + Projectile.width / 2f, old.Y + Projectile.height + 2f);
                Main.EntitySpriteDraw(tex, oldBase - Main.screenPosition, frame, body * (0.25f / i),
                    lean, origin, scale * (1f - 0.08f * i), fx, 0);
            }

            Vector2 basePos = new Vector2(Projectile.Center.X, Projectile.position.Y + Projectile.height + 2f);
            Main.EntitySpriteDraw(tex, basePos - Main.screenPosition, frame, body, lean, origin, scale, fx, 0);

            // Пена: свечение на гребне (передняя кромка) и полоса у подножия
            SoAVfx.BeginAdditive(Main.spriteBatch);
            float foamPulse = 0.75f + 0.25f * (float)Math.Sin(age * 0.5f);
            Color crest = FoamColor * (0.45f * foamPulse * height);
            crest.A = 0;
            Vector2 crestPos = basePos + new Vector2(Projectile.spriteDirection * tex.Width * 0.18f, -frameHeight * 0.8f * scale.Y);
            SoAVfx.DrawTintedGlow(Main.spriteBatch, crestPos, new Vector2(34f, 24f) * scale.Y, crest);
            Color foot = FoamColor * (0.35f * height);
            foot.A = 0;
            SoAVfx.DrawTintedGlow(Main.spriteBatch, basePos - new Vector2(0f, 4f), new Vector2(tex.Width * 1.3f, 14f), foot);
            SoAVfx.EndAdditive(Main.spriteBatch);
            return false;
        }

        // Кусок завесы: от верха до низа своего шага стены (верхний — с гребнем, нижний — до грунта),
        // по ширине — с запасом под наклон, рваную спину и брызги
        private void DrawWall()
        {
            float waterTop = WallWaterTopY();
            float chunkTop = ChunkTop, chunkBottom = ChunkBottom;
            if (waterTop >= chunkBottom)
                return;

            int dir = WallDir;
            float frontX = WallFrontX;
            float quadTop = chunkTop - (IsCrest ? WallCrestPx + 20f : 8f);
            float quadBottom = chunkBottom + (OpenBelow ? 22f : 6f);
            float f1 = frontX + dir * (quadTop - Projectile.Center.Y) * WallSlant;
            float f2 = frontX + dir * (quadBottom - Projectile.Center.Y) * WallSlant;
            float behind = WallThickness + WallWakePx + 16f;
            float ahead = IsCrest ? 24f : 10f; // гребень нависает вперёд
            float left = dir > 0 ? Math.Min(f1, f2) - behind : Math.Min(f1, f2) - ahead;
            float right = dir > 0 ? Math.Max(f1, f2) + ahead : Math.Max(f1, f2) + behind;

            // По сетке мира в 2 px: иначе пиксели завесы дрожат на ходу
            Vector2 topLeft = new(MathF.Floor(left / 2f) * 2f, MathF.Floor(quadTop / 2f) * 2f);
            Vector2 size = new(MathF.Ceiling((right - topLeft.X) / 2f) * 2f, MathF.Ceiling((quadBottom - topLeft.Y) / 2f) * 2f);

            Color world = Lighting.GetColor((int)(Projectile.Center.X / 16f), (int)(Projectile.Center.Y / 16f));
            Vector3 light = Vector3.Min(Vector3.Max(world.ToVector3() * 1.15f, new Vector3(0.35f)), Vector3.One);

            SpriteBatch sb = Main.spriteBatch;
            SoAVfx.BeginPixelImmediate(sb);
            MiscShaderData shader = GameShaders.Misc["SoA:TideCurtain"];
            shader.UseOpacity(1f);
            shader.Shader.Parameters["uSizePx"]?.SetValue(size);
            shader.Shader.Parameters["uWorldTL"]?.SetValue(topLeft);
            shader.Shader.Parameters["uFront"]?.SetValue(new Vector4(frontX, Projectile.Center.Y, dir, WallSlant));
            shader.Shader.Parameters["uSpan"]?.SetValue(new Vector4(chunkTop, chunkBottom, WallThickness, waterTop));
            shader.Shader.Parameters["uEdges"]?.SetValue(new Vector4(OpenAbove ? 1f : 0f, OpenBelow ? 1f : 0f,
                IsCrest ? 1f : 0f, OnGround ? 1f : 0f));
            shader.Shader.Parameters["uLight"]?.SetValue(light);
            shader.Apply();
            SoAVfx.BindNoise();
            Texture2D quad = SoAVfx.Quad;
            Main.EntitySpriteDraw(quad, topLeft - Main.screenPosition, null, Color.White, 0f, Vector2.Zero,
                size / quad.Size(), SpriteEffects.None, 0);
            SoAVfx.EndPixelBatch(sb);
            Main.graphics.GraphicsDevice.Textures[1] = null;

            // Брешь светится изнутри: воздух в толще воды — единственный просвет, его видно издалека
            bool gapAbove = OpenAbove && !IsCrest;
            if (!gapAbove && !OpenBelow)
                return;
            float pulse = 0.8f + 0.2f * MathF.Sin(Age * 0.15f);
            Color glow = new Color(150, 235, 255) * (0.32f * pulse);
            glow.A = 0;
            // Середина толщи на высоте y — вдоль наклона переднего края
            Vector2 Mid(float y) => new(frontX + dir * ((y - Projectile.Center.Y) * WallSlant - WallThickness * 0.5f), y);
            Vector2 glowSize = new(WallThickness * 1.8f, WallGapGlowPx);
            SoAVfx.BeginAdditive(sb);
            if (gapAbove && waterTop < chunkTop)
                SoAVfx.DrawTintedGlow(sb, Mid(chunkTop - WallGapGlowPx * 0.4f), glowSize, glow);
            if (OpenBelow)
                SoAVfx.DrawTintedGlow(sb, Mid(chunkBottom + WallGapGlowPx * 0.4f), glowSize, glow);
            SoAVfx.EndAdditive(sb);
        }
    }
}
