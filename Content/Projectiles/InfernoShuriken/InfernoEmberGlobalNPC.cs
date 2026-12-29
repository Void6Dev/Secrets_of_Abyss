using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;

namespace SoADev.Content.Projectiles
{
    // Метка «горит от огня Инферно-сюрикена». Её ставят попадания сюрикена, его взрывов,
    // горящей земли и комет — на машине владельца (OnHitNPC зовётся только там). Враг, умерший,
    // пока метка жива (столько же, сколько горит Hellfire), выпускает владельцу уголёк (InfernoEmber).
    // Смерть ловим в HitEffect: его зовут все машины и на добивающем ударе, и на смерти от горения
    public class InfernoEmberGlobalNPC : GlobalNPC
    {
        private int _owner = -1;
        private uint _until;
        private bool _released;

        public override bool InstancePerEntity => true;

        public static void Mark(NPC npc, int owner, int ticks)
        {
            if (!CanGiveEmber(npc))
                return;
            var mark = npc.GetGlobalNPC<InfernoEmberGlobalNPC>();
            mark._owner = owner;
            mark._until = Main.GameUpdateCount + (uint)ticks;
            // Добивающий удар: HitEffect уже прошёл раньше OnHitNPC снаряда
            if (npc.life <= 0)
                mark.Release(npc);
        }

        // Без угольков с манекенов, статуй, зверушек и сегментов червей
        private static bool CanGiveEmber(NPC npc)
            => !npc.friendly && npc.lifeMax > 5 && !npc.SpawnedFromStatue && !NPCID.Sets.CountsAsCritter[npc.type]
               && npc.type != NPCID.TargetDummy && (npc.realLife < 0 || npc.realLife == npc.whoAmI);

        public override void HitEffect(NPC npc, NPC.HitInfo hit)
        {
            if (npc.life <= 0)
                Release(npc);
        }

        private void Release(NPC npc)
        {
            if (_released || _owner != Main.myPlayer || Main.GameUpdateCount > _until)
                return;
            _released = true;

            Player owner = Main.player[_owner];
            if (!owner.active || owner.dead)
                return;
            // Счётчик и уже летящие угольки — не больше трёх
            int emberType = ModContent.ProjectileType<InfernoEmber>();
            int flying = 0;
            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (p.type == emberType && p.owner == _owner)
                    flying++;
            }
            if (owner.GetModPlayer<InfernoShurikenPlayer>().embers + flying >= InfernoShurikenPlayer.MaxEmbers)
                return;

            Projectile.NewProjectile(npc.GetSource_Death(), npc.Center, new Vector2(Main.rand.NextFloatDirection() * 2f, -4.5f),
                emberType, 0, 0f, _owner);
        }
    }
}
