using Microsoft.Xna.Framework;
using SoADev.Common.Systems.Cooldowns;

namespace SoADev.Content.Cooldowns
{
    // Тёплый осколок остыл и пока никого не вытащит (WarmShardPlayer)
    public class ColdShardCooldown : Cooldown
    {
        public override Color RingColor => new(150, 206, 214);
    }
}
