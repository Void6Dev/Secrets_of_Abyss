using System;
using Terraria;
using Terraria.ModLoader;
using SoADev.Content.Buffs;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Common.Players
{
    // Игрок, из которого пьёт тинная пиявка: она не ранит, а забирает максимальное здоровье.
    // Выпитое возвращается само, понемногу, когда на игроке не висит ни одной пиявки.
    // Глотки считает сама пиявка на каждой стороне (её ИИ идёт везде одинаково), здоровье
    // режется через ModifyMaxStats. Рывок (любой ванильный dash) стряхивает всех пиявок:
    // dashDelay знает только клиент владельца, поэтому серверу уходит пакет
    public class LeechDrainPlayer : ModPlayer
    {
        private const float MaxDrainFraction = 0.5f;    // больше половины базового здоровья не выпить
        private const int RecoverDelay = 180;           // после последней пиявки — пауза, потом возврат
        private const float RecoverPerTick = 2f / 60f;  // 2 ед. макс. здоровья в секунду

        private int _heldTicks;
        private int _sinceHeld;
        private bool _wasDashing;

        public float Drained { get; private set; }

        public bool Held => _heldTicks > 0;

        // Сколько ещё можно выпить из этого игрока
        public float Room => Math.Max(0f, Player.statLifeMax * MaxDrainFraction - Drained);

        // Пиявка зовёт каждый тик, пока присосана
        public void Hold() => _heldTicks = 2;

        public void Drink(float amount) => Drained += amount;

        public override void ModifyMaxStats(out StatModifier health, out StatModifier mana)
        {
            base.ModifyMaxStats(out health, out mana);
            health.Flat -= (int)Drained;
        }

        public override void PostUpdate()
        {
            if (_heldTicks > 0)
            {
                _heldTicks--;
                _sinceHeld = 0;
            }
            else if (Drained > 0f && ++_sinceHeld > RecoverDelay)
            {
                Drained = Math.Max(0f, Drained - RecoverPerTick);
            }

            if (Player.whoAmI != Main.myPlayer)
                return;

            ShowDebuff();

            bool dashing = Player.dashDelay < 0;
            if (dashing && !_wasDashing && Held)
                MireLeech.ShakeOff(Player.whoAmI);
            _wasDashing = dashing;
        }

        // Время дебаффа — сколько ждать, пока вернётся всё выпитое (пока пьют — растёт)
        private void ShowDebuff()
        {
            int type = ModContent.BuffType<BloodLossDebuff>();
            if (Drained <= 0f)
            {
                Player.ClearBuff(type);
                return;
            }

            int ticks = Math.Max(2, Math.Max(0, RecoverDelay - _sinceHeld) + (int)(Drained / RecoverPerTick));
            int index = Player.FindBuffIndex(type);
            if (index < 0)
                Player.AddBuff(type, ticks, quiet: true);
            else
                Player.buffTime[index] = ticks;
        }

        public override void UpdateDead()
        {
            Drained = 0f;
            _heldTicks = 0;
            _sinceHeld = 0;
        }
    }
}
