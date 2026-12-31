using Microsoft.Xna.Framework;
using Terraria;

namespace SoADev.Common.Utils
{
    // Общее чутьё морских тварей: где игрок окажется к моменту удара и как плыть, не упираясь в стены
    public static class SeaHunting
    {
        private static readonly float[] Turns = [0.5f, 1f, 1.6f, 2.3f];
        private const float ProbeStep = 12f;

        // Настоящий сдвиг игрока за тик: в воде игра проходит только половину velocity
        public static Vector2 Motion(Player player)
        {
            bool slowed = player.wet && !player.ignoreWater && !player.merman && !player.trident;
            return player.velocity * (slowed ? 0.5f : 1f);
        }

        // Точка упреждения. limit — не дальше стольких px от игрока: рывок в сторону всё ещё спасает
        public static Vector2 Lead(Player player, float ticks, float limit)
        {
            Vector2 shift = Motion(player) * ticks;
            float length = shift.Length();
            return player.Center + (length > limit ? shift * (limit / length) : shift);
        }

        // Ход мимо стен и поверхности: если впереди занято, берёт ближайший свободный поворот.
        // Из двух сторон — ту, куда уже плывёт, иначе металась бы перед стеной
        public static Vector2 SteerClear(NPC npc, Vector2 desired, float look)
        {
            Vector2 direction = desired.SafeNormalize(Vector2.Zero);
            if (direction == Vector2.Zero || Clear(npc, direction, look))
                return desired;

            foreach (float turn in Turns)
            {
                float side = Vector2.Dot(direction.RotatedBy(turn), npc.velocity) >= Vector2.Dot(direction.RotatedBy(-turn), npc.velocity) ? 1f : -1f;
                if (Clear(npc, direction.RotatedBy(turn * side), look))
                    return desired.RotatedBy(turn * side);
                if (Clear(npc, direction.RotatedBy(-turn * side), look))
                    return desired.RotatedBy(-turn * side);
            }
            return desired;
        }

        private static bool Clear(NPC npc, Vector2 direction, float look)
        {
            for (int i = 1; i <= 2; i++)
            {
                Vector2 at = npc.position + direction * (look * i / 2f);
                if (Collision.SolidCollision(at, npc.width, npc.height) || !Collision.WetCollision(at, npc.width, npc.height))
                    return false;
            }
            return true;
        }

        // Сколько px свободно от точки по направлению (не дальше length)
        public static float FreeRun(Vector2 from, Vector2 direction, float length, int size)
        {
            Vector2 corner = new(size / 2f);
            for (float run = ProbeStep; run < length; run += ProbeStep)
            {
                if (Collision.SolidCollision(from + direction * run - corner, size, size))
                    return run - ProbeStep;
            }
            return length;
        }

        // То же, но и край воды — преграда
        public static float WaterRun(Vector2 from, Vector2 direction, float length, int size)
        {
            Vector2 corner = new(size / 2f);
            for (float run = ProbeStep; run < length; run += ProbeStep)
            {
                Vector2 at = from + direction * run - corner;
                if (Collision.SolidCollision(at, size, size) || !Collision.WetCollision(at, size, size))
                    return run - ProbeStep;
            }
            return length;
        }

        // Есть ли вода в столбце под точкой, раньше чем дно
        public static bool WaterBelow(Vector2 at, int tiles)
        {
            Point start = at.ToTileCoordinates();
            for (int y = start.Y; y <= start.Y + tiles; y++)
            {
                if (!WorldGen.InWorld(start.X, y, 2) || WorldGen.SolidTile(start.X, y))
                    return false;
                if (Main.tile[start.X, y].LiquidAmount > 128)
                    return true;
            }
            return false;
        }

        // Сторона, где ближе вода (-1 или 1); 0 — рядом воды нет
        public static int WaterSide(Vector2 at, int tiles)
        {
            for (int x = 1; x <= tiles; x++)
            {
                if (WaterBelow(at + new Vector2(x * 16f, -32f), 12))
                    return 1;
                if (WaterBelow(at + new Vector2(x * -16f, -32f), 12))
                    return -1;
            }
            return 0;
        }
    }
}
