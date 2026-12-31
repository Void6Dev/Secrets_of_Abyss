using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Players;
using SoADev.Content.Items.Weapons;

namespace SoADev.Content.Projectiles
{
    // Бар угольков над головой, пока Инферно-сюрикен в руке: три клыка с его лезвий. Жар поднимается
    // от основания к острию, разгоревшийся целиком клык вспыхивает белым, полный бар горит:
    // следующий бросок выпустит кометы. Рисуется только своему игроку
    public class InfernoEmberBarLayer : PlayerDrawLayer
    {
        private const float HeadGap = 14f;

        // Кадры листа сверху вниз: холодный, горячий, дальше полный с языками огня
        private const int Cold = 0, Hot = 1, Burning = 2;
        private const int Frames = 6;
        private static readonly int[] FlameTicks = [6, 5, 7, 5];

        // Клыки в кадре, в арт-пикселях
        private const int Cell = 2;
        private const int MetalBottom = 13;
        private static readonly int[] ClawLeft = [0, 7, 14, 23];   // последнее — правый край кадра
        private static readonly int[] ClawTop = [5, 6, 4];

        private static Asset<Texture2D> _sheet;

        public override void Load()
        {
            if (!Main.dedServ)
                _sheet = ModContent.Request<Texture2D>("SoADev/Assets/Textures/UI/EmberBar");
        }

        public override void Unload() => _sheet = null;

        public override Position GetDefaultPosition() => new AfterParent(PlayerDrawLayers.HeldItem);

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            return !Main.gameMenu && player.whoAmI == Main.myPlayer && !player.dead
                && player.HeldItem.type == ModContent.ItemType<InfernoShuriken>();
        }

        // Левый верхний угол кадра в мире, на сетке 2×2. При перевёрнутой гравитации экран отражён
        // и голова у нижнего края героя: кадр встаёт под ним и рисуется вверх ногами
        private static Vector2 Corner(Player player, int width, int height)
        {
            float gap = HeadGap + player.GetModPlayer<InfernoShurikenPlayer>().ExtraLift;
            float top = player.gravDir == -1f
                ? player.Bottom.Y + player.gfxOffY + gap
                : player.Top.Y + player.gfxOffY - gap - height;
            return new Vector2(MathF.Floor((player.Center.X - width / 2f) / Cell) * Cell, MathF.Floor(top / Cell) * Cell);
        }

        // Середина клыка в мире: сюда летит уголёк
        public static Vector2 SlotCenter(Player player, int slot)
        {
            int width = ClawLeft[^1] * Cell;
            int height = _sheet.Value.Height / Frames;
            float y = (ClawTop[slot] + MetalBottom) / 2f * Cell;
            return Corner(player, width, height)
                + new Vector2((ClawLeft[slot] + ClawLeft[slot + 1]) / 2f * Cell, player.gravDir == -1f ? height - y : y);
        }

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            if (drawInfo.shadow != 0f)
                return;

            Player player = drawInfo.drawPlayer;
            var shuriken = player.GetModPlayer<InfernoShurikenPlayer>();
            Texture2D sheet = _sheet.Value;
            int height = sheet.Height / Frames;
            bool flipped = player.gravDir == -1f;
            Vector2 corner = Corner(player, sheet.Width, height) - Main.screenPosition;
            var cache = drawInfo.DrawDataCache;

            if (shuriken.FullTicks > 0)
            {
                Part(sheet, Burning + FlameFrame(shuriken.FullTicks), new Rectangle(0, 0, sheet.Width, height), Color.White);
            }
            else
            {
                Part(sheet, Cold, new Rectangle(0, 0, sheet.Width, height), Color.White);
                for (int i = 0; i < InfernoShurikenPlayer.MaxEmbers; i++)
                {
                    float level = MathHelper.Clamp(shuriken.ShownHalves / InfernoShurikenPlayer.HalvesPerEmber - i, 0f, 1f);
                    int rows = (int)MathF.Round(level * (MetalBottom - ClawTop[i]));
                    if (rows == 0)
                        continue;
                    int heatTop = (MetalBottom - rows) * Cell;
                    Part(sheet, Hot, Claw(i, heatTop, height), Color.White);
                    if (level < 1f)
                        Part(sheet, Burning, Claw(i, heatTop, heatTop + Cell), Color.White);   // светлая кромка жара
                }
            }

            if (shuriken.Flash > 0f)
                Part(SilhouetteCache.Get(sheet), Hot, Claw(shuriken.FlashSlot, 0, height), SoAVfx.Additive(Color.White) * shuriken.Flash);

            void Part(Texture2D texture, int frame, Rectangle area, Color color)
            {
                float y = flipped ? height - area.Bottom : area.Y;
                Rectangle source = area with { Y = frame * height + area.Y };
                cache.Add(new DrawData(texture, corner + new Vector2(area.X, y), source, color, 0f, Vector2.Zero, 1f,
                    flipped ? SpriteEffects.FlipVertically : SpriteEffects.None) { ignorePlayerRotation = true });     // герой наклоняется, бар — нет
            }
        }

        private static Rectangle Claw(int slot, int top, int bottom)
            => new(ClawLeft[slot] * Cell, top, (ClawLeft[slot + 1] - ClawLeft[slot]) * Cell, bottom - top);

        private static int FlameFrame(int ticks)
        {
            int loop = 0;
            foreach (int frameTicks in FlameTicks)
                loop += frameTicks;
            ticks %= loop;
            int frame = 0;
            while (ticks >= FlameTicks[frame])
                ticks -= FlameTicks[frame++];
            return frame;
        }
    }
}
