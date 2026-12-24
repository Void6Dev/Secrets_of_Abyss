using Terraria.ModLoader;

namespace SoA.Content.Projectiles.HandBell
{
    // Кровь, выпитая колоколом: каждые DrainPerLife здоровья врагов возвращают владельцу единицу.
    // На игроке, а не на снаряде: остаток не теряется при смене оружия. Ведёт только владелец
    public class HandBellPlayer : ModPlayer
    {
        private const int DrainPerLife = 50;

        private int _drained;

        // true — хватило хотя бы на единицу здоровья
        public bool Drink(int amount)
        {
            _drained += amount;
            int life = _drained / DrainPerLife;
            if (life <= 0)
                return false;
            _drained -= life * DrainPerLife;
            Player.Heal(life);
            return true;
        }
    }
}
