using System.IO;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SoADev.Common.Utils
{
    // Кто из врагов стоит за ударом по игроку. Сама игра помнит только снаряд, поэтому хозяина снаряда
    // (и «снаряда-NPC» вроде шара хаоса) записываем при рождении и рассылаем вместе с ним:
    // источник рождения есть лишь у того, кто снаряд создал, то есть в сети — у сервера
    public static class AttackSource
    {
        // Индекса мало: на место убитого стрелка сразу встаёт другой враг
        public struct Shooter
        {
            private short _type;     // 0 — хозяина нет
            private byte _index;

            public Shooter(NPC npc)
            {
                _type = (short)npc.type;
                _index = (byte)npc.whoAmI;
            }

            public readonly NPC Npc => _type > 0 && Main.npc[_index] is { active: true } npc && npc.type == _type ? npc : null;

            public readonly void Send(BitWriter bits, BinaryWriter writer)
            {
                bits.WriteBit(_type > 0);
                if (_type <= 0)
                    return;
                writer.Write(_type);
                writer.Write(_index);
            }

            public static Shooter Receive(BitReader bits, BinaryReader reader)
                => bits.ReadBit() ? new Shooter { _type = reader.ReadInt16(), _index = reader.ReadByte() } : default;
        }

        // Живой враг, нанёсший удар, или null: упал, сгорел, стрелок уже мёртв
        public static NPC Attacker(PlayerDeathReason reason)
        {
            int npc = reason.SourceNPCIndex, projectile = reason.SourceProjectileLocalIndex;
            if (npc >= 0 && npc < Main.maxNPCs)
                return Owner(Main.npc[npc]);
            if (projectile >= 0 && projectile < Main.maxProjectiles && Main.projectile[projectile].active)
                return Main.projectile[projectile].GetGlobalProjectile<ShotOwner>().Shooter.Npc;
            return null;
        }

        private static NPC Owner(NPC npc)
        {
            if (!npc.active)
                return null;
            return npc.GetGlobalNPC<NpcShotOwner>().Shooter.Npc ?? npc;
        }

        // Рука, пушка или сегмент -> тот, кому они принадлежат
        public static NPC Body(NPC part)
        {
            if (part.realLife >= 0)
                return Main.npc[part.realLife];
            int index = part.type switch
            {
                NPCID.SkeletronHand or NPCID.PrimeCannon or NPCID.PrimeSaw or NPCID.PrimeVice or NPCID.PrimeLaser => (int)part.ai[1],
                NPCID.MoonLordHand or NPCID.MoonLordHead or NPCID.MoonLordFreeEye => (int)part.ai[3],
                NPCID.GolemHead or NPCID.GolemHeadFree or NPCID.GolemFistLeft or NPCID.GolemFistRight => NPC.golemBoss,
                NPCID.PlanterasHook or NPCID.PlanterasTentacle => NPC.plantBoss,
                _ => -1,
            };
            return index >= 0 && index < Main.maxNPCs && Main.npc[index] is { active: true, boss: true } body ? body : part;
        }

        private class ShotOwner : GlobalProjectile
        {
            public Shooter Shooter;

            public override bool InstancePerEntity => true;

            public override void OnSpawn(Projectile projectile, IEntitySource source)
            {
                if (source is not EntitySource_Parent parent)
                    return;
                if (parent.Entity is NPC npc)
                    Shooter = new Shooter(Owner(npc) ?? npc);
                else if (parent.Entity is Projectile shot && shot.TryGetGlobalProjectile(out ShotOwner owner))
                    Shooter = owner.Shooter;
            }

            public override void SendExtraAI(Projectile projectile, BitWriter bits, BinaryWriter writer) => Shooter.Send(bits, writer);

            public override void ReceiveExtraAI(Projectile projectile, BitReader bits, BinaryReader reader)
                => Shooter = Shooter.Receive(bits, reader);
        }

        private class NpcShotOwner : GlobalNPC
        {
            public Shooter Shooter;

            public override bool InstancePerEntity => true;

            public override void OnSpawn(NPC npc, IEntitySource source)
            {
                if (NPCID.Sets.ProjectileNPC[npc.type] && source is EntitySource_Parent { Entity: NPC parent })
                    Shooter = new Shooter(parent);
            }

            public override void SendExtraAI(NPC npc, BitWriter bits, BinaryWriter writer) => Shooter.Send(bits, writer);

            public override void ReceiveExtraAI(NPC npc, BitReader bits, BinaryReader reader)
                => Shooter = Shooter.Receive(bits, reader);
        }
    }
}
