using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoA.Common.Systems.Fishing;

namespace SoA.Common.Players
{
    // В каких водах герой хоть раз что-то вытащил: такие страницы журнала открыты ему всегда.
    // Место известно только на броске, а пойман ли улов — только при выдаче, поэтому
    // запись в два шага
    public class LogbookPlayer : ModPlayer
    {
        private readonly HashSet<string> _fished = new();
        private string _bitingAt;

        public bool HasFished(string water) => _fished.Contains(water);

        public override void CatchFish(FishingAttempt attempt, ref int itemDrop, ref int npcSpawn,
            ref AdvancedPopupRequest sonar, ref Vector2 sonarPosition)
        {
            if (!CatchOdds.Rolling)
                _bitingAt = FishingWaters.At(Player, attempt).Key;
        }

        public override void ModifyCaughtFish(Item fish)
        {
            if (_bitingAt != null)
                _fished.Add(_bitingAt);
        }

        public override void SaveData(TagCompound tag)
        {
            if (_fished.Count > 0)
                tag["fishedWaters"] = _fished.ToList();
        }

        public override void LoadData(TagCompound tag)
        {
            _fished.Clear();
            _fished.UnionWith(tag.GetList<string>("fishedWaters"));
        }
    }
}
