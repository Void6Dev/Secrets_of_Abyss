using SoADev.Common.Utils;
using Terraria.ModLoader;

namespace SoADev.Content.Walls
{
    // Общая основа стен Ничьего берега: кадр выбирает PatternWall. Исходник листов — ~/.cache/soa-art/beach/walls.py
    public abstract class TideWall : ModWall
    {
        protected virtual int BlendWith => -1;

        public override bool WallFrame(int i, int j, bool randomizeFrame, ref int style, ref int frameNumber)
        {
            PatternWall.PickFrame(i, j, style, BlendWith);
            return false;
        }
    }
}
