using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ModLoader;
using Terraria.UI;
using Terraria.UI.Chat;

namespace SoADev.Content.NPCs.Bosses
{
    // Узлы на шнурке скитальца над пойманным игроком: золотой шнурок, на нём бирки с клавишами в том порядке, в
    // каком их распускать. Распущенный узел падает, шнурок горит от краёв — сколько осталось дышать.
    // Только у того, кого держат. Клавиши — как назначены у игрока; на геймпаде — стрелки
    public class WandererCordHint : ModSystem
    {
        private const int TagHeight = 30, TagGap = 12;
        private static readonly Color Ink = new(54, 28, 22), Gold = new(255, 222, 122), GoldDark = new(205, 148, 44);
        private static readonly Color Waiting = new(34, 26, 62), WaitingInk = new(190, 180, 226), Wrong = new(235, 60, 50);

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            int at = layers.FindIndex(l => l.Name == "Vanilla: Entity Health Bars");
            if (at < 0)
                return;
            layers.Insert(at + 1, new LegacyGameInterfaceLayer("SoADev: Wanderer Cord Hint", () =>
            {
                Draw(Main.spriteBatch);
                return true;
            }, InterfaceScaleType.Game));
        }

        private static void Draw(SpriteBatch sb)
        {
            if (Main.gameMenu || Main.LocalPlayer is not { active: true } me)
                return;
            var hold = me.GetModPlayer<WandererHoldPlayer>();
            float alpha = hold.HintAlpha;
            if (alpha <= 0.01f)
                return;

            DynamicSpriteFont font = FontAssets.MouseText.Value;
            bool pad = PlayerInput.UsingGamepad;
            Span<int> widths = stackalloc int[WandererHoldPlayer.Knots];
            int total = -TagGap;
            for (int i = 0; i < widths.Length; i++)
            {
                widths[i] = pad || hold.KeyAt(i) != WandererHoldPlayer.Key.Jump && Label(hold.KeyAt(i)).Length <= 1 ? TagHeight
                    : Math.Max(TagHeight, (int)ChatManager.GetStringSize(font, Label(hold.KeyAt(i)), Vector2.One * 0.85f).X + 14);
                widths[i] += widths[i] % 2;
                total += widths[i] + TagGap;
            }
            float shake = hold.Locked > 0 ? MathF.Sin(hold.Locked * 2.2f) * hold.Locked * 0.4f : 0f;
            Vector2 corner = (me.Center - Main.screenPosition + new Vector2(-total / 2f + shake, -138f)).Floor();

            // Шнурок: целая часть золотая, с обоих концов её съедает темнота
            int left = (int)corner.X - 22, width = total + 44, burnt = (int)(width / 2f * hold.HeldShare) / 2 * 2, y = (int)corner.Y - 12;
            Fill(sb, new Rectangle(left - 2, y - 2, width + 4, 8), Ink * alpha);
            Fill(sb, new Rectangle(left, y, width, 4), Waiting * alpha);
            Color cord = hold.HeldShare > 0.7f && Main.GameUpdateCount / 5 % 2 == 0 ? Wrong : GoldDark;
            Fill(sb, new Rectangle(left + burnt, y, width - burnt * 2, 4), cord * alpha);
            Fill(sb, new Rectangle(left + burnt, y, width - burnt * 2, 2), Gold * alpha);

            float pulse = 0.5f + 0.5f * MathF.Sin(Main.GlobalTimeWrappedHourly * 13f);
            int x = (int)corner.X;
            for (int i = 0; i < widths.Length; i++)
            {
                WandererHoldPlayer.Key key = hold.KeyAt(i);
                bool done = i < hold.Done, next = i == hold.Done;
                int fall = done ? i == hold.Done - 1 ? (10 - hold.Pop) * 5 : 60 : 0;
                float seen = alpha * (done ? MathF.Max(0f, 1f - fall / 50f) : 1f);
                if (seen > 0.02f)
                {
                    var tag = new Rectangle(x, (int)corner.Y + fall + (next ? 4 : 0), widths[i], TagHeight);
                    Color fill = next ? hold.Locked > 0 ? Wrong : Color.Lerp(GoldDark, Gold, pulse) : done ? Color.White : Waiting;
                    if (!done)
                        Fill(sb, new Rectangle(tag.Center.X - 2, y + 2, 4, tag.Y - y), GoldDark * seen);     // на чём висит
                    Fill(sb, new Rectangle(tag.X - 2, tag.Y, tag.Width + 4, tag.Height), Ink * seen);
                    Fill(sb, new Rectangle(tag.X, tag.Y - 2, tag.Width, tag.Height + 4), Ink * seen);
                    Fill(sb, tag, (next ? Color.White : GoldDark) * seen);
                    tag.Inflate(-2, -2);
                    Fill(sb, tag, fill * seen);
                    Color ink = (next ? Ink : done ? Ink : WaitingInk) * seen;
                    if (pad || key != WandererHoldPlayer.Key.Jump && Label(key).Length == 0)
                        Arrow(sb, tag.Center, key, ink);
                    else
                    {
                        string label = Label(key);
                        Vector2 size = ChatManager.GetStringSize(font, label, Vector2.One * 0.85f);
                        ChatManager.DrawColorCodedString(sb, font, label, new Vector2(tag.Center.X - size.X / 2f, tag.Center.Y - size.Y / 2f + 5f), ink, 0f, Vector2.Zero, Vector2.One * 0.85f);
                    }
                }
                x += widths[i] + TagGap;
            }
        }

        // Клавиша, как она назначена у игрока; пусто — не назначена
        private static string Label(WandererHoldPlayer.Key key)
        {
            string tag = PlayerInput.GenerateInputTag_ForCurrentGamemode(true, key.ToString()) ?? "";
            if (!tag.Contains('[') && tag.Contains('/'))
                tag = tag[..tag.IndexOf('/')];
            return tag;
        }

        // Стрелка пикселями: у шрифта стрелок нет
        private static void Arrow(SpriteBatch sb, Point at, WandererHoldPlayer.Key key, Color color)
        {
            for (int i = 0; i < 5; i++)
            {
                int half = 2 + i * 2, far = i * 2 - 8;
                Fill(sb, key switch
                {
                    WandererHoldPlayer.Key.Left => new Rectangle(at.X + far, at.Y - half, 2, half * 2),
                    WandererHoldPlayer.Key.Right => new Rectangle(at.X - far - 2, at.Y - half, 2, half * 2),
                    WandererHoldPlayer.Key.Down => new Rectangle(at.X - half, at.Y - far - 2, half * 2, 2),
                    _ => new Rectangle(at.X - half, at.Y + far, half * 2, 2),
                }, color);
            }
            Fill(sb, key switch
            {
                WandererHoldPlayer.Key.Left => new Rectangle(at.X + 2, at.Y - 2, 8, 4),
                WandererHoldPlayer.Key.Right => new Rectangle(at.X - 10, at.Y - 2, 8, 4),
                WandererHoldPlayer.Key.Down => new Rectangle(at.X - 2, at.Y - 10, 4, 8),
                _ => new Rectangle(at.X - 2, at.Y + 2, 4, 8),
            }, color);
        }

        private static void Fill(SpriteBatch sb, Rectangle r, Color c) => sb.Draw(TextureAssets.MagicPixel.Value, r, new Rectangle(0, 0, 1, 1), c);
    }
}
