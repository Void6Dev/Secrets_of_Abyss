using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;
using Terraria.UI;

namespace SoADev.Common.Systems.Cooldowns
{
    // Ряд перезарядок под баффами: круглый медальон, по кольцу убывает оставшееся время.
    // Как и баффы, при открытом инвентаре не виден
    public class CooldownRack : ModSystem
    {
        private const int BuffLeft = 32, BuffTop = 76, BuffRow = 50, BuffsInRow = 11, BuffSize = 32;   // ванильная сетка баффов
        private const int Size = 40;
        private const int Step = 46;
        private const int Cell = 2;                      // арт-пиксель
        private const float IdleAlpha = 0.7f;

        private static Asset<Texture2D> _frame, _ring;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _frame = ModContent.Request<Texture2D>("SoADev/Assets/Textures/UI/CooldownFrame");
            _ring = ModContent.Request<Texture2D>("SoADev/Assets/Textures/UI/CooldownRing");
        }

        public override void Unload() => _frame = _ring = null;

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (Main.playerInventory || Main.ingameOptionsWindow || Main.inFancyUI
                || Main.LocalPlayer.GetModPlayer<CooldownPlayer>().Running.Count == 0)
                return;
            int index = layers.FindIndex(layer => layer.Name == "Vanilla: Resource Bars");
            // Телескоп, рулетка и заставки гасят баффы — ряд гаснет с ними
            if (index < 0 || !layers[index].Active)
                return;
            layers.Insert(index + 1, new LegacyGameInterfaceLayer("SoADev: Cooldowns", () =>
            {
                Draw(Main.spriteBatch, Main.LocalPlayer);
                return true;
            }, InterfaceScaleType.UI));
        }

        private static void Draw(SpriteBatch sb, Player player)
        {
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullCounterClockwise, null, Main.UIScaleMatrix);

            int x = BuffLeft + (BuffSize - Size) / 2;
            int y = BuffTop + BuffRows(player) * BuffRow;
            CooldownPlayer.Entry hovered = null;
            foreach (CooldownPlayer.Entry entry in player.GetModPlayer<CooldownPlayer>().Running)
            {
                var area = new Rectangle(x, y, Size, Size);
                bool hover = area.Contains(Main.mouseX, Main.mouseY);
                if (hover)
                    hovered = entry;
                DrawMedal(sb, entry, area, Color.White * (hover ? 1f : IdleAlpha));
                x += Step;
            }
            if (hovered != null)
                Main.instance.MouseTextHackZoom(hovered.Kind.DisplayName.Value, hovered.Kind.Description.Value);

            sb.End();
            sb.Begin(SpriteSortMode.Deferred, null, null, null, null, null, Main.UIScaleMatrix);
        }

        private static int BuffRows(Player player)
        {
            int last = Array.FindLastIndex(player.buffType, type => type > 0);
            return (last + BuffsInRow) / BuffsInRow;
        }

        private static void DrawMedal(SpriteBatch sb, CooldownPlayer.Entry entry, Rectangle area, Color color)
        {
            Vector2 corner = area.TopLeft();
            sb.Draw(_frame.Value, corner, color);

            // Кольцо гаснет по часовой стрелке с двенадцати часов
            float gone = 1f - entry.Left / (float)entry.Total;
            Color lit = entry.Kind.RingColor.MultiplyRGBA(color);
            const float Middle = (Size - Cell) / 2f;
            for (int cx = 0; cx < Size; cx += Cell)
            {
                for (int cy = 0; cy < Size; cy += Cell)
                {
                    float turn = MathF.Atan2(cx - Middle, Middle - cy) / MathHelper.TwoPi;
                    if ((turn < 0f ? turn + 1f : turn) >= gone)
                        sb.Draw(_ring.Value, corner + new Vector2(cx, cy), new Rectangle(cx, cy, Cell, Cell), lit);
                }
            }

            Texture2D icon = entry.Kind.Icon.Value;
            var offset = new Vector2((Size - icon.Width) / 2 / Cell * Cell, (Size - icon.Height) / 2 / Cell * Cell);
            sb.Draw(icon, corner + offset, color);

            string time = Lang.LocalizedDuration(new TimeSpan(0, 0, entry.Left / 60), abbreviated: true, showAllAvailableUnits: false);
            DynamicSpriteFont font = FontAssets.ItemStack.Value;
            const float Scale = 0.8f;
            var at = new Vector2(area.Center.X - (int)(font.MeasureString(time).X * Scale / 2f), area.Bottom);
            sb.DrawString(font, time, at, color, 0f, Vector2.Zero, Scale, SpriteEffects.None, 0f);
        }
    }
}
