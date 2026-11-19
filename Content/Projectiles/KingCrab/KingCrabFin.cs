using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Content.NPCs.Bosses.KingCrab;

namespace SoA.Content.Projectiles
{
    // ПЛАВНИК. Король ведёт клешню в толще песка, и над грунтом идёт только острие — как плавник
    // по воде, режет поверхность по прямой. Её перепрыгивают (высота 60 px, прыжок 106: хватает
    // с запасом ~11 тиков) или уходят с полосы до того, как она придёт.
    //   1. Предупреждение (ai[0] тиков): полоса с заливкой по ходу удара, трещины идут вперёд
    //      и догоняют точку старта, песок собирается в буруне на старте.
    //   2. Ход: 12 px/тик. Бурун перед острием, борозда трещин за ним, звук рвущегося грунта.
    //   3. Конец полосы: щелчок, острие уходит в песок. Урона уже нет.
    // ai[0] — тиков предупреждения, ai[1] — длина полосы со знаком направления, ai[2] — метка атаки.
    public class KingCrabFin : ModProjectile
    {
        public const float Speed = 12f;
        public const int HitWidth = 56;
        public const int HitHeight = 60;

        private const int RiseTicks = 6;
        private const int SinkTicks = 16;
        // Острие над грунтом = 96 px × масштаб − глубина запястья: ровно высота хитбокса
        private const float WristDepthRaised = 49f;
        private const float WristDepthSunk = 128f;
        private const float ClawScale = 1.2f;
        private const float OpenAjar = 0.32f;
        private const float MaxStepPerTick = 32f; // перепад на тик: круче — упёрся и ушёл в песок

        public override string Texture => "SoA/Content/NPCs/Bosses/KingCrab/KingCrabClawTip";

        private float StartX { get => Projectile.localAI[1]; set => Projectile.localAI[1] = value; }
        private int WarnTicks => Math.Max(1, (int)Projectile.ai[0]);
        private float Length => Math.Abs(Projectile.ai[1]);
        private int Dir => Projectile.ai[1] >= 0f ? 1 : -1;
        private int RunTicks => (int)(Length / Speed);
        private int Age => (int)Projectile.localAI[0];
        private int RunAge => Age - WarnTicks;

        private float _groundY = float.NaN;
        private bool _stopped;
        private int _sinkAge = -1;
        private int _lastCrackTile;
        private Vector3 _tint = new(0.26f, 0.29f, 0.74f);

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
            Projectile.hide = true; // рисуется позади тайлов, как и клешня из песка
        }

        public override void AI()
        {
            Projectile.velocity = Vector2.Zero;
            Projectile.localAI[0]++;
            if (Age == 1)
            {
                StartX = Projectile.Center.X;
                _groundY = Projectile.Bottom.Y;
                _lastCrackTile = (int)(StartX / 16f);
                if (!Main.dedServ)
                    _tint = King_crab.GetGroundTint(new Vector2(StartX, _groundY - 8f));
            }

            if (_sinkAge >= 0)
            {
                if (++_sinkAge >= SinkTicks)
                    Projectile.Kill();
                return;
            }

            if (RunAge < 0)
            {
                if (!Main.dedServ)
                    WarnFx();
                return;
            }

            if (_stopped || RunAge >= RunTicks)
            {
                _sinkAge = 0;
                if (!Main.dedServ)
                    EndFx();
                return;
            }

            float x = StartX + Dir * Speed * RunAge;
            float ground = SurfaceAt(x, _groundY);
            if (float.IsNaN(ground) || Math.Abs(ground - _groundY) > MaxStepPerTick)
            {
                _stopped = true;
                return;
            }
            _groundY = ground;
            Projectile.Center = new Vector2(x, _groundY - HitHeight / 2f);

            if (!Main.dedServ)
                RunFx();
        }

