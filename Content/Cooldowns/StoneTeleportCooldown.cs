using Microsoft.Xna.Framework;
using SoADev.Common.Systems.Cooldowns;

namespace SoADev.Content.Cooldowns
{
    // Портальный камень ещё не перенесёт: ни к своему порталу, ни к союзнику (PortalStonePlayer)
    public class StoneTeleportCooldown : Cooldown
    {
        public override Color RingColor => new(170, 112, 255);
    }
}
