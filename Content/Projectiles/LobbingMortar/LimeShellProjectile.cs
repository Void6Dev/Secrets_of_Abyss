using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.Projectiles.LobbingMortar
{
    // Известковое ядро Навесной мортиры. Летит дугой и теряет скорость (сопротивление воздуха),
    // в воде вязнет сильнее. О блок или врага взрывается:
    //   прямое попадание — полный урон снаряда тому, в кого попало;
    //   взрыв — BlastShare от урона снаряда всем врагам в BlastRadius (и тому, в кого попало, тоже),
    //   отбрасывает от центра.
    // Урон снаряда = урон оружия + ядра (90): прямое 90, взрыв 35.
    // Каждого врага снаряд бьёт один раз за фазу (локальная неуязвимость, сбрасывается перед взрывом).
    // Взрыв считает только владелец; вид взрыва — у всех: вспышка, ударное кольцо по радиусу,
    // клубы известковой пыли, искры, крошка и куски блока, о который ударилось ядро,
    // а само ядро — спрессованная ракушка — разлетается дробью: шарики и розовые осколки створки (только вид)
    public class LimeShellProjectile : ModProjectile
    {
        private const int Size = 12;
        private const float BlastRadius = 72f;
        private const float BlastShare = 35f / 90f;
        private const float AirGravity = 0.2f;
        private const float AirDrag = 0.993f;
        private const float WaterGravity = 0.1f;
        private const float WaterDrag = 0.98f;
        private const float MaxFall = 14f;
        private const int TrailLength = 4;
        private const int PelletCount = 9;
        private const int FlakeCount = 5;

        public static readonly Color ChalkColor = new(236, 230, 214);
        private static readonly Color DustColor = new(206, 198, 180);
        private static readonly Color FlashCore = new(255, 226, 170);
        private static readonly Color FlashRim = new(255, 140, 50);
        private static readonly Color SparkColor = new(255, 196, 110);
        private static readonly Color FoamCore = new(226, 248, 255);
        private static readonly Color FoamRim = new(84, 208, 255);
        private static readonly Color[] PelletColors = { new(232, 224, 206), new(206, 194, 174), new(166, 152, 136) };
        private static readonly Color[] FlakeColors = { new(242, 200, 180), new(212, 160, 144), new(250, 246, 236) };

        private bool _exploding;
        private bool _hitGround;

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailCacheLength[Type] = TrailLength;
            ProjectileID.Sets.TrailingMode[Type] = 0;
        }

        public override void SetDefaults()
        {
            Projectile.width = Size;
            Projectile.height = Size;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Ranged;
            Projectile.tileCollide = true;
            Projectile.ignoreWater = true;   // скорость в воде задаёт AI
            Projectile.penetrate = 1;
            Projectile.timeLeft = 300;
            Projectile.aiStyle = -1;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
        }

        public override void AI()
        {
            bool wet = Collision.WetCollision(Projectile.position, Size, Size);
            Projectile.velocity *= wet ? WaterDrag : AirDrag;
            Projectile.velocity.Y = Math.Min(Projectile.velocity.Y + (wet ? WaterGravity : AirGravity), MaxFall);
            Projectile.rotation += Projectile.velocity.X * 0.05f + 0.05f * Math.Sign(Projectile.velocity.X + 0.01f);

            if (Main.dedServ)
                return;
            if (wet)
            {
                if (Main.rand.NextBool(3))
                    SoAParticles.SpawnBubble(Projectile.Center, -Projectile.velocity * 0.1f, Main.rand.NextFloat(2f, 4f), new Color(200, 230, 255));
            }
            else if (Projectile.timeLeft % 3 == 0)
            {
                // Тонкий след известковой пыли за ядром
                SoAParticles.SpawnPuff(Projectile.Center - Projectile.velocity * 0.5f, Projectile.velocity * 0.05f, DustColor,
                    2, 0.35f, 26, drag: 0.9f, gravity: -0.01f);
            }
        }

        public override bool OnTileCollide(Vector2 oldVelocity)
        {
            _hitGround = oldVelocity.Y > 0f && Projectile.velocity.Y != oldVelocity.Y;
            return true;
        }

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
        {
            if (!_exploding)
                return;
            modifiers.SourceDamage *= BlastShare;
            modifiers.HitDirectionOverride = target.Center.X < Projectile.Center.X ? -1 : 1;
        }

        // Взрыв — круг радиуса BlastRadius, а не квадрат хитбокса
        public override bool? Colliding(Rectangle projHitbox, Rectangle targetHitbox)
        {
            if (!_exploding)
                return null;
            Vector2 center = projHitbox.Center.ToVector2();
            Vector2 nearest = Vector2.Clamp(center, targetHitbox.TopLeft(), targetHitbox.BottomRight());
            return Vector2.DistanceSquared(center, nearest) <= BlastRadius * BlastRadius;
        }

        public override void OnKill(int timeLeft)
        {
            if (Projectile.owner == Main.myPlayer)
            {
                _exploding = true;
                Projectile.Resize((int)(BlastRadius * 2f), (int)(BlastRadius * 2f));
                Projectile.penetrate = -1;
                Projectile.maxPenetrate = -1;
                Array.Clear(Projectile.localNPCImmunity);
                Projectile.Damage();
            }
            if (!Main.dedServ)
                BlastVisuals(Projectile.Center);
        }

        private void BlastVisuals(Vector2 center)
        {
            bool wet = Collision.WetCollision(center - new Vector2(Size / 2f), Size, Size);
            SoundEngine.PlaySound(SoundID.Item14 with { Volume = 0.7f, Pitch = 0.1f }, center);
            SoundEngine.PlaySound(SoundID.Dig with { Volume = 0.6f, Pitch = -0.3f }, center);
            ScreenShake.Punch(center, Vector2.UnitY, 3f, 9f, 10, 700f, "SoAMortarBlast");

            SoAImpactFx.Burst(center, BlastRadius * 1.3f, wet ? FoamCore : FlashCore, wet ? FoamRim : FlashRim, 9);
            SoAImpactFx.Arc(center, BlastRadius * 2f, wet ? FoamCore : ChalkColor, wet ? FoamRim : DustColor, 16);

            for (int i = 0; i < 10; i++)
            {
                Vector2 v = Main.rand.NextVector2Unit() * Main.rand.NextFloat(1f, 3.2f) - Vector2.UnitY * 0.6f;
                SoAParticles.SpawnPuff(center + v * 4f, v, DustColor, Main.rand.NextBool(3) ? 4 : 2, 0.85f, Main.rand.Next(40, 60), drag: 0.92f);
            }
            for (int i = 0; i < 14; i++)
            {
                Vector2 v = Main.rand.NextVector2Unit() * Main.rand.NextFloat(2f, 5.5f) - Vector2.UnitY * 1.5f;
                SoAParticles.SpawnGrain(center, v, ChalkColor, Main.rand.Next(30, 50));
            }
            Shrapnel(center, wet);
            if (wet)
            {
                for (int i = 0; i < 14; i++)
                    SoAParticles.SpawnBubble(center + Main.rand.NextVector2Circular(20f, 20f),
                        Main.rand.NextVector2Circular(2f, 2f) - Vector2.UnitY, Main.rand.NextFloat(3f, 7f), new Color(200, 230, 255));
                return;
            }

            for (int i = 0; i < 9; i++)
                SoAParticles.SpawnStreak(center, Main.rand.NextVector2Unit() * Main.rand.NextFloat(4f, 8f), SparkColor,
                    2f, 0.15f, Main.rand.Next(12, 22), 2f);
            for (int i = 0; i < 6; i++)
            {
                Dust fire = Dust.NewDustDirect(center - new Vector2(16f), 32, 32, DustID.Torch, 0f, 0f, 100, default, 1.6f);
                fire.noGravity = true;
                fire.velocity *= 2.5f;
            }
            Lighting.AddLight(center, 1.2f, 0.8f, 0.35f);

            // Ударило в пол — летят куски самого блока
            if (_hitGround)
            {
                Point below = (center + new Vector2(0f, Size)).ToTileCoordinates();
                for (int i = 0; i < 4; i++)
                {
                    Vector2 v = new(Main.rand.NextFloat(-3f, 3f), Main.rand.NextFloat(-5f, -2.5f));
                    SoAParticles.SpawnTileChunk(center, v, below.X + Main.rand.Next(-1, 2), below.Y, DustColor);
                }
            }
        }

        // Дробь: шарики веером во все стороны (вверх чуть сильнее), скачут по блокам;
        // между ними кувыркаются и блестят осколки створки. В воде летят вдвое медленнее
        private static void Shrapnel(Vector2 center, bool wet)
        {
            float speed = wet ? 0.5f : 1f;
            float start = Main.rand.NextFloat(MathHelper.TwoPi);
            for (int i = 0; i < PelletCount; i++)
            {
                float angle = start + MathHelper.TwoPi * i / PelletCount + Main.rand.NextFloatDirection() * 0.25f;
                Vector2 v = angle.ToRotationVector2() * Main.rand.NextFloat(5f, 8f) * speed - Vector2.UnitY * 1.5f * speed;
                SoAParticles.SpawnClod(center + v, v, PelletColors[Main.rand.Next(PelletColors.Length)],
                    Main.rand.NextBool(3) ? 2f : 4f, Main.rand.Next(50, 75));
            }
            for (int i = 0; i < FlakeCount; i++)
            {
                Vector2 v = Main.rand.NextVector2Unit() * Main.rand.NextFloat(3f, 5.5f) * speed - Vector2.UnitY * 2f * speed;
                SoAParticles.SpawnShard(center, v, FlakeColors[Main.rand.Next(FlakeColors.Length)], 6f, Main.rand.Next(45, 70));
            }
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            Vector2 origin = tex.Size() / 2f;
            for (int i = TrailLength - 1; i >= 1; i--)
            {
                if (Projectile.oldPos[i] == Vector2.Zero)
                    continue;
                Vector2 old = Projectile.oldPos[i] + Projectile.Size / 2f;
                float fade = (1f - i / (float)TrailLength) * 0.35f;
                Main.EntitySpriteDraw(tex, (old - Main.screenPosition).Floor(), null, lightColor * fade, Projectile.rotation,
                    origin, 1f, SpriteEffects.None, 0);
            }
            Main.EntitySpriteDraw(tex, (Projectile.Center - Main.screenPosition).Floor(), null, lightColor, Projectile.rotation,
                origin, 1f, SpriteEffects.None, 0);
            return false;
        }
    }
}
