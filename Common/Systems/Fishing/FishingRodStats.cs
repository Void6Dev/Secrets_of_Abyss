using System;
using Terraria;
using Terraria.DataStructures;
using SoA.Common.Players;

namespace SoA.Common.Systems.Fishing
{
    // Удочка, которая держит рыбу лучше, чем дала бы одна сила ловли: её множители
    // ложатся поверх выведенных характеристик
    public interface IFightingRod
    {
        FishingRodStats FightBonus { get; }
    }

    // Как снасть держит рыбу. LineStrength — делитель нагрева лески: чем выше, тем дольше
    // можно тянуть изо всех сил. ReelSpeed — скорость подмотки (влияет на треть, чтобы
    // схватка не сжималась слишком сильно). Sensitivity расширяет угол, в котором тяга
    // считается попавшей в стрелку, и удлиняет предупреждение перед манёвром и окно,
    // за которое раскалённая леска ещё успевает остыть.
    //
    // Считается от полной силы ловли — удочка, наживка, аксессуары, зелья, удачный заброс:
    // всё, во что игрок вложился, помогает и в схватке. Рыба по ступеням мира крепнет
    // быстрее, чем растёт снасть, поэтому снаряжение смягчает рост, но не гасит его
    public readonly record struct FishingRodStats(float LineStrength, float ReelSpeed, float Sensitivity)
    {
        // Выше этой силы ловли снасть в схватке уже не крепнет
        private const int MaxCountedPower = 200;

        public static readonly FishingRodStats Neutral = new(1f, 1f, 1f);

        // Удочка ли это. Пустой слот (воздух) в Террарии несёт fishingPole = 1 по умолчанию,
        // поэтому одного fishingPole > 0 мало: с пустой рукой начинался замах
        public static bool IsRod(Item item) => item != null && !item.IsAir && item.fishingPole > 0;

        public static FishingRodStats For(Player player)
        {
            Item rod = player.HeldItem;
            FishingRodStats stats = Derived(IsRod(rod) ? PowerOf(player) : 0);
            if (rod?.ModItem is IFightingRod fightingRod)
                stats *= fightingRod.FightBonus;
            return stats * player.GetModPlayer<FishingFightPlayer>().GearBonus;
        }

        // Подсечка съела последнюю наживку — ванилла считает силу нулём, а снасть-то та же
        private static int PowerOf(Player player)
        {
            PlayerFishingConditions conditions = player.GetFishingConditions();
            return conditions.FinalFishingLevel > 0 ? conditions.FinalFishingLevel : conditions.PolePower + player.fishingSkill;
        }

        // Деревянная удочка с подмастерской наживкой (20): 0.93 / 0.92 / 0.93.
        // Золотая с мастерской наживкой, серьгой и зельем (~125): 1.11 / 1.27 / 1.11.
        // Предел (200): 1.23 / 1.52 / 1.23
        public static FishingRodStats Derived(int power)
        {
            float p = Math.Clamp(power, 0, MaxCountedPower);
            return new FishingRodStats(0.9f + p / 600f, 0.85f + p / 300f, 0.9f + p / 600f);
        }

        // Множитель в подсказку: 1.15 -> 15
        public static int Percent(float multiplier) => (int)MathF.Round((multiplier - 1f) * 100f);

        public static FishingRodStats operator *(FishingRodStats a, FishingRodStats b)
            => new(a.LineStrength * b.LineStrength, a.ReelSpeed * b.ReelSpeed, a.Sensitivity * b.Sensitivity);
    }
}
