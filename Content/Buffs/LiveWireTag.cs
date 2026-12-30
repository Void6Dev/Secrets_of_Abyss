using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Buffs
{
    // Метка кнута Живой провод (LiveWire): прислужники бьют меченого сильнее,
    // и раз в SparkCooldownTicks их удар даёт разряд в ближайшего другого врага
    public class LiveWireTag : ModBuff
    {
        public const int TagDamage = 5;

        public override string Texture => "Terraria/Images/Buff_" + BuffID.BlandWhipEnemyDebuff;

        public override void SetStaticDefaults()
        {
            BuffID.Sets.IsATagBuff[Type] = true;
        }
    }

    public class LiveWireTagNPC : GlobalNPC
    {
        private const int SparkChanceDenominator = 3;
        private const int SparkCooldownTicks = 20;
        private const float SparkDamageShare = 0.5f;
        private const float SparkRangePx = 14f * 16f;
        private const float SparkLaunchSpeed = 6f;
        private const int TagSparkChance = 12;

        private uint _nextSparkTick;

        public override bool InstancePerEntity => true;

        public override void ModifyHitByProjectile(NPC npc, Projectile projectile, ref NPC.HitModifiers modifiers)
        {
            if (!BenefitsFromTag(projectile) || !npc.HasBuff<LiveWireTag>())
                return;
            modifiers.FlatBonusDamage += LiveWireTag.TagDamage * ProjectileID.Sets.SummonTagDamageMultiplier[projectile.type];
        }

        // Удары по врагу считает клиент владельца снаряда, он же и пускает разряд
        public override void OnHitByProjectile(NPC npc, Projectile projectile, NPC.HitInfo hit, int damageDone)
        {
            if (projectile.owner != Main.myPlayer || !BenefitsFromTag(projectile) || !npc.HasBuff<LiveWireTag>())
                return;
            if (Main.GameUpdateCount < _nextSparkTick || !Main.rand.NextBool(SparkChanceDenominator))
                return;

            NPC next = NearestOther(npc);
            if (next == null)
                return;

            _nextSparkTick = Main.GameUpdateCount + SparkCooldownTicks;
            Vector2 launch = npc.DirectionTo(next.Center) * SparkLaunchSpeed;
            int damage = System.Math.Max(1, (int)(hit.SourceDamage * SparkDamageShare));
            Projectile.NewProjectile(projectile.GetSource_OnHit(npc), npc.Center, launch,
                ModContent.ProjectileType<LiveWireSpark>(), damage, 0f, projectile.owner, next.whoAmI);
        }

        // Меченый враг изредка искрит ванильной электрической пылью. Раз в тик, а не на кадр отрисовки
        public override void PostAI(NPC npc)
        {
            if (Main.dedServ || npc.hide || !npc.HasBuff<LiveWireTag>() || !Main.rand.NextBool(TagSparkChance))
                return;
            Dust spark = Dust.NewDustDirect(npc.position + npc.netOffset, npc.width, npc.height, DustID.Electric, 0f, 0f, 0, default, 0.5f);
            spark.noGravity = true;
            spark.velocity *= 0.6f;
        }

        private static bool BenefitsFromTag(Projectile projectile)
            => !projectile.npcProj && !projectile.trap && projectile.IsMinionOrSentryRelated;

        private static NPC NearestOther(NPC from)
        {
            NPC best = null;
            float bestDistance = SparkRangePx;
            foreach (NPC other in Main.ActiveNPCs)
            {
                if (other.whoAmI == from.whoAmI || !other.CanBeChasedBy())
                    continue;
                float distance = other.Distance(from.Center);
                if (distance < bestDistance && Collision.CanHitLine(from.Center, 0, 0, other.Center, 0, 0))
                {
                    best = other;
                    bestDistance = distance;
                }
            }
            return best;
        }
    }
}
