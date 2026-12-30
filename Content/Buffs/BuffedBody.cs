using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;

namespace SoADev.Content.Buffs
{
    // Враг рисует свой кадр сам, не там и не так, как это делает игра: пламя и вспышки, построенные снаружи
    // по NPC.frame, легли бы мимо тела или задом наперёд. Такой враг рисует тело через BuffedBody.Draw
    public interface IDrawsOwnBody
    {
    }

    // Тела бывает не видно: зарылся, притаился. Тогда на нём нет ни огня, ни вспышек, и пыль его не выдаёт
    public interface IHidesBody
    {
        bool BodyHidden { get; }
    }

    // Как лежит кадр: точка в мире, а остальное — те же числа, что уходят в SpriteBatch.Draw
    public readonly record struct BodyPose(Texture2D Sheet, Vector2 At, Rectangle Frame, float Rotation, Vector2 Origin, Vector2 Scale,
        SpriteEffects Flip)
    {
        // Та же точка, что у ванильной отрисовки обычного NPC (Main.DrawNPCDirect_Inner)
        public static BodyPose Vanilla(NPC npc)
        {
            Texture2D sheet = TextureAssets.Npc[npc.type].Value;
            int frameCount = Math.Max(1, Main.npcFrameCount[npc.type]);
            Vector2 origin = new(sheet.Width / 2f, sheet.Height / frameCount / 2f);
            Vector2 at = new(npc.Center.X,
                npc.position.Y + npc.height - sheet.Height * npc.scale / frameCount + 4f + origin.Y * npc.scale
                + Main.NPCAddHeight(npc) + npc.gfxOffY);
            return new BodyPose(sheet, at, npc.frame, npc.rotation, origin, new Vector2(npc.scale),
                npc.spriteDirection == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None);
        }
    }

    public static class BuffedBody
    {
        public static bool IsHidden(NPC npc) => npc.ModNPC is IHidesBody { BodyHidden: true };

        // Вместо голого Draw у IDrawsOwnBody. at — та же экранная точка
        public static void Draw(SpriteBatch sb, NPC npc, Texture2D sheet, Vector2 at, Rectangle frame, Color color, float rotation,
            Vector2 origin, Vector2 scale, SpriteEffects flip)
        {
            var pose = new BodyPose(sheet, at + Main.screenPosition, frame, rotation, origin, scale, flip);
            float fire = HellFireGlobalNPC.OpacityOf(npc);
            if (fire > 0f)
                HellfireFx.DrawFlames(sb, npc, pose, fire);
            sb.Draw(sheet, at, frame, color, rotation, origin, scale, flip, 0f);
            if (npc.TryGetGlobalNPC(out LavaExplosionGlobalNPC mark))
                mark.DrawHitFlash(sb, pose);
            if (fire > 0f)
                HellfireFx.DrawRim(sb, npc, pose, fire);
        }
    }
}
