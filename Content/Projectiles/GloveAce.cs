using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Content.Items.Accessories;

namespace SoADev.Content.Projectiles
{
    // Туз, сброшенный Перчаткой азарта: взлетает веером, замирает и по очереди с остальными бьёт цель.
    // ai[0] — масть, ai[1] — его очередь, ai[2] — цель (номер NPC + 1)
    public class GloveAce : ModProjectile
    {
        private const int RiseTicks = 16;
        private const int TurnGap = 6;
        private const float Speed = 15f;            // ExtraUpdates удваивает
        private const float SeekRange = 1100f;
        private static readonly int[] Flip = { 0, 1, 2, 3, 4, 3, 2, 1 };

        public override string Texture => "SoADev/Content/Items/Accessories/GamblingGlove/GamblingGlove_Cards";

        private ref float Timer => ref Projectile.localAI[0];
        private int Suit => (int)Projectile.ai[0];
        private bool Diving => Timer > (RiseTicks + Projectile.ai[1] * TurnGap) * Projectile.MaxUpdates;

        public override void SetStaticDefaults()
        {
            ProjectileID.Sets.TrailCacheLength[Type] = 6;
            ProjectileID.Sets.TrailingMode[Type] = 0;
            ProjectileID.Sets.CultistIsResistantTo[Type] = true;
        }

        public override void SetDefaults()
        {
            Projectile.width = Projectile.height = 22;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Generic;
            Projectile.penetrate = 1;
            Projectile.timeLeft = 300;
            Projectile.extraUpdates = 1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;
        }

        public override bool? CanDamage() => Diving ? null : false;

        public override void AI()
        {
            Timer++;
            Lighting.AddLight(Projectile.Center, 0.5f, 0.32f, 0.12f);
            if (!Diving)
            {
                Projectile.velocity *= 0.93f;
                return;
            }

            NPC target = Target();
            if (target == null)
            {
                Projectile.velocity *= 0.96f;
                Projectile.timeLeft = Math.Min(Projectile.timeLeft, 40);
                return;
            }
            Vector2 aim = Projectile.DirectionTo(target.Center) * Speed;
            Projectile.velocity = Vector2.Lerp(Projectile.velocity, aim, 0.22f);
        }

        // Первая цель умерла — ищет ближайшую
        private NPC Target()
        {
            int index = (int)Projectile.ai[2] - 1;
            if (index >= 0 && index < Main.maxNPCs && Main.npc[index].CanBeChasedBy(Projectile))
                return Main.npc[index];
            NPC found = GamblingGlovePlayer.FindTarget(Projectile.Center, SeekRange);
            Projectile.ai[2] = found == null ? 0f : found.whoAmI + 1;
            return found;
        }

        public override void OnKill(int timeLeft)
        {
            if (Main.dedServ)
                return;
            if (timeLeft > 0)
                GloveParticles.AceLanded(Projectile.Center, Projectile.velocity, Suit);
            else
                GloveParticles.Card(Projectile.Center, Projectile.velocity, Suit);
        }

        public override bool PreDraw(ref Color lightColor)
        {
            Rectangle source = GloveRouletteDraw.CardFrame(Suit, Flip[(int)(Timer / 4f) % Flip.Length]);
            Vector2 half = Projectile.Size / 2f - source.Size() / 2f - Main.screenPosition;
            for (int i = Projectile.oldPos.Length - 1; Diving && i > 0; i--)
            {
                if (Projectile.oldPos[i] == Vector2.Zero)
                    continue;
                Color trail = SoAVfx.Additive(new Color(255, 180, 70)) * (0.5f * (1f - i / (float)Projectile.oldPos.Length));
                Main.EntitySpriteDraw(GloveRouletteDraw.Cards, GloveView.Snap(Projectile.oldPos[i] + half), source, trail, 0f, Vector2.Zero, 1f, 0);
            }
            Main.EntitySpriteDraw(GloveRouletteDraw.Cards, GloveView.Snap(Projectile.position + half), source,
                Color.Lerp(lightColor, Color.White, 0.7f), 0f, Vector2.Zero, 1f, 0);
            return false;
        }
    }
}
