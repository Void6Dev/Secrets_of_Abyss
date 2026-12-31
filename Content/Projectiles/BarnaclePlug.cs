using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.Projectiles
{
    // Известковая пробка балянуса-пушкаря: летит дугой. На воздухе падает с обычной тяжестью,
    // в воде вязнет — тормозит и опускается медленно. О тайл или игрока рассыпается крошкой.
    // Прицел (Aim) прогоняет полёт той же физикой (Step), поэтому попадает и с потолка, и через воду
    public class BarnaclePlug : ModProjectile
    {
        private const int Size = 12;
        private const float AirGravity = 0.22f;
        private const float WaterGravity = 0.07f;
        private const float WaterDrag = 0.975f;
        private const float MaxFall = 12f;

        public override void SetDefaults()
        {
            Projectile.width = Size;
            Projectile.height = Size;
            Projectile.hostile = true;
            Projectile.friendly = false;
            Projectile.tileCollide = true;
            Projectile.ignoreWater = true;   // скорость в воде задаёт Step
            Projectile.penetrate = 1;
            Projectile.timeLeft = 300;
            Projectile.aiStyle = -1;
        }

        // С ignoreWater игра Projectile.wet не ставит: воду спрашиваем сами
        private static bool InWater(Vector2 center) => Collision.WetCollision(center - new Vector2(Size / 2f), Size, Size);

        // Один тик полёта; одинаков для снаряда и для прицела
        internal static Vector2 Step(Vector2 center, Vector2 velocity)
        {
            if (InWater(center))
            {
                velocity *= WaterDrag;
                velocity.Y += WaterGravity;
            }
            else
            {
                velocity.Y += AirGravity;
            }
            if (velocity.Y > MaxFall)
                velocity.Y = MaxFall;
            return velocity;
        }

        private const float Cone = 1.3f;            // полуугол обстрела вокруг нормали
        private const float AngleStep = 0.065f;
        private const float SpeedStep = 1.3f;

        // Прогоняет броски, пока держит лучший: тот, что проходит ближе всего к цели,
        // при почти равных — более быстрый полёт
        private struct Shot
        {
            public float Angle, Speed, Score, Miss;
            public int Ticks;

            public Vector2 Velocity => Angle.ToRotationVector2() * Speed;

            public void Search(Vector2 from, Vector2 target, float a0, float a1, float aStep, float s0, float s1, float sStep)
            {
                for (float a = a0; a <= a1; a += aStep)
                {
                    for (float speed = s0; speed <= s1; speed += sStep)
                    {
                        float score = Simulate(from, a.ToRotationVector2() * speed, target, out float miss, out int ticks);
                        if (score >= Score)
                            continue;
                        (Angle, Speed, Score, Miss, Ticks) = (a, speed, score, miss, ticks);
                    }
                }
            }
        }

        // Перебор в конусе вокруг нормали, потом точнее вокруг лучшего. flight — сколько тиков лететь до цели
        internal static Vector2 Aim(Vector2 from, Vector2 target, Vector2 normal, float maxSpeed, out int flight)
        {
            float middle = normal.ToRotation();
            Shot best = new() { Angle = middle, Speed = 8f, Score = float.MaxValue };
            best.Search(from, target, middle - Cone, middle + Cone, AngleStep, maxSpeed - SpeedRange, maxSpeed, SpeedStep);
            best.Search(from, target, best.Angle - AngleStep, best.Angle + AngleStep, 0.0125f,
                best.Speed - SpeedStep, Math.Min(maxSpeed, best.Speed + SpeedStep), 0.26f);
            flight = best.Ticks;
            return best.Velocity;
        }

        // Есть ли бросок, который пройдёт у цели не дальше miss px. Перебор вчетверо грубее: зовут часто
        internal static bool CanReach(Vector2 from, Vector2 target, Vector2 normal, float maxSpeed, float miss)
        {
            float middle = normal.ToRotation();
            Shot best = new() { Score = float.MaxValue, Miss = float.MaxValue };
            best.Search(from, target, middle - Cone, middle + Cone, AngleStep * 2f, maxSpeed - SpeedRange, maxSpeed, SpeedStep * 2f);
            return best.Miss <= miss;
        }

        internal const float PlugSpeed = 12f;
        internal const float AngrySpeed = 18f;      // встревоженная колония достаёт дальше
        private const float SpeedRange = 6.5f;      // насколько слабее может быть бросок

        private static float Simulate(Vector2 p, Vector2 v, Vector2 target, out float closest, out int when)
        {
            closest = float.MaxValue;
            when = 0;
            for (int t = 1; t <= 150; t++)
            {
                v = Step(p, v);
                p += v;
                float d = Vector2.Distance(p, target);
                if (d < closest)
                {
                    closest = d;
                    when = t;
                }
                if (t > 3 && Collision.SolidCollision(p - new Vector2(Size / 2f), Size, Size))
                    break;
                if (v.Y > 0f && p.Y > target.Y + 240f)
                    break;
            }
            return Math.Max(closest, 6f) + when * 0.05f;
        }

        private static readonly Color Lime = new(226, 218, 198);
        private static readonly Color LimeShade = new(168, 156, 148);
        private static readonly Color BubbleColor = new(190, 220, 245);

        private bool _wasWet;
        private bool _hitTile;

        public override void AI()
        {
            Projectile.velocity = Step(Projectile.Center, Projectile.velocity);
            Projectile.rotation += Projectile.velocity.X * 0.05f + 0.05f;
            Projectile.localAI[0]++;
            if (Main.netMode != NetmodeID.Server)
                TrailFx();
        }

        // За пробкой тянется известковая муть; в воде ещё и пузыри, на воздухе — крошка
        private void TrailFx()
        {
            Vector2 at = Projectile.Center, back = -Projectile.velocity;
            bool wet = InWater(at);
            if (Projectile.localAI[0] > 1f && wet != _wasWet)
            {
                for (int i = 0; i < 10; i++)
                {
                    SoAParticles.SpawnDroplet(at, new Vector2(Projectile.velocity.X * Main.rand.NextFloat(0.1f, 0.5f) + Main.rand.NextFloat(-1f, 1f),
                        -Main.rand.NextFloat(1.5f, 4f)), BubbleColor);
                }
            }
            _wasWet = wet;

            if (Projectile.localAI[0] % 3 == 0)
                SoAParticles.SpawnPuff(at + back * 0.6f, back * 0.06f, Color.Lerp(Lime, LimeShade, Main.rand.NextFloat()), 1, 0.7f, 26);
            if (wet && Main.rand.NextBool(2))
                SoAParticles.SpawnBubble(at + Main.rand.NextVector2Circular(4f, 4f), back * 0.08f, Main.rand.NextFloat(2f, 3.5f), BubbleColor, 50);
            else if (!wet && Main.rand.NextBool(4))
                SoAParticles.SpawnGrain(at, back * 0.15f + Main.rand.NextVector2Circular(0.6f, 0.6f), Lime, 24);
        }

        // Враждебный снаряд сам о попадании не знает, пробка разбивается об игрока здесь
        public override void OnHitPlayer(Player target, Player.HurtInfo info) => Projectile.Kill();

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            _hitTile = true;
            Projectile.velocity = oldVelocity;
            return true;
        }

        public override void OnKill(int timeLeft)
        {
            SoundEngine.PlaySound(SoundID.Dig with { Pitch = 0.5f, Volume = 0.6f }, Projectile.Center);
            if (Main.netMode == NetmodeID.Server)
                return;

            Vector2 at = Projectile.Center, forward = Projectile.velocity.SafeNormalize(Vector2.UnitY);
            bool wet = InWater(at);
            SoAImpactFx.Burst(at, 38f, Color.White, Lime, 7);
            SoundEngine.PlaySound(SoundID.Item50 with { Pitch = 0.4f, Volume = 0.35f }, at);
            for (int i = 0; i < 3; i++)
                SoAParticles.SpawnPuff(at, -forward * 0.5f + Main.rand.NextVector2Circular(1f, 1f), Color.Lerp(Lime, LimeShade, i / 2f), 2, 0.8f, 34);
            for (int i = 0; i < 7; i++)
            {
                Vector2 away = (-forward).RotatedByRandom(1.3f) * Main.rand.NextFloat(1.2f, 4f);
                SoAParticles.SpawnShard(at, away, Color.Lerp(Lime, Color.White, Main.rand.NextFloat(0.6f)), Main.rand.NextBool(3) ? 5f : 3.5f, 44);
                SoAParticles.SpawnGrain(at, away.RotatedByRandom(0.6f) * 0.8f, i % 2 == 0 ? Lime : LimeShade);
                if (wet)
                    SoAParticles.SpawnBubble(at, away * 0.5f, Main.rand.NextFloat(2f, 4f), BubbleColor, 60);
            }
            if (_hitTile)
            {
                Point tile = (at + forward * 12f).ToTileCoordinates();
                SoAParticles.SpawnTileCrack(tile.X, tile.Y, 0, 120);
            }
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            Vector2 at = (Projectile.Center - Main.screenPosition).Floor();
            // Смаз: два бледных следа позади, на полной скорости
            float smear = MathHelper.Clamp(Projectile.velocity.Length() / 9f, 0f, 1f);
            for (int i = 2; i >= 1; i--)
            {
                Main.EntitySpriteDraw(tex, at - Projectile.velocity * (0.7f * i), null, lightColor * (0.34f / i * smear), Projectile.rotation,
                    tex.Size() / 2f, 1f - 0.15f * i, SpriteEffects.None, 0);
            }
            Main.EntitySpriteDraw(tex, at, null, lightColor, Projectile.rotation, tex.Size() / 2f, 1f, SpriteEffects.None, 0);
            return false;
        }
    }
}
