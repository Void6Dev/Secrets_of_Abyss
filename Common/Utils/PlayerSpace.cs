using Microsoft.Xna.Framework;
using Terraria;

namespace SoADev.Common.Utils
{
    // Стоит ли кто-нибудь там, где сейчас вырастет или сдвинется стена
    public static class PlayerSpace
    {
        // Живой игрок в прямоугольнике мира или ближе clearance px к нему
        public static bool Occupied(Rectangle area, int clearance)
        {
            area.Inflate(clearance, clearance);
            foreach (Player player in Main.ActivePlayers)
                if (!player.dead && player.Hitbox.Intersects(area))
                    return true;
            return false;
        }
    }
}
