using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Players;

namespace SoADev.Content.Projectiles
{
    // Удар Хвостокола: замах, бросок жала во врага и отдача. Сам не рисуется, а ведёт хвост на герое (StingareePlayer.Lead),
    // поэтому в сети удар видят все. До броска жало следит за целью; цель пропала — удар отменяется.
    // ai[0] — номер врага, ai[1] — сколько тиков прошло
    public class StingareeSting : ModProjectile
    {
        public const int WindupTicks = 20;
        public const int StrikeTicks = 4;
        public const int HoldTicks = 5;
        private const int ReboundTicks = 5;

        private const int StingSize = 26;
        private const int PoisonTicks = 300;

        private static readonly Color VenomColor = new(168, 173, 253);
        private static readonly Color VenomLight = new(249, 204, 207);

        private Vector2 _aim;

        private int Age => (int)Projectile.ai[1];
        private bool Struck => Age > WindupTicks;

        public override string Texture => "SoADev/Assets/Textures/Vfx/SoftGlow"; // рисует хвост StingareeTailLayer

        public override void SetDefaults()
        {
            Projectile.width = StingSize;
            Projectile.height = StingSize;
            Projectile.friendly = true;
            Projectile.DamageType = DamageClass.Generic;
            Projectile.penetrate = -1;
            Projectile.tileCollide = false;
            Projectile.ignoreWater = true;
            Projectile.ownerHitCheck = true;           // сквозь стену не колет
            Projectile.usesLocalNPCImmunity = true;
            Projectile.localNPCHitCooldown = -1;       // за один удар каждого врага один раз
            Projectile.timeLeft = WindupTicks + StrikeTicks + HoldTicks + ReboundTicks;
        }

        public override void AI()
        {
            Player owner = Main.player[Projectile.owner];
            var tail = owner.GetModPlayer<StingareePlayer>();
            NPC prey = Main.npc[(int)Projectile.ai[0]];
            bool alive = prey.active && prey.CanBeChasedBy();
            if (!owner.active || owner.dead || !tail.Equipped || !alive && !Struck)
            {
                Projectile.Kill();
                return;
            }

            Projectile.ai[1]++;
            if (alive)
                _aim = tail.AimAt(prey);
            Projectile.Center = _aim;
            if (!Main.dedServ && Age == WindupTicks + 1)
                tail.LashFx(_aim);
            tail.Lead(Age, _aim);
            if (!Main.dedServ && Age == WindupTicks * 3 / 4)
                tail.CockedFx();
        }

        // Жало долетает за StrikeTicks и торчит во враге, на замахе и отдаче не ранит
        public override bool? CanDamage()
            => Age >= WindupTicks + StrikeTicks - 1 && Age <= WindupTicks + StrikeTicks + HoldTicks ? null : false;

        public override void ModifyHitNPC(NPC target, ref NPC.HitModifiers modifiers)
            => modifiers.HitDirectionOverride = Math.Sign(target.Center.X - Main.player[Projectile.owner].Center.X) is var side and not 0 ? side : 1;

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            target.AddBuff(BuffID.Poisoned, PoisonTicks);
            SoAImpactFx.Burst(_aim, 34f, StingrayBolt.CoreColor, VenomLight, 6);
            for (int i = 0; i < 8; i++)
            {
                Vector2 way = new Vector2(hit.HitDirection, -0.3f).RotatedByRandom(1.1f) * Main.rand.NextFloat(1.2f, 3.8f);
                SoAParticles.SpawnDroplet(_aim, way, i % 3 == 0 ? VenomLight : VenomColor, i % 4 == 0 ? 4f : 2f, Main.rand.Next(18, 32), 0.08f, 0.95f);
            }
        }

        public override bool PreDraw(ref Color lightColor) => false;
    }
}
