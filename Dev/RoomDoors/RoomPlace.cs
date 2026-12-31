using Microsoft.Xna.Framework;
using SoADev.Common.Systems;
using Terraria;

namespace SoADev.Dev.RoomDoors
{
    // Где во втором мире разворачивать комнату. Системы мода узнают свои места по координатам (море у края, озеро
    // в джунглях, зоны зрения), а координаты у миров общие — поэтому комната встаёт посередине мира на глубине
    // пещер, в стороне от всего, что мод там отметил. Место зависит только от мира и размера комнаты
    internal static class RoomPlace
    {
        private const int Step = 60;
        private const int Clearance = 100;          // с запасом на экран: задники мода видны издалека

        public static Rectangle For(Point size)
        {
            int middleX = Main.maxTilesX / 2, middleY = ((int)Main.rockLayer + Main.UnderworldLayer) / 2;
            var home = new Rectangle(middleX - size.X / 2, middleY - size.Y / 2, size.X, size.Y);
            for (int shift = 0; shift < Main.maxTilesX / 4; shift += Step)
            {
                foreach (int side in new[] { 1, -1 })
                {
                    Rectangle area = home;
                    area.X += shift * side;
                    if (IsFree(area))
                        return area;
                }
            }
            return home;
        }

        private static bool IsFree(Rectangle area)
        {
            area.Inflate(Clearance, Clearance);
            return !SightZoneSystem.AnyNear(area)
                && !area.Intersects(SkullRoomSystem.Room)
                && !area.Intersects(ShimmerVaultSystem.Chamber)
                && !area.Intersects(ShimmerVaultSystem.Neck);
        }
    }
}
