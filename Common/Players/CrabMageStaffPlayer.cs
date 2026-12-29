using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace SoADev.Common.Players
{
    // Посох краба-мага у игрока.
    // Перезарядка столба воды: после выпуска столба новый заряд можно начать только через
    // GeyserCooldownTicks. Пузыри ЛКМ она не трогает. Решение о новом заряде принимает только владелец.
    //
    // Посох в руках рисует и водит CrabStaffHoldout; здесь — то, что он делит с остальным кодом:
    //   OrbPosition — где сфера навершия в этом тике (пока HoldoutTicks > 0);
    //   PendingVolley — залп оплачен (CrabMageStaff.Shoot), пузыри уйдут в миг рывка посоха;
    //   SlamClock — удар посохом на отпускании заряда: ставит CrabStaffGeyser у всех клиентов;
    //   OrbFlash / OrbCharge / ReadyFlash — свечение сферы (косметика).
    public class CrabMageStaffPlayer : ModPlayer
    {
        public const int GeyserCooldownTicks = 60;
        public const int ReadyFlashTicks = 10;
        private const float FlashDecay = 0.12f;
        private const float ChargeDecay = 0.1f;

        public int GeyserCooldown;
        public float OrbFlash;
        public float OrbCharge;
        public int ReadyFlash;
        private int _chargeReported;

        public Vector2 OrbPosition;
        public int HoldoutTicks;
        public bool HoldoutActive => HoldoutTicks > 0;

        public bool PendingVolley;
        public IEntitySource VolleySource;
        public int VolleyDamage;
        public float VolleyKnockback;
        public float VolleySpeed;

        public int SlamClock = -1;
        public Vector2 SlamTarget;
        public float SlamPower;

        public bool GeyserReady => GeyserCooldown <= 0;

        public void ReportCharge(float power)
        {
            OrbCharge = power;
            _chargeReported = 2;
        }

        public void StartSlam(Vector2 target, float power)
        {
            SlamClock = 0;
            SlamTarget = target;
            SlamPower = power;
        }

        public override void PostUpdate()
        {
            if (GeyserCooldown > 0)
                GeyserCooldown--;

            if (HoldoutTicks > 0)
                HoldoutTicks--;
            else
                SlamClock = -1;

            if (Main.dedServ)
                return;
            OrbFlash = Math.Max(0f, OrbFlash - FlashDecay);
            if (ReadyFlash > 0)
                ReadyFlash--;
            if (_chargeReported > 0)
                _chargeReported--;
            else
                OrbCharge = Math.Max(0f, OrbCharge - ChargeDecay);
        }
    }
}
