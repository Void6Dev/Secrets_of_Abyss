using Microsoft.Xna.Framework;
using SoA.Common.Systems.Cooldowns;

namespace SoA.Content.Cooldowns
{
    // Тёплый осколок остыл и пока никого не вытащит (WarmShardPlayer)
    public class ColdShardCooldown : Cooldown
    {
        public override Color RingColor => new(150, 206, 214);
    }
}
