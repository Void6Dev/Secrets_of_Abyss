using System;
using System.Collections.Generic;
using System.Linq;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Utils;
using SoADev.Content.Buffs;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Common.Players
{
    // Убийцы героя: все, кто бил его последние GrudgeTicks до смерти, и тот, кто добил. Список есть только
    // у владельца осколка, поэтому и светятся они (WarmShardMarks) только ему
    public partial class WarmShardPlayer
    {
        private const int GrudgeTicks = 10 * 60;
        private const float BossShare = 0.04f;

        private readonly Dictionary<int, int> _attackers = new();   // индекс NPC -> сколько тиков ещё помним его удар
        private readonly Dictionary<int, int> _killers = new();     // индекс NPC -> сколько урона герой нанёс ему утопленником

        public bool Hunting => _phase == Phase.Drowned && _killers.Count > 0;

        public bool IsKiller(NPC npc) => Hunting && _killers.ContainsKey(AttackSource.Body(npc).whoAmI);

        // Сколько урона осталось нанести боссу-убийце, чтобы всплыть. false — это не босс, его нужно убить
        public bool BossNeed(NPC body, out int need)
        {
            need = 0;
            if (!_killers.TryGetValue(body.whoAmI, out int dealt) || !BossLike(body))
                return false;
            need = body.life;
            if (!EaterSegment(body))
                need = Math.Min(need, (int)MathF.Ceiling(body.lifeMax * BossShare) - dealt);
            return true;
        }

        // Староста не NPC.boss (DrownedElder.OnKill)
        private static bool BossLike(NPC npc)
            => npc.boss || NPCID.Sets.ShouldBeCountedAsBoss[npc.type] || npc.ModNPC is DrownedElder || EaterSegment(npc);

        // У Пожирателя миров каждый сегмент живёт сам по себе: всплываем за целый сегмент, а не за его долю
        private static bool EaterSegment(NPC npc)
            => npc.type is NPCID.EaterofWorldsHead or NPCID.EaterofWorldsBody or NPCID.EaterofWorldsTail;

        public override void OnHurt(Player.HurtInfo info)
        {
            if (Local && !Drowned)
                Remember(info.DamageSource);
        }

        private void Remember(PlayerDeathReason reason)
        {
            if (AttackSource.Attacker(reason) is not { } attacker)
                return;
            NPC body = AttackSource.Body(attacker);
            if (!body.friendly && !body.immortal && (BossLike(body) || !Indestructible(body)))
                _attackers[body.whoAmI] = GrudgeTicks;
        }

        // Огненное колесо, шипастый шар: неуязвимы от рождения, мстить некому
        private static bool Indestructible(NPC npc)
            => ContentSamples.NpcsByNetId.TryGetValue(npc.netID, out NPC sample) && sample.dontTakeDamage;

        // false — убил не враг или мстить уже некому
        private bool MarkKillers(PlayerDeathReason reason)
        {
            Remember(reason);
            _killers.Clear();
            foreach (int index in _attackers.Keys)
            {
                if (Main.npc[index].active)
                    _killers[index] = 0;
            }
            _attackers.Clear();
            return _killers.Count > 0;
        }

        private void ForgetAll()
        {
            _attackers.Clear();
            _killers.Clear();
        }

        // Место ушедшего врага займёт другой, поэтому чистим каждый тик
        private void TrackKillers()
        {
            foreach (int index in _attackers.Keys.ToArray())
            {
                if (!Main.npc[index].active || --_attackers[index] <= 0)
                    _attackers.Remove(index);
            }
            foreach (int index in _killers.Keys.ToArray())
            {
                if (!Main.npc[index].active)
                    _killers.Remove(index);
            }
        }

        public override void OnHitNPC(NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (!Local || !Hunting || target.immortal)
                return;
            NPC body = AttackSource.Body(target);
            if (!_killers.ContainsKey(body.whoAmI))
                return;
            _killers[body.whoAmI] += damageDone;
            if (BossNeed(body, out int need) && need <= 0)
                Surface(target.Center);
        }

        // Убийца умер: неважно, от удара, огня или руки товарища
        private void KillerFell(NPC npc)
        {
            if (Hunting && _killers.ContainsKey(npc.realLife >= 0 ? npc.realLife : npc.whoAmI))
                Surface(npc.Center);
        }

        private class KillerDeath : GlobalNPC
        {
            public override void HitEffect(NPC npc, NPC.HitInfo hit)
            {
                if (npc.life <= 0 && Main.netMode != NetmodeID.Server && !Main.gameMenu)
                    Main.LocalPlayer.GetModPlayer<WarmShardPlayer>().KillerFell(npc);
            }
        }
    }
}
