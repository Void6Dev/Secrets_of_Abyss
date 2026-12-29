using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Common.Players
{
    // Пока игрока несёт волна (CrabSummonSystem), он не ходит, не падает, не тонет и не получает
    // урона: всё это время экран закрыт водой, и умереть, не видя почему, было бы нечестно.
    // Флаг считается из общего состояния системы, поэтому пакетов не требует
    public class CrabTransitPlayer : ModPlayer
    {
        // Клешня у алтаря держит и швыряет (CrabAltarClaw) — тоже без управления и без урона
        private bool Snatched => CrabAltarClaw.Holds(Player);
        private bool Held => CrabSummonSystem.IsCarried(Player.whoAmI) || Snatched;

        public override void SetControls()
        {
            if (!Held)
                return;
            Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = false;
            Player.controlJump = Player.controlUseItem = Player.controlUseTile = false;
            Player.controlHook = Player.controlMount = Player.controlQuickHeal = Player.controlQuickMana = false;
            Player.controlThrow = false;
        }

        public override void PreUpdateMovement()
        {
            if (!Held)
                return;
            if (Snatched)
            {
                if (Player.whoAmI == Main.myPlayer)
                    CrabAltarClaw.DrivePlayer(Player);
                return;
            }
            Player.velocity = Vector2.Zero;
            Player.fallStart = (int)(Player.position.Y / 16f);
            Player.breath = Player.breathMax;
        }

        public override bool CanUseItem(Item item) => !Held;

        public override bool ImmuneTo(PlayerDeathReason damageSource, int cooldownCounter, bool dodgeable) => Held;

        public override bool FreeDodge(Player.HurtInfo info) => Held;

        public override bool CanBeHitByNPC(NPC npc, ref int cooldownSlot) => !Held;

        public override bool CanBeHitByProjectile(Projectile proj) => !Held;
    }
}
