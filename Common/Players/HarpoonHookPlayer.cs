using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.NPCs.Enemies;
using SoADev.Content.Projectiles.Harpooner;

namespace SoADev.Common.Players
{
    // Игрок на гарпуне утонувшего гарпунщика: его тянет к гарпунщику, тот в конце бьёт древком.
    // Вырваться — любым рывком (ванильный dash, струя Shellfish Crown): гарпун выдёргивается,
    // гарпунщика дёргает и шатает. Движение считает только клиент самого игрока, в PreUpdateMovement —
    // это уже после ванильного DashMovement, поэтому рывок в этом тике виден и не перезаписывается
    public class HarpoonHookPlayer : ModPlayer
    {
        private const int GraceTicks = 12;      // пока сервер не подтвердил крючок — верим себе
        private const int MaxHookTicks = 110;   // страховка: дольше гарпунщик не тянет
        private const float PullStart = 3f;
        private const float PullAccel = 0.7f;
        private const float PullMax = 11f;
        private const float ReleaseDistance = 34f;
        private const int RehookGraceTicks = 40; // после крючка гарпун его сразу не берёт

        private int _proj = -1;
        private int _ticks;
        private int _rehookGrace;

        public bool Hooked => _proj >= 0;
        public bool CanBeHooked => !Hooked && _rehookGrace <= 0;

        public void Hook(int projectile)
        {
            _proj = projectile;
            _ticks = 0;
            Player.RemoveAllGrapplingHooks();
        }

        // Отцепился посреди подтяжки (дотянул, гарпун пропал, гарпунщика сбили): скорость подтяжки
        // гасим — иначе игрока проносит сквозь гарпунщика, а в воде (там она удвоена) вдвое дальше
        private void Stop()
        {
            Player.velocity = Vector2.Clamp(Player.velocity * 0.25f, new Vector2(-3f), new Vector2(3f));
            Release();
        }

        private void Release()
        {
            _proj = -1;
            _rehookGrace = RehookGraceTicks;
        }

        public override void PreUpdate()
        {
            if (_rehookGrace > 0 && !Hooked)
                _rehookGrace--;
        }

        public override void SetControls()
        {
            // На верёвке крюком не зацепиться и маунт не вызвать; бегать и рваться — можно
            if (Hooked && Player.whoAmI == Main.myPlayer)
            {
                Player.controlHook = false;
                Player.controlMount = false;
            }
        }

        private bool Dashing => Player.dashDelay < 0 || Player.GetModPlayer<ShellfishCrownPlayer>().Dashing;

        public override void PreUpdateMovement()
        {
            if (!Hooked || Player.whoAmI != Main.myPlayer)
                return;

            _ticks++;
            Projectile p = Main.projectile[_proj];
            // Крючок держит, пока гарпун висит на нас. Первые тики в сети сервер ещё может считать,
            // что гарпун летит, — это не повод отцепляться; возврат (вырвался, гарпунщика сбили) — повод
            int state = (int)p.ai[0];
            bool valid = p.active && p.type == ModContent.ProjectileType<HarpoonerHarpoon>()
                && (state == HarpoonerHarpoon.StateHooked && (int)p.ai[2] == Player.whoAmI
                    || _ticks <= GraceTicks && state == HarpoonerHarpoon.StateFly);
            NPC npc = valid ? Main.npc[(int)p.ai[1]] : null;
            if (npc == null || !npc.active || npc.ModNPC is not DrownedHarpooner || Player.dead || _ticks > MaxHookTicks)
            {
                Stop();
                return;
            }

            if (Dashing)
            {
                HarpoonerHarpoon.BreakLocal(p, Player);
                Release();
                return;
            }

            Vector2 to = npc.Center - Player.Center;
            float dist = to.Length();
            if (dist < ReleaseDistance)
            {
                // Дотянул — дальше удар древком решает сам гарпунщик
                Stop();
                return;
            }

            float speed = Math.Min(PullMax, PullStart + _ticks * PullAccel);
            Vector2 v = to / dist * Math.Min(speed, dist - ReleaseDistance + 2f);
            // В воде ваниль двигает игрока на полскорости — тянем вдвое, чтобы рывок был тот же
            if (Player.wet && !Player.merman && !Player.ignoreWater && !Player.trident && !Player.honeyWet && !Player.shimmerWet)
                v *= 2f;
            Player.velocity = v;
            Player.fallStart = (int)(Player.position.Y / 16f);
        }

        public override void UpdateDead()
        {
            _proj = -1;
            _rehookGrace = 0;
        }
    }
}
