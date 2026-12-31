using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Content.Buffs;

namespace SoADev.Content.Projectiles
{
    // Рыбацкая сеть Утонувшего жителя. Летит по дуге: первые OpenTicks — ком, потом раскрывается.
    // Накрыла игрока — тот в сетях (NettedPlayer). Попадание видит только клиент этого игрока:
    // он накидывает на себя дебафф, а сеть у себя прячет. Сервер гасит сеть сам, как только
    // увидит в ней игрока с дебаффом. Упала на землю — разлетается волокнами.
    // ai[0] — номер бросившего + 1 (0 — никто): если он INetThrower, сервер скажет ему, кого накрыло.
    // Спрайт — Docs/art_sources/VillagerNet.aseprite (экспорт --scale 2 --sheet-type vertical)
    public interface INetThrower
    {
        void OnNetCaught(Player player);
    }

    public class VillagerNet : ModProjectile
    {
        public const float Gravity = 0.2f;
        private const float MaxFall = 9f;
        private const int OpenTicks = 10;
        private const float WaterDrag = 0.92f;
        private const int CatchSlack = 56;   // дебафф доходит до сервера с задержкой, а игрока уже отбросило

        protected ref float Age => ref Projectile.localAI[0];
        protected bool Hidden
        {
            get => Projectile.localAI[1] != 0f;
            set => Projectile.localAI[1] = value ? 1f : 0f;
        }

        // С ignoreWater игра Projectile.wet не ставит: воду спрашиваем сами
        protected virtual bool SlowedByWater => Collision.WetCollision(Projectile.position, Projectile.width, Projectile.height);

        public override void SetStaticDefaults()
        {
            Main.projFrames[Type] = 2;
        }

        public override void SetDefaults()
        {
            Projectile.width = 28;
            Projectile.height = 20;
            Projectile.hostile = true;
            Projectile.friendly = false;
            Projectile.tileCollide = true;
            Projectile.ignoreWater = true;   // торможение в воде своё
            Projectile.penetrate = -1;
            Projectile.timeLeft = 240;
            Projectile.aiStyle = -1;
            // Своя неуязвимость: сеть не съедает кадры неуязвимости, касание жителя после неё попадает
            CooldownSlot = ImmunityCooldownID.WrongBugNet;
        }

        public override bool CanHitPlayer(Player target)
            => !Hidden && Age >= 4 && target.GetModPlayer<NettedPlayer>().CanBeNetted;

        public override void OnHitPlayer(Player target, Player.HurtInfo info)
        {
            if (target.whoAmI == Main.myPlayer)
                target.GetModPlayer<NettedPlayer>().Entangle();
            Hidden = true;
            if (Main.netMode == NetmodeID.SinglePlayer && target.HasBuff<NettedDebuff>())
                Catch(target);
        }

        public override void AI()
        {
            Age++;
            Projectile.frame = Age < OpenTicks ? 0 : 1;
            if (Projectile.velocity.X != 0f)
                Projectile.direction = Projectile.spriteDirection = Math.Sign(Projectile.velocity.X);

            Projectile.velocity.Y = Math.Min(Projectile.velocity.Y + Gravity, MaxFall);
            if (SlowedByWater)
                Projectile.velocity *= WaterDrag;

            // Ком крутится, раскрытая сеть только покачивается по ходу полёта
            Projectile.rotation = Projectile.frame == 0
                ? Projectile.rotation + 0.35f * Projectile.direction
                : MathHelper.Clamp(Projectile.velocity.X * 0.04f, -0.25f, 0.25f);

            if (CheckCaught())
                return;

            if (!Hidden && Main.netMode != NetmodeID.Server && Main.rand.NextBool(5))
            {
                Dust drip = Dust.NewDustDirect(Projectile.position, Projectile.width, Projectile.height, DustID.Water);
                drip.velocity = Projectile.velocity * 0.2f;
            }
        }

        // Сервер: в сети кто-то есть — сказать бросившему и погасить снаряд
        protected bool CheckCaught()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return false;
            int netted = ModContent.BuffType<NettedDebuff>();
            Rectangle reach = Projectile.Hitbox;
            reach.Inflate(CatchSlack, CatchSlack);
            foreach (Player p in Main.ActivePlayers)
            {
                if (p.dead || !p.HasBuff(netted) || !p.Hitbox.Intersects(reach))
                    continue;
                Catch(p);
                return true;
            }
            return false;
        }

        private void Catch(Player player)
        {
            int thrower = (int)Projectile.ai[0] - 1;
            if (thrower >= 0 && thrower < Main.maxNPCs && Main.npc[thrower].active
                && Main.npc[thrower].ModNPC is INetThrower owner)
                owner.OnNetCaught(player);
            Hidden = true;
            Projectile.Kill();
        }

        public override bool OnTileCollide(Vector2 oldVelocity) => true;

        public override void OnKill(int timeLeft)
        {
            if (Hidden || Main.netMode == NetmodeID.Server)
                return;
            SoundEngine.PlaySound(SoundID.Grass with { Volume = 0.5f, Pitch = -0.3f }, Projectile.Center);
            for (int i = 0; i < 10; i++)
            {
                Dust d = Dust.NewDustDirect(Projectile.position, Projectile.width, Projectile.height, DustID.Rope,
                    0f, 0f, 0, default, Main.rand.NextFloat(0.8f, 1.1f));
                d.velocity = Main.rand.NextVector2Circular(2f, 1.5f) + new Vector2(0f, -0.5f);
            }
        }

        public override bool PreDraw(ref Color lightColor)
        {
            if (Hidden)
                return false;
            Texture2D tex = TextureAssets.Projectile[Type].Value;
            int frameH = tex.Height / Main.projFrames[Type];
            Rectangle frame = new(0, frameH * Projectile.frame, tex.Width, frameH);
            Vector2 at = (Projectile.Center - Main.screenPosition).Floor();
            SpriteEffects fx = Projectile.spriteDirection > 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            Main.EntitySpriteDraw(tex, at, frame, Projectile.GetAlpha(lightColor), Projectile.rotation,
                frame.Size() / 2f, 1f, fx, 0);
            return false;
        }
    }
}
