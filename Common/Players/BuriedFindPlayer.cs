using System;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Common.Systems.Loot;

namespace SoADev.Common.Players
{
    // Сколько ям игрок выкопал в ожидании первого мушкетона: тот гарантированно лежит в 4-й, 5-й или 6-й
    // (BuriedFindLoot). Счёт ведёт и сохраняет владелец, серверу номер ямы уходит с просьбой копать
    public class BuriedFindPlayer : ModPlayer
    {
        private int _holes;
        private bool _gunFound;

        // Номер ямы, которую игрок копает сейчас; 0 — мушкетон уже был
        public int WaitingHole => _gunFound ? 0 : _holes + 1;

        public void CountHole(bool gun)
        {
            _gunFound |= gun;
            _holes = Math.Min(_holes + 1, BuriedFindLoot.GunLastHole);
        }

        public override void SaveData(TagCompound tag)
        {
            if (_holes > 0)
                tag["buriedHoles"] = _holes;
            if (_gunFound)
                tag["buriedGunFound"] = true;
        }

        public override void LoadData(TagCompound tag)
        {
            _holes = Math.Clamp(tag.GetInt("buriedHoles"), 0, BuriedFindLoot.GunLastHole);
            _gunFound = tag.GetBool("buriedGunFound");
        }
    }
}
