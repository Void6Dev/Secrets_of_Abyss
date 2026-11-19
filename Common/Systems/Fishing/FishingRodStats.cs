using Terraria;

namespace SoA.Common.Systems.Fishing
{
    // Удочка, у которой характеристики схватки заданы вручную, а не выведены из силы ловли
    public interface IFightingRod
    {
        FishingRodStats FightStats { get; }
    }

    // Как удочка держит рыбу. LineStrength — делитель нагрева лески: чем выше, тем дольше
    // можно тянуть изо всех сил. ReelSpeed — скорость подмотки (влияет на треть, чтобы
    // схватка не сжималась ниже 15 секунд). Sensitivity расширяет угол, в котором тяга
    // считается попавшей в стрелку, и удлиняет предупреждение перед рывком и окно,
    // за которое раскалённая леска ещё успевает остыть
    public readonly record struct FishingRodStats(float LineStrength, float ReelSpeed, float Sensitivity)
    {
        // Выведенные характеристики растут только до Золотой удочки. Чужая удочка с силой
        // 80 держит рыбу как Золотая: сила ловли решает, что клюёт, а не как оно тянет
        private const int MaxDerivedPower = 50;

        // Удочка ли это. Пустой слот (воздух) в Террарии несёт fishingPole = 1 по умолчанию,
        // поэтому одного fishingPole > 0 мало: с пустой рукой начинался замах
        public static bool IsRod(Item item) => item != null && !item.IsAir && item.fishingPole > 0;

        public static FishingRodStats For(Item rod)
            => rod.ModItem is IFightingRod fightingRod ? fightingRod.FightStats : Derived(rod.fishingPole);

        // Деревянная (5): 0.97 / 0.84 / 0.92. Золотая (50): 1.15 / 1.2 / 1.1
        public static FishingRodStats Derived(int power)
        {
            float p = System.Math.Clamp(power, 0, MaxDerivedPower);
            return new FishingRodStats(0.95f + p / 250f, 0.8f + p / 125f, 0.9f + p / 250f);
        }
    }
}
