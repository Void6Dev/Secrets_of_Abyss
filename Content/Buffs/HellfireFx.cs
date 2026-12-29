using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics.Shaders;
using SoADev.Common.Graphics;

namespace SoADev.Content.Buffs
{
    // Враг собран из частей, и его кадр с телом не совпадает: огонь по кадру ему не рисуем. Свой он рисует сам,
    // сила — HellFireGlobalNPC.OpacityOf
    public interface IOwnHellfire
    {
    }

    // Отрисовка адского пламени на враге (HellfireAura.fx). Огонь берёт форму из текущего
    // кадра NPC, поэтому годится только врагам, которых игра рисует обычным листом кадров
    public static class HellfireFx
    {
        private const float Margin = 6f;

        // Можно ли строить огонь по кадру: у рисованных по частям (боссы, черви) кадр не совпал бы с телом
        public static bool CanTrace(NPC npc)
            => !npc.boss && npc.realLife < 0 && npc.ModNPC is not IOwnHellfire && npc.frame.Width > 0 && npc.frame.Height > 0
               && TextureAssets.Npc[npc.type].IsLoaded;

        // Высота языков над краем: от размера врага, в разумных пределах
        public static float ReachFor(NPC npc) => MathHelper.Clamp(npc.height * npc.scale * 0.5f, 12f, 28f);

        // Языки за врагом. Звать до отрисовки NPC (PreDraw)
        public static void DrawFlames(SpriteBatch sb, NPC npc, float opacity)
            => Draw(sb, npc, opacity, "SoADev:HellfireFlame", ReachFor(npc));

        // Раскалённая кромка поверх спрайта. Звать после отрисовки NPC (PostDraw)
        public static void DrawRim(SpriteBatch sb, NPC npc, float opacity)
            => Draw(sb, npc, opacity, "SoADev:HellfireRim", 0f);

        private static void Draw(SpriteBatch sb, NPC npc, float opacity, string shaderKey, float reach)
        {
            Texture2D sheet = TextureAssets.Npc[npc.type].Value;
            Rectangle frame = npc.frame;

            // Та же точка, что у ванильной отрисовки обычного NPC (Main.DrawNPCDirect_Inner)
            int frameCount = Math.Max(1, Main.npcFrameCount[npc.type]);
            Vector2 origin = new(sheet.Width / 2f, sheet.Height / frameCount / 2f);
            Vector2 pivot = new(npc.Center.X,
                npc.position.Y + npc.height - sheet.Height * npc.scale / frameCount + 4f + origin.Y * npc.scale
                + Main.NPCAddHeight(npc) + npc.gfxOffY);

            // Квад охватывает повёрнутый кадр с запасом и языки над ним
            float radius = new Vector2(Math.Max(origin.X, frame.Width - origin.X), Math.Max(origin.Y, frame.Height - origin.Y)).Length()
                * npc.scale + Margin;
            Vector2 topLeft = pivot - new Vector2(radius, radius + reach);
            topLeft = new Vector2(MathF.Floor(topLeft.X / 2f) * 2f, MathF.Floor(topLeft.Y / 2f) * 2f);
            Vector2 size = new(radius * 2f + 2f, radius * 2f + reach + 2f);
            size = new Vector2(MathF.Ceiling(size.X / 2f) * 2f, MathF.Ceiling(size.Y / 2f) * 2f);

            MiscShaderData shader = GameShaders.Misc[shaderKey];
            var p = shader.Shader.Parameters;
            p["uSizePx"]?.SetValue(size);
            p["uPivot"]?.SetValue(pivot - topLeft);
            p["uRot"]?.SetValue(new Vector2(MathF.Cos(-npc.rotation), MathF.Sin(-npc.rotation)));
            p["uScale"]?.SetValue(Math.Max(npc.scale, 0.01f));
            p["uFlip"]?.SetValue(npc.spriteDirection == 1 ? -1f : 1f);
            p["uOrigin"]?.SetValue(origin);
            p["uFrame"]?.SetValue(new Vector4(frame.X, frame.Y, frame.Width, frame.Height));
            p["uTexSize"]?.SetValue(sheet.Size());
            p["uReach"]?.SetValue(reach);
            p["uSeed"]?.SetValue(npc.whoAmI * 0.137f % 1f);
            shader.UseOpacity(opacity);
            shader.Apply();
            SoAVfx.BindNoise();
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[2] = sheet;
            device.SamplerStates[2] = SamplerState.PointClamp;

            Texture2D quad = SoAVfx.Quad;
            Main.EntitySpriteDraw(quad, topLeft - Main.screenPosition, null, Color.White, 0f, Vector2.Zero,
                size / quad.Size(), SpriteEffects.None, 0);
        }
    }
}
