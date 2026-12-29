using Terraria.ModLoader;

namespace SoADev.Content.Projectiles.MotherTongue
{
    // Кровь, выпитая колоколом: каждые DrainPerLife здоровья врагов возвращают владельцу единицу.
    // На игроке, а не на снаряде: остаток не теряется при смене оружия. Ведёт только владелец
    public class MotherTonguePlayer : ModPlayer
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
