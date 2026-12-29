using System;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;

namespace SoADev.Common.Players
{
    // То, что переживает отдельные броски Инферно-сюрикена: угольки и откат.
    // Угольки приносят враги, сгоревшие от огня сюрикена (InfernoEmberGlobalNPC → InfernoEmber);
    // на полном счётчике следующий бросок тратит их на три кометы (InfernoShurikenHeld.Launch).
    // Решает всё владелец; счётчик над головой (InfernoEmberCounterLayer) рисуется только ему
    public class InfernoShurikenPlayer : ModPlayer
    {
        public const int MaxEmbers = 3;

        public int embers;
        public int cooldown;   // только у владельца: короткая пауза между бросками, пока идёт — новый замах не начинается
        public int gainFlash;  // тиков вспышки ячейки, в которую только что влетел уголёк
        public int gainSlot = -1;

        public bool Full => embers >= MaxEmbers;

        public override void PostUpdate()
        {
            if (cooldown > 0)
                cooldown--;
            if (gainFlash > 0)
                gainFlash--;
        }

        public void OnShurikenCaught() => cooldown = 0;

        public void AddEmber()
        {
            if (embers >= MaxEmbers)
                return;
            gainSlot = embers;
            embers++;
            gainFlash = 12;
        }

        public void SpendEmbers() => embers = 0;

        // Угольки сгорают со смертью
        public override void Kill(double damage, int hitDirection, bool pvp, PlayerDeathReason damageSource) => embers = 0;
    }
}
