using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using Terraria.UI;
using SoADev.Common.Players;
using SoADev.Common.Utils;

namespace SoADev.Common.Graphics
{
    // Убийцы героя-утопленника (WarmShardPlayer.Killers), видно только ему: враг горит тёплым и обведён,
    // толща воды вокруг него расступается (uKillers в DrownedScreen.fx), а под боссом — сколько урона
    // осталось нанести, чтобы всплыть
    public class WarmShardMarks : ModSystem
    {
        public const int MaxLights = 8;                  // uKillers в DrownedScreen.fx
        private const float LightMargin = 18f;
        private const int OutlinePx = 2;
        private const float NumberDrop = 32f;            // под ванильной полоской здоровья: у боссов она кончается в 28 px от ног
        private const float NumberScale = 1.6f;
        private const float NumberRim = 3f;
        private const float NumberEdge = 28f;            // не ближе к краю экрана
        private const float PopDecay = 0.86f;

        private static readonly Color BodyWarm = new(255, 214, 150);
        private static readonly Color NumberFill = new(255, 226, 132);
        private static readonly Color NumberDark = new(18, 8, 6);

        private static readonly Vector2[] Around = { new(-1f, 0f), new(1f, 0f), new(0f, -1f), new(0f, 1f) };
        private static readonly Vector4[] Lights = new Vector4[MaxLights];
        private static readonly Dictionary<int, (int Need, float Pop)> Numbers = new();

        private static WarmShardPlayer Shard => Main.LocalPlayer.GetModPlayer<WarmShardPlayer>();

        private static bool Marked(NPC npc) => !Main.gameMenu && Shard.IsKiller(npc);

        // Для фильтра: центр и полуразмер убийц в пикселях видимой области, ближайшие к герою
        public static Vector4[] ScreenLights(Vector2 origin, bool flipped, float viewHeight)
        {
            Array.Clear(Lights);
            if (!Shard.Hunting)
                return Lights;
            var marked = new List<NPC>();
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (Shard.IsKiller(npc))
                    marked.Add(npc);
            }
            Vector2 hero = Main.LocalPlayer.Center;
            marked.Sort((a, b) => a.DistanceSQ(hero).CompareTo(b.DistanceSQ(hero)));
            for (int i = 0; i < Math.Min(marked.Count, MaxLights); i++)
            {
                Vector2 at = marked[i].Center - origin;
                if (flipped)
                    at.Y = viewHeight - at.Y;
                Lights[i] = new Vector4(at, marked[i].width * 0.5f + LightMargin, marked[i].height * 0.5f + LightMargin);
            }
            return Lights;
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;
            if (!Shard.Hunting)
            {
                Numbers.Clear();
                return;
            }
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (AttackSource.Body(npc) != npc || !Shard.BossNeed(npc, out int need))
                    continue;
                // Число вздрагивает от каждого удара
                bool known = Numbers.TryGetValue(npc.whoAmI, out var shown);
                Numbers[npc.whoAmI] = (need, !known || shown.Need != need ? 1f : shown.Pop * PopDecay);
            }
        }

        public override void ClearWorld() => Numbers.Clear();

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (Numbers.Count == 0)
                return;
            int index = layers.FindIndex(layer => layer.Name == "Vanilla: Entity Health Bars");
            layers.Insert(index + 1, new LegacyGameInterfaceLayer("SoADev: Warm Shard Need", () =>
            {
                DrawNumbers(Main.spriteBatch);
                return true;
            }, InterfaceScaleType.Game));
        }

        private static void DrawNumbers(SpriteBatch sb)
        {
            Vector2 screen = new(Main.screenWidth, Main.screenHeight);
            Vector2 reach = screen * 0.5f / Main.GameViewMatrix.Zoom - new Vector2(NumberEdge);
            DynamicSpriteFont font = FontAssets.MouseText.Value;
            foreach ((int index, (int need, float pop)) in Numbers)
            {
                NPC npc = Main.npc[index];
                if (!npc.active || !Shard.IsKiller(npc))
                    continue;
                string text = Math.Max(need, 1).ToString();
                Vector2 size = font.MeasureString(text);

                // При перевёрнутой гравитации низ экрана — там, где у врага верх
                Vector2 feet = Main.LocalPlayer.gravDir == -1f ? npc.Top : npc.Bottom;
                Vector2 at = Main.ReverseGravitySupport(feet + npc.netOffset - Main.screenPosition);
                at.Y += npc.gfxOffY + Main.NPCAddHeight(npc) + NumberDrop + size.Y * NumberScale * 0.5f;
                at = Vector2.Clamp(at, screen * 0.5f - reach, screen * 0.5f + reach).Floor();

                float scale = NumberScale * (1f + 0.3f * pop);
                for (int i = 0; i < 8; i++)
                    Digits(at + (MathHelper.PiOver4 * i).ToRotationVector2() * NumberRim, NumberDark);
                Digits(at, Color.Lerp(NumberFill, Color.White, pop));

                void Digits(Vector2 center, Color color)
                    => sb.DrawString(font, text, center, color, 0f, size * 0.5f, scale, SpriteEffects.None, 0f);
            }
        }

        private class KillerLook : GlobalNPC
        {
            public override void DrawEffects(NPC npc, ref Color drawColor)
            {
                if (!Marked(npc))
                    return;
                drawColor = Color.Lerp(drawColor, BodyWarm, 0.55f + 0.35f * Shard.Glow);
                Lighting.AddLight(npc.Center, WarmShardPlayer.ShardLight.ToVector3() * (0.45f + 0.45f * Shard.Glow));
            }

            public override bool PreDraw(NPC npc, SpriteBatch sb, Vector2 screenPos, Color drawColor)
            {
                if (Marked(npc) && Traceable(npc))
                    DrawOutline(sb, npc, screenPos);
                return true;
            }

            // Обводка строится по кадру ванильного листа. Боссам, червям и тем, кто рисует себя сам, хватает света
            private static bool Traceable(NPC npc)
                => !npc.boss && npc.realLife < 0 && npc.alpha < 128 && npc.frame.Width > 0 && TextureAssets.Npc[npc.type].IsLoaded
                    && (npc.ModNPC == null || npc.ModNPC.GetType().GetMethod(nameof(ModNPC.PreDraw))?.DeclaringType == typeof(ModNPC));

            private static void DrawOutline(SpriteBatch sb, NPC npc, Vector2 screenPos)
            {
                Texture2D sheet = TextureAssets.Npc[npc.type].Value;
                int frames = Math.Max(1, Main.npcFrameCount[npc.type]);
                // Та же точка, что у ванильной отрисовки обычного NPC (Main.DrawNPCDirect_Inner)
                Vector2 origin = new(sheet.Width / 2f, sheet.Height / frames / 2f);
                Vector2 at = new Vector2(npc.Center.X, npc.position.Y + npc.height - sheet.Height * npc.scale / frames + 4f
                    + origin.Y * npc.scale + Main.NPCAddHeight(npc) + npc.gfxOffY) - screenPos;
                SpriteEffects flip = npc.spriteDirection == 1 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
                Color color = WarmShardPlayer.ShardLight * (0.7f + 0.3f * Shard.Glow);
                foreach (Vector2 side in Around)
                    sb.Draw(SilhouetteCache.Get(sheet), at + side * OutlinePx, npc.frame, color, npc.rotation, origin, npc.scale, flip, 0f);
            }
        }
    }
}
