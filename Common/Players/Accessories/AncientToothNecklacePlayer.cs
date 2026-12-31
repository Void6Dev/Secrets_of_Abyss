using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Content.Projectiles;

namespace SoADev.Common.Players
{
    // Ожерелье из древних зубов: удар оставляет во враге зуб, но не чаще раза в RestTicks, иначе скорострельное
    // оружие утыкало бы врага сразу. Мест во враге AncientTooth.MaxInBody: полон — новый зуб выбивает самый старый из своих
    public class AncientToothNecklacePlayer : AccessoryPlayer
    {
        private const int RestTicks = 20;
        private const float ToothDamageShare = 0.4f;   // от урона удара, который оставил зуб

        private int _rest;

        public override void PostUpdate()
        {
            if (_rest > 0)
                _rest--;
        }

        public override void OnHitNPCWithItem(Item item, NPC target, NPC.HitInfo hit, int damageDone)
            => LeaveTooth(target, Player.Center, hit);

        // Сами зубы новых не оставляют: число зубов в бою росло бы без конца
        public override void OnHitNPCWithProj(Projectile proj, NPC target, NPC.HitInfo hit, int damageDone)
        {
            if (proj.ModProjectile is AncientTooth)
                return;
            LeaveTooth(target, proj.velocity == Vector2.Zero ? Player.Center : target.Center - proj.velocity, hit);
        }

        // Удары считает только клиент ударившего, он же и владелец зуба
        private void LeaveTooth(NPC target, Vector2 from, NPC.HitInfo hit)
        {
            if (!Equipped || _rest > 0 || Player.whoAmI != Main.myPlayer
                || target.life <= 0 || target.friendly || target.CountsAsACritter)
                return;
            if (AncientTooth.CountIn(target) >= AncientTooth.MaxInBody && !AncientTooth.DropOldest(target, Player.whoAmI))
                return;

            _rest = RestTicks;
            float place = AncientTooth.FreePlace(target, from);
            int damage = Math.Max(1, (int)(hit.SourceDamage * ToothDamageShare));
            Projectile.NewProjectile(AccessorySource, AncientTooth.PointOn(target, place), Vector2.Zero,
                ModContent.ProjectileType<AncientTooth>(), damage, 2f, Player.whoAmI, target.whoAmI, AncientTooth.Stuck, place);
        }
    }
}
