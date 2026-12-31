using System;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace SoADev.Common.Players
{
    // То, что переживает отдельные броски Инферно-сюрикена: угольки и откат.
    // Уголёк вылетает из врага, в которого попал сюрикен, один раз за бросок (InfernoShurikenProjectile → InfernoEmber):
    // раскалённый добела приносит целый, остальные — половину. На полном баре следующий бросок
    // тратит угольки на три кометы (InfernoShurikenHeld.Launch).
    // Решает всё владелец; бар над головой (InfernoEmberBarLayer) рисуется только ему
    public class InfernoShurikenPlayer : ModPlayer
    {
        public const int MaxEmbers = 3;
        public const int HalvesPerEmber = 2;
        public const int MaxHalves = MaxEmbers * HalvesPerEmber;

        private const float HeatPerTick = 1f / 6f;   // бар дорастает до набранного на глазах
        private const int FlashDuration = 12;
        private const float LiftPerTick = 3f;

        public int halves;     // набранные половинки угольков
        public int cooldown;   // только у владельца: короткая пауза между бросками, пока идёт — новый замах не начинается

        // Показ бара
        public float ShownHalves { get; private set; }
        public int FlashSlot { get; private set; } = -1;   // уголёк, который только что разгорелся целиком
        public float Flash => _flashTicks / (float)FlashDuration;
        public int FullTicks { get; private set; }         // сколько бар уже горит полным
        public float ExtraLift { get; private set; }       // бар уступает место пузырю воздуха (AirGauge)
        private int _flashTicks;

        public bool Full => halves >= MaxHalves;

        public override void PostUpdate()
        {
            if (cooldown > 0)
                cooldown--;
            if (_flashTicks > 0)
                _flashTicks--;

            int shownBefore = (int)(ShownHalves / HalvesPerEmber);
            ShownHalves = Math.Min(halves, ShownHalves + HeatPerTick);
            int shownNow = (int)(ShownHalves / HalvesPerEmber);
            if (shownNow > shownBefore)
            {
                FlashSlot = shownNow - 1;
                _flashTicks = FlashDuration;
            }
            FullTicks = ShownHalves >= MaxHalves ? FullTicks + 1 : 0;

            const float airGaugeHeight = 30f;
            float lift = Player.breath < Player.breathMax ? airGaugeHeight : 0f;
            ExtraLift = lift > ExtraLift ? Math.Min(lift, ExtraLift + LiftPerTick) : Math.Max(lift, ExtraLift - LiftPerTick);
        }

        public void OnShurikenCaught() => cooldown = 0;

        public void AddHalves(int count) => halves = Math.Min(halves + count, MaxHalves);

        public void SpendEmbers()
        {
            halves = 0;
            ShownHalves = 0f;
            FullTicks = 0;
            _flashTicks = 0;
        }

        // Угольки сгорают со смертью
        public override void Kill(double damage, int hitDirection, bool pvp, PlayerDeathReason damageSource) => SpendEmbers();
    }
}