        private static float SurfaceAt(float worldX, float nearY)
        {
            int tx = (int)(worldX / 16f);
            int from = (int)((nearY - 64f) / 16f);
            for (int ty = from; ty < from + 12; ty++)
            {
                Tile tile = Framing.GetTileSafely(tx, ty);
                if (tile.HasUnactuatedTile && (Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType]))
                    return ty * 16f;
            }
            return float.NaN;
        }

        // ---------- ЭФФЕКТЫ ----------

        private void WarnFx()
        {
            float t = Age / (float)WarnTicks;
            Color ground = new(_tint);
            Vector2 start = new(StartX, _groundY);

            if (Age == 1)
                SoundEngine.PlaySound(CrabSounds.GroundHeave with { Pitch = 0.1f, Volume = 0.6f }, start);

            // Трещины бегут от старта вперёд и заполняют полосу к концу предупреждения
            int reachTile = (int)((StartX + Dir * Length * Math.Min(1f, t * 1.05f)) / 16f);
            while (_lastCrackTile != reachTile)
            {
                _lastCrackTile += Dir;
                float y = SurfaceAt(_lastCrackTile * 16f + 8f, _groundY);
                if (!float.IsNaN(y))
                {
                    SoAParticles.SpawnTileCrack(_lastCrackTile, (int)(y / 16f), Main.rand.Next(2), 160);
                    if (Main.rand.NextBool(4))
                        SoAParticles.SpawnClod(new Vector2(_lastCrackTile * 16f + 8f, y - 4f),
                            new Vector2(Main.rand.NextFloatDirection(), -Main.rand.NextFloat(2f, 3.6f)),
                            new Color(ground.ToVector3() * 0.8f), 2f + 2f * Main.rand.Next(2), Main.rand.Next(20, 34));
                }
            }

            // На старте растёт бурун: тут выйдет острие
            if (t > 0.25f && Main.rand.NextFloat() < 0.5f)
            {
                SoAParticles.SpawnGrain(start + new Vector2(Main.rand.NextFloatDirection() * 22f, -2f),
                    new Vector2(Dir * Main.rand.NextFloat(0.3f, 1.5f), -Main.rand.NextFloat(1.5f, 5f * t + 1f)),
                    Color.Lerp(ground, Color.White, 0.2f), Main.rand.Next(20, 32));
            }
            if (t > 0.7f && Age % 7 == 0)
                SoundEngine.PlaySound(CrabSounds.GroundCrack with { Pitch = -0.2f + t * 0.4f, Volume = 0.35f }, start);
        }

        private void RunFx()
        {
            Color ground = new(_tint);
            Color pale = Color.Lerp(ground, Color.White, 0.22f);
            Vector2 front = Projectile.Center + new Vector2(Dir * HitWidth * 0.5f, HitHeight * 0.5f - 2f);

            if (RunAge == 0)
            {
                SoundEngine.PlaySound(CrabSounds.FinRip, front);
                ScreenShake.Punch(front, new Vector2(Dir, -0.6f).SafeNormalize(-Vector2.UnitY), 3.5f, 7f, 12, 1100f);
                SoAParticles.SpawnGlow(front - new Vector2(0f, 10f), Vector2.Zero, new Color(255, 240, 215) * 0.7f, 60f, 130f, 6);
                for (int i = 0; i < 14; i++)
                    SoAParticles.SpawnClod(front, new Vector2(Dir * Main.rand.NextFloat(2f, 6f), -Main.rand.NextFloat(4f, 10f)),
                        new Color(ground.ToVector3() * Main.rand.NextFloat(0.65f, 0.95f)), Main.rand.NextFloat(4f, 9f), Main.rand.Next(40, 70));
            }

            // Бурун перед острием: зерно летит вперёд и вверх, ком — реже
            for (int i = 0; i < 3; i++)
                SoAParticles.SpawnGrain(front, new Vector2(Dir * Main.rand.NextFloat(4f, 9f), -Main.rand.NextFloat(2f, 7f)), pale, Main.rand.Next(20, 34));
            if (Age % 3 == 0)
                SoAParticles.SpawnPuff(front - new Vector2(Dir * 26f, 14f), new Vector2(-Dir * 1.2f, -0.3f), ground, 2, 0.7f, 26);
            if (Age % 4 == 0)
                SoAParticles.SpawnClod(front, new Vector2(Dir * Main.rand.NextFloat(3f, 7f), -Main.rand.NextFloat(3f, 7f)),
                    new Color(ground.ToVector3() * 0.8f), Main.rand.NextFloat(4f, 8f), Main.rand.Next(34, 60));

            // Борозда: каждый блок под острием трескается глубже, чем в предупреждении, а за ним встаёт отвал
            int tile = (int)(Projectile.Center.X / 16f);
            if (tile != _lastCrackTile)
            {
                _lastCrackTile = tile;
                SoAParticles.SpawnTileCrack(tile, (int)(_groundY / 16f), 2 + Main.rand.Next(2), 220);
                if (tile % 3 == 0)
                    SoAParticles.SpawnHeave(Projectile.Center.X - Dir * 34f, _groundY, 48f, 10f, ground, 44, 0.12f);
            }
            if (Age % 9 == 0)
                SoundEngine.PlaySound(CrabSounds.FinGrind, Projectile.Center);
            Lighting.AddLight(front, 0.5f, 0.3f, 0.15f);
        }

        private void EndFx()
        {
            Color ground = new(_tint);
            Vector2 at = new(Projectile.Center.X, _groundY);
            SoundEngine.PlaySound(CrabSounds.FinSnap, at);
            for (int side = -1; side <= 1; side += 2)
                SoAParticles.SpawnPuff(at + new Vector2(side * 24f, -12f), new Vector2(side * 1.6f, -0.1f), ground, 2, 0.8f, 30, drag: 0.94f);
            for (int i = 0; i < 8; i++)
                SoAParticles.SpawnGrain(at + new Vector2(Main.rand.NextFloatDirection() * 18f, -4f),
                    new Vector2(Main.rand.NextFloatDirection() * 2f, -Main.rand.NextFloat(2f, 5f)), Color.Lerp(ground, Color.White, 0.2f), Main.rand.Next(20, 34));
        }

        // ---------- УРОН ----------

        private float Raise
        {
            get
            {
                if (_sinkAge >= 0)
                    return 1f - MathHelper.Clamp(_sinkAge / (float)SinkTicks, 0f, 1f);
                if (RunAge < 0)
                    return 0f;
                float t = MathHelper.Clamp(RunAge / (float)RiseTicks, 0f, 1f);
                return 1f - (1f - t) * (1f - t);
            }
        }

        public override bool CanHitPlayer(Player target) => RunAge >= 0 && _sinkAge < 0;

        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            int raised = (int)(HitHeight * Raise);
            if (raised <= 4)
                return false;
            Rectangle live = new(projHitbox.X, (int)_groundY - raised, projHitbox.Width, raised);
            return live.Intersects(targetHitbox);
        }

        public override void OnHitPlayer(Player target, Player.HurtInfo info) => King_crab.ReportAttackLanded((int)Projectile.ai[2]);

        // ---------- ОТРИСОВКА ----------

        public override void DrawBehind(int index, List<int> behindNPCsAndTiles, List<int> behindNPCs,
            List<int> behindProjectiles, List<int> overPlayers, List<int> overWiresUI)
            => behindNPCsAndTiles.Add(index);

        public override bool PreDraw(ref Color lightColor)
        {
            if (float.IsNaN(_groundY))
                return false;

            if (RunAge < 0)
            {
                float laneLength = Length + HitWidth;
                float centerX = StartX + Dir * (Length - HitWidth) * 0.5f;
                SoAVfx.BeginAlphaImmediate(Main.spriteBatch);
                SoAVfx.DrawDangerZone(Main.spriteBatch, new Vector2(centerX, _groundY), new Vector2(laneLength, HitHeight),
                    Age / (float)WarnTicks, 0.8f, style: SoAVfx.ZoneStyle.King, dir: Dir);
                SoAVfx.EndAdditive(Main.spriteBatch);
                return false;
            }

            // Остаток полосы — пока острие не прошло: видно, докуда оно ещё дойдёт
            float remaining = Length - Speed * RunAge;
            if (remaining > HitWidth && _sinkAge < 0)
            {
                SoAVfx.BeginAlphaImmediate(Main.spriteBatch);
                SoAVfx.DrawDangerZone(Main.spriteBatch, new Vector2(Projectile.Center.X + Dir * (HitWidth * 0.5f + remaining * 0.5f), _groundY),
                    new Vector2(remaining, HitHeight), 1f, 0.4f, style: SoAVfx.ZoneStyle.King, dir: Dir);
                SoAVfx.EndAdditive(Main.spriteBatch);
            }

            // Острие наклонено по ходу и покачивается: не плавает в воздухе, а режет грунт
            float raise = Raise;
            float wobble = 0.05f * (float)Math.Sin(Age * 0.7f);
            float lean = Dir * 0.32f + wobble;
            Vector2 wrist = new(Projectile.Center.X - Dir * 22f, _groundY + MathHelper.Lerp(WristDepthSunk, WristDepthRaised, raise));
            Color color = Lighting.GetColor((int)(Projectile.Center.X / 16f), (int)(_groundY / 16f) - 1);
            KingCrabSandClaw.DrawPincer(wrist, KingCrabSandClaw.AxisRotation(OpenAjar, Dir < 0) + lean, OpenAjar, new Vector2(ClawScale), Dir < 0, color, _groundY);
            return false;
        }
    }
}
