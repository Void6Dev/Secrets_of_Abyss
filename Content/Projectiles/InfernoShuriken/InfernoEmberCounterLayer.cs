using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Players;
using SoADev.Content.Items.Weapons;

namespace SoADev.Content.Projectiles
{
    // Счётчик угольков над головой, пока Инферно-сюрикен в руке: три ячейки, набранные горят.
    // Уголёк влетает в свою ячейку — она вспыхивает белым. Полный счётчик переливается:
    // следующий бросок выпустит кометы. Пиксель-арт на сетке 2×2; рисуется только своему игроку
    public class InfernoEmberCounterLayer : PlayerDrawLayer
    {
        private const int Pip = 4;
        private const int Gap = 2;
        private const float Lift = 12f;               // над макушкой

        private static readonly Color Frame = new(25, 26, 32);
        private static readonly Color FullFrame = new(138, 2, 41);
        private static readonly Color Empty = new(59, 61, 77);
        private static readonly Color Orange = new(254, 121, 2);
        private static readonly Color Yellow = new(253, 221, 3);
        private static readonly Color White = new(255, 248, 214);

        public override Position GetDefaultPosition() => new AfterParent(PlayerDrawLayers.HeldItem);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            return player.whoAmI == Main.myPlayer && !player.dead && player.HeldItem.type == ModContent.ItemType<InfernoShuriken>();
        }

        // Левый верхний угол ячейки i в мире, на сетке 2×2
        private static Vector2 SlotTopLeft(Player player, int i)
        {
            int max = InfernoShurikenPlayer.MaxEmbers;
            float width = max * Pip + (max - 1) * Gap;
            // Вверх ногами макушка снизу
            Vector2 origin = player.gravDir == -1f
                ? player.Bottom + new Vector2(-width / 2f, player.gfxOffY + Lift)
                : player.Top + new Vector2(-width / 2f, player.gfxOffY - Lift - Pip);
            origin = new Vector2(MathF.Floor(origin.X / 2f) * 2f, MathF.Floor(origin.Y / 2f) * 2f);
            return origin + new Vector2(i * (Pip + Gap), 0f);
        }

        // Куда летит уголёк
        public static Vector2 SlotCenter(Player player, int i) => SlotTopLeft(player, i) + new Vector2(Pip / 2f);

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            if (drawInfo.shadow != 0f)
                return;
            Player player = drawInfo.drawPlayer;
            var shurikenPlayer = player.GetModPlayer<InfernoShurikenPlayer>();
            bool full = shurikenPlayer.Full;
            bool pulse = full && Main.GameUpdateCount / 8 % 2 == 0;

            for (int i = 0; i < InfernoShurikenPlayer.MaxEmbers; i++)
            {
                Vector2 at = SlotTopLeft(player, i);
                bool lit = i < shurikenPlayer.embers;
                bool flash = lit && shurikenPlayer.gainFlash > 0 && shurikenPlayer.gainSlot == i;
                Rect(ref drawInfo, at - new Vector2(2f), Pip + 4, Pip + 4, full ? FullFrame : Frame);
                Rect(ref drawInfo, at, Pip, Pip, flash ? White : lit ? (pulse ? Yellow : Orange) : Empty);
                if (lit && !flash)
                    Rect(ref drawInfo, at, 2, 2, pulse ? White : Yellow);
            }
        }

        private static void Rect(ref PlayerDrawSet drawInfo, Vector2 worldTopLeft, int w, int h, Color color)
        {
            Texture2D quad = SoAVfx.Quad;
            drawInfo.DrawDataCache.Add(new DrawData(quad, worldTopLeft - Main.screenPosition, null, color, 0f, Vector2.Zero,
                new Vector2(w / (float)quad.Width, h / (float)quad.Height), SpriteEffects.None));
        }
    }
}
