using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Тело свиты рисует ваниль: низ кадра на Bottom + 4 + DrawOffsetY, середина кадра на Center.X.
    // Смаз и точки поз считаются от того же места, иначе они съехали бы с клешни
    internal static class CourtSprite
    {
        // Точка кадра (px, лист смотрит вправо) в мире. Ваниль отражает кадр при spriteDirection 1
        public static Vector2 Point(NPC npc, Vector2 point)
            => new(npc.Center.X - (point.X - npc.frame.Width / 2f) * npc.spriteDirection,
                npc.Bottom.Y - npc.frame.Height + 4f + npc.ModNPC.DrawOffsetY + npc.gfxOffY + point.Y);

        public static void DrawSmear(SpriteBatch spriteBatch, NPC npc, Texture2D sheet, int row, Vector2 screenPos, Color color)
        {
            Rectangle frame = new(0, row * npc.frame.Height, npc.frame.Width, npc.frame.Height);
            Vector2 at = new Vector2(npc.Center.X - frame.Width / 2f, npc.Bottom.Y - frame.Height + 4f + npc.ModNPC.DrawOffsetY + npc.gfxOffY) - screenPos;
            spriteBatch.Draw(sheet, at, frame, npc.GetAlpha(color), 0f, Vector2.Zero, npc.scale,
                npc.spriteDirection == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
        }
    }
}
