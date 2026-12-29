using System.Collections.Generic;
using System.Linq;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SoADev.Common.Players
{
    // Что персонаж уже получил из каждого мешка в текущем круге (Common/Systems/Loot/BagRounds).
    // Храним имена, а не номера: номера предметов модов меняются от запуска к запуску.
    // Мешки открывает сам игрок у себя, поэтому по сети это не ходит
    public class BagRoundsPlayer : ModPlayer
    {
        private const string SaveKey = "bagRounds";
        private static readonly HashSet<string> Nothing = [];

        private Dictionary<string, HashSet<string>> _got;

        public override void Initialize() => _got = [];

        public HashSet<string> Got(int bag) => _got.GetValueOrDefault(ItemID.Search.GetName(bag), Nothing);

        public void Set(int bag, HashSet<string> got)
        {
            string name = ItemID.Search.GetName(bag);
            if (got.Count == 0)
                _got.Remove(name);
            else
                _got[name] = got;
        }

        public override void SaveData(TagCompound tag)
        {
            if (_got.Count == 0)
                return;
            TagCompound bags = [];
            foreach ((string bag, HashSet<string> got) in _got)
                bags[bag] = got.ToList();
            tag[SaveKey] = bags;
        }

        public override void LoadData(TagCompound tag)
        {
            _got = [];
            foreach ((string bag, object _) in tag.GetCompound(SaveKey))
                _got[bag] = [.. tag.GetCompound(SaveKey).GetList<string>(bag)];
        }
    }
}
