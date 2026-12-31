using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;

namespace SoADev.Content.Projectiles
{
    // Уголёк, выбитый попаданием сюрикена: всплывает над врагом, потом летит к владельцу и влетает
    // в свободный клык бара над его головой (InfernoEmberBarLayer). Не бьёт.
    //   ai[0] — сколько половинок уголька он несёт
    public class InfernoEmber : ModProjectile
    {
        public override string Texture => "SoADev/Content/Projectiles/InfernoShuriken/InfernoEmber";

        private const int RiseTicks = 16;
        private const float StartSpeed = 4f;
        private const float MaxSpeed = 20f;
        private const float Accel = 0.6f;
        private const float Steer = 0.2f;
        private const float ArriveDistance = 10f;
        private const int MaxTicks = 240;
        private const int TrailLength = 5;
        private static readonly Vector3 LightColor = new(1f, 0.45f, 0.1f);

        private ref float Age => ref Projectile.localAI[0];
        private Player Owner => Main.player[Projectile.owner];

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailCacheLength[Type] = TrailLength;
            ProjectileID.Sets.TrailingMode[Type] = 0;
        }

        public override void SetDefaults()
        {
            Projectile.width = 10;
            Projectile.height = 10;
            Projectile.friendly = false;
            Projectile.hostile = false;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.penetrate = -1;
            Projectile.timeLeft = MaxTicks;
        }

        // Куда лететь: у своего уголька — в бар, у чужого — к голове игрока
        private Vector2 Target()
        {
            Player owner = Owner;
            if (Projectile.owner == Main.myPlayer)
            {
                int slot = owner.GetModPlayer<InfernoShurikenPlayer>().halves / InfernoShurikenPlayer.HalvesPerEmber;
                return InfernoEmberBarLayer.SlotCenter(owner, Math.Min(slot, InfernoShurikenPlayer.MaxEmbers - 1));
            }
            return owner.Top;
        }

        public override void AI()
        {
            Age++;
            Player owner = Owner;
            if (!owner.active || owner.dead)
            {
                Projectile.Kill();
                return;
            }

            if (Age <= RiseTicks)
            {
                // Всплывает над телом, теряя разгон
                Projectile.velocity *= 0.9f;
                Projectile.velocity.Y -= 0.08f;
            }
            else
            {
                Vector2 to = Target() - Projectile.Center;
                float distance = to.Length();
                float speed = Math.Min(StartSpeed + (Age - RiseTicks) * Accel, MaxSpeed);
                Projectile.velocity = Vector2.Lerp(Projectile.velocity, to.SafeNormalize(Vector2.Zero) * Math.Min(speed, distance), Steer);
                if (distance < ArriveDistance || Age >= MaxTicks - 1)
                {
                    Arrive();
                    return;
                }
            }

            if (Main.dedServ)
                return;
            Lighting.AddLight(Projectile.Center, LightColor * 0.6f);
            if (Main.rand.NextBool(3))
            {
                Dust d = Dust.NewDustPerfect(Projectile.Center, DustID.Torch, -Projectile.velocity * 0.2f, 100, default, 1.1f);
                d.noGravity = true;
            }
        }

        private void Arrive()
        {
            if (Projectile.owner == Main.myPlayer)
            {
                var shurikenPlayer = Owner.GetModPlayer<InfernoShurikenPlayer>();
                shurikenPlayer.AddHalves((int)Projectile.ai[0]);
                SoundEngine.PlaySound(SoundID.MaxMana with { Volume = 0.5f, Pitch = 0.2f + 0.1f * shurikenPlayer.halves }, Projectile.Center);
                if (shurikenPlayer.Full)
                    SoundEngine.PlaySound(SoundID.Item74 with { Volume = 0.4f, Pitch = 0.5f }, Projectile.Center);
            }
            if (!Main.dedServ)
            {
                for (int i = 0; i < 6; i++)
                {
                    Dust d = Dust.NewDustPerfect(Projectile.Center, DustID.Torch, Main.rand.NextVector2Unit() * Main.rand.NextFloat(1f, 2.5f), 100, default, 1.2f);
                    d.noGravity = true;
                }
            }
            Projectile.Kill();
        }

        // Светится сам; хвост — копии по прошлым положениям
        public override bool PreDraw(ref Color lightColor)
        {
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            Vector2 origin = tex.Size() / 2f;
            for (int i = TrailLength - 1; i >= 1; i--)
            {
                if (Projectile.oldPos[i] == Vector2.Zero)
                    continue;
                float fade = (TrailLength - i) / (float)TrailLength;
                Main.EntitySpriteDraw(tex, Projectile.oldPos[i] + Projectile.Size / 2f - Main.screenPosition, null,
                    Color.White * (0.5f * fade), 0f, origin, 1f, SpriteEffects.None, 0);
            }
            Main.EntitySpriteDraw(tex, Projectile.Center - Main.screenPosition, null, Color.White, 0f, origin, 1f, SpriteEffects.None, 0);
            return false;
        }
    }
}
