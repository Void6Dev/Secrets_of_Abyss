using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Utils;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Content.Projectiles
{
    // Водяной вал Короля-краба. Режимы через ai[0]:
    //   0 — бежит по земле (Tsunami Clap): прижат к полу, гаснет об стены. Рисуется спрайтом
    //   Tamed — та же волна, но слушается игрока с короной (King_crab.CrownWar.cs): бьёт короля
    //   ≥ 1 — кусок приливной стены (Tide Call): летит по прямой сквозь тайлы. Код из WallCode:
    //       номер вала снизу, есть ли над/под ним брешь и где она. Волну рисует шейдер SoADev:TideCurtain
    //       одним квадом от верхнего вала, спрайт не нужен
    // ai[1] > 0 — сколько тиков вал идёт, потом оседает (вал за рывком — короче, стена прилива —
    // длиннее, через всю арену); 0 — стандартная жизнь Lifetime
    public class KingCrabWave : ModProjectile
    {
        public const float Tamed = -1f;
        private const int TamedHitCooldown = 60;
        private static readonly Vector3 TamedTint = new(1.25f, 1.1f, 0.6f); // черновик: золото короны

        private const int FrameCount = 16;    // лист KingCrabWave.png, кадры друг под другом
        private const int FrameTicks = 6;
        private const float MaxStepUp = 36f; // вал по грунту взбирается на уступ до двух блоков
        private const int Lifetime = 240;
        private const int RiseTicks = 10;     // вал вырастает из грунта, а не появляется готовым
        private const int SinkTicks = 16;     // и оседает в конце, а не исчезает
        private const int HitCenterArtX = 104; // px кадра над центром хитбокса: гребень, волна смотрит вправо

        // Приливная стена. Верхний вал отстаёт от нижнего на WallLag px — передний край наклонён;
        // шейдер продолжает этот наклон внутри куска, и ступенек между валами нет
        public const float WallLag = King_crab.TideWallSpeed * 2f;
        private const float WallSlant = WallLag / King_crab.TideWallSpacing;
        private const float WallThickness = 46f;   // толща завесы; хитбокс 40 + рваная спина
        private const int WallRiseTicks = 30;      // стена встаёт из грунта снизу вверх
        private const int WallSinkTicks = 24;      // и оседает сверху вниз
        private const int WallRushTicks = 60;      // гул идущей стены: следующий ложится поверх хвоста прошлого
        private const float WallCrestPx = 30f;     // гребень и брызги над верхним валом
        private const float WallBackPx = 210f;     // = BackPx в TideCurtain.fx: спина волны за толщей
        private const float WallLipPx = 110f;      // насколько губа гребня выходит вперёд кромки
        private const int WallDrawFluff = 1200;    // гребень за краем экрана всё равно рисует волну целиком

        // gap — нижний вал бреши: волну целиком рисует гребень, и он обязан знать, где в ней проход
        private const int WallGapShift = 5; // младшие биты: 2 на соседство с брешью, 3 на номер вала
        public static float WallCode(int index, bool openAbove, bool openBelow, int gap)
            => 1 + (openAbove ? 1 : 0) + (openBelow ? 2 : 0) + (index << 2) + (gap << WallGapShift);

        private bool IsWall => Projectile.ai[0] >= 1f;
        private bool IsTamed => Projectile.ai[0] == Tamed;
        private int WallBits => (int)Projectile.ai[0] - 1;
        private int WallIndex => (WallBits >> 2) & 7;
        private int WallGap => WallBits >> WallGapShift;
        private bool OpenAbove => (WallBits & 1) != 0;
        private bool OpenBelow => (WallBits & 2) != 0;
        private bool IsCrest => WallIndex == King_crab.TideWallCount - 1;
        private bool OnGround => WallIndex == 0;
        private int Sink => IsWall ? WallSinkTicks : SinkTicks;

        // Осесть сейчас, не докатившись (King_crab.TideTaken.cs)
        internal void Calm() => Projectile.timeLeft = Math.Min(Projectile.timeLeft, Sink);

        // Возраст считаем сами: жизнь вала задаётся снаружи (ai[1]), и от timeLeft его не вывести
        private float Age => Projectile.localAI[0];
        private bool Stopped => Projectile.localAI[1] != 0f;

        public override string Texture => "SoADev/Content/NPCs/Bosses/KingCrab/KingCrabWave";

        public override void SetStaticDefaults()
        {
            Main.projFrames[Type] = FrameCount;
            ProjectileID.Sets.DrawScreenCheckFluff[Type] = WallDrawFluff;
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
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = TamedHitCooldown;
        }

        public override void AI()
        {
            // Длина хода задана — жизнь под неё: ход и оседание в конце
            if (Age == 0f && Projectile.ai[1] > 0f)
                Projectile.timeLeft = (int)Projectile.ai[1] + Sink;
            Projectile.localAI[0]++;
            Projectile.hostile = !IsTamed;
            Projectile.friendly = IsTamed;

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
            return GroundWaveHurts;
        }

        private bool GroundWaveHurts => !Stopped && Age >= RiseTicks / 2 && Projectile.timeLeft > SinkTicks / 2;

        public override bool? CanHitNPC(NPC target)
            => IsTamed && GroundWaveHurts && target.ModNPC is King_crab ? null : false;

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
            => (target.ModNPC as King_crab)?.OnTamedWaveHit(Projectile.spriteDirection);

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
            if (OnGround && Main.netMode != NetmodeID.Server && Age % WallRushTicks == 1f && Projectile.timeLeft > WallSinkTicks)
                SoundEngine.PlaySound(CrabSounds.KingWaveRush with { Volume = 0.75f, Pitch = -0.2f }, new Vector2(WallFrontX, WallGroundY - WallCrestPx));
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
                    SoAParticles.SpawnCloud(new Vector2(frontX - dir * 30f, top - 14f), new Vector2(-dir * 1.2f, -0.6f), new Color(214, 240, 255), 2, 0.7f, 30);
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
                int cell = Main.rand.NextBool(3) ? 4 : 2;
                SoAParticles.SpawnCloud(new Vector2(frontX + dir * Main.rand.NextFloat(-6f, 18f), ChunkBottom - cell * SoAParticles.PuffLift),
                    new Vector2(dir * Main.rand.NextFloat(1.5f, 4f), -Main.rand.NextFloat(0.2f, 1f)), new Color(222, 244, 255), cell, 0.85f, 26, drag: 0.92f);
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
            {
                if (!Stopped && SoAPhysics.TryStepUp(Projectile, oldVelocity, MaxStepUp))
                    return false;
                if (!Stopped)
                    SplashSound();
                Projectile.localAI[1] = 1f; // упёрся: оседает на месте и больше не ранит
                Calm();
                if (Projectile.velocity.X * oldVelocity.X <= 0f)
                    Projectile.velocity.X = Math.Sign(oldVelocity.X) * 0.02f; // при нуле спрайт развернулся бы вправо
                return false;
            }
            Projectile.velocity.Y = 0f;
            return false;
        }

        private void SplashSound()
            => SoundEngine.PlaySound(SoundID.SplashWeak with { Volume = 0.6f, Pitch = -0.3f, PitchVariance = 0.15f, MaxInstances = 2 }, Projectile.Center);

        public override void OnKill(int timeLeft)
        {
            // Стена к концу уже осела — на пустом месте брызгам взяться неоткуда
            if (Main.netMode == NetmodeID.Server || IsWall)
                return;
            if (!Stopped)
                SplashSound();
            for (int i = 0; i < 10; i++)
            {
                Dust d = Dust.NewDustDirect(Projectile.position, Projectile.width, Projectile.height, DustID.Water);
                d.velocity = new Vector2(Main.rand.NextFloatDirection() * 2f, -Main.rand.NextFloat(1f, 4f));
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(1.2f, 1.8f);
            }
        }

        // Вода темнеет вместе с миром, но на тёмном небе шторма обязана читаться
        private Vector3 WaterLight()
        {
            Color world = Lighting.GetColor((int)(Projectile.Center.X / 16f), (int)(Projectile.Center.Y / 16f));
            return Vector3.Min(Vector3.Max(world.ToVector3() * 1.15f, new Vector3(0.35f)), Vector3.One);
        }

        // Вал-клешня: губа волны и нижний гребень смыкаются клешнёй. Ранит гребень, хвост и пена шире хитбокса.
        // Из грунта встаёт и в него оседает срезом по линии земли — пиксели 2x2 не тянутся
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
            bool right = Projectile.spriteDirection >= 0;

            float rise = MathHelper.Clamp(Age / RiseTicks, 0f, 1f);
            float sink = MathHelper.Clamp(Projectile.timeLeft / (float)SinkTicks, 0f, 1f);
            float height = (1f - (1f - rise) * (1f - rise)) * sink;
            int shown = (int)(frameHeight * height / 2f) * 2;
            if (shown <= 0)
                return false;
            frame.Height = shown;

            Vector2 ground = new(Projectile.Center.X, Projectile.position.Y + Projectile.height + 2f);
            Vector2 origin = new(right ? HitCenterArtX : tex.Width - HitCenterArtX, shown);
            Main.EntitySpriteDraw(tex, (ground - Main.screenPosition).Floor(), frame, new Color(IsTamed ? WaterLight() * TamedTint : WaterLight()), 0f, origin, 1f,
                right ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 0);
            return false;
        }

        // Вся волна одним квадом: рисует её верхний вал, остальные только ранят. Так у гребня, спины
        // и бреши общий силуэт, а между валами нет стыков
        private void DrawWall()
        {
            if (!IsCrest)
                return;
            float ground = WallGroundY + 2f;
            float height = ground - WallWaterTopY();
            if (height < 8f)
                return;

            int dir = WallDir;
            float groundFrontX = WallFrontX + dir * WallIndex * WallLag; // верхние валы отстают — кромка у грунта впереди
            float behind = WallThickness + WallBackPx + height * WallSlant + 30f;
            float left = groundFrontX - (dir > 0 ? behind : WallLipPx);
            float right = groundFrontX + (dir > 0 ? WallLipPx : behind);
            float top = ground - height - WallCrestPx - 24f;

            // По сетке мира в 2 px: иначе пиксели волны дрожат на ходу
            Vector2 topLeft = new(MathF.Floor(left / 2f) * 2f, MathF.Floor(top / 2f) * 2f);
            Vector2 size = new(MathF.Ceiling((right - topLeft.X) / 2f) * 2f, MathF.Ceiling((ground - topLeft.Y) / 2f) * 2f);
            float spacing = King_crab.TideWallSpacing;

            SpriteBatch sb = Main.spriteBatch;
            SoAVfx.BeginPixelImmediate(sb);
            MiscShaderData shader = GameShaders.Misc["SoADev:TideCurtain"];
            shader.UseOpacity(1f);
            shader.Shader.Parameters["uSizePx"]?.SetValue(size);
            shader.Shader.Parameters["uWorldTL"]?.SetValue(topLeft);
            shader.Shader.Parameters["uFront"]?.SetValue(new Vector4(groundFrontX, ground, dir, WallSlant));
            shader.Shader.Parameters["uSpan"]?.SetValue(new Vector4(height,
                (WallGap - 0.5f) * spacing, (WallGap + King_crab.TideGapWidth - 0.5f) * spacing, WallThickness));
            shader.Shader.Parameters["uLight"]?.SetValue(WaterLight());
            shader.Apply();
            SoAVfx.BindNoise();
            Texture2D quad = SoAVfx.Quad;
            Main.EntitySpriteDraw(quad, topLeft - Main.screenPosition, null, Color.White, 0f, Vector2.Zero,
                size / quad.Size(), SpriteEffects.None, 0);
            SoAVfx.EndPixelBatch(sb);
            Main.graphics.GraphicsDevice.Textures[1] = null;
        }
    }
}
