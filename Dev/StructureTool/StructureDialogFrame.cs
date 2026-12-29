using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;

namespace SoADev.Common.UI
{
    // Общая рамка окон инструмента построек: затемнение мира за окном, карточка
    // с тенью, шапка с заголовком и крестиком закрытия внутри неё
    public static class StructureDialogFrame
    {
        public const int Padding = 22;
        public const int HeaderHeight = 44;
        public const int ContentTop = HeaderHeight + 16;   // от верха панели: под шапкой
        public const int ButtonHeight = 38;
        public const int FooterGap = 14;       // между содержимым и нижними кнопками
        public const int SectionGap = 14;

        private const int MaxWidth = 900;
        private const int MaxHeight = 580;
        private const int ScreenMargin = 40;
        private const int CloseButtonSize = 28;

        public static readonly Color Backdrop = Color.Black * 0.45f;

        public static Rectangle PanelBounds()
        {
            int width = Math.Min(MaxWidth, Main.screenWidth - ScreenMargin);
            int height = Math.Min(MaxHeight, Main.screenHeight - ScreenMargin * 2);
            return new Rectangle((Main.screenWidth - width) / 2, (Main.screenHeight - height) / 2, width, height);
        }

        public static Rectangle CloseButtonBounds(Rectangle panel)
            => new(panel.Right - 10 - CloseButtonSize, panel.Y + (HeaderHeight - CloseButtonSize) / 2,
                CloseButtonSize, CloseButtonSize);

        public static int ButtonTop(Rectangle panel) => panel.Bottom - Padding - ButtonHeight;

        public static void Draw(SpriteBatch spriteBatch, Rectangle panel, string title, string subtitle, Point mouse)
        {
            SoAHudDraw.Fill(spriteBatch, new Rectangle(0, 0, Main.screenWidth, Main.screenHeight), Backdrop);
            SoAHudDraw.Card(spriteBatch, panel, SoAHudDraw.CardFill, SoAHudDraw.CardBorder);

            var header = new Rectangle(panel.X + 1, panel.Y + 1, panel.Width - 2, HeaderHeight - 1);
            SoAHudDraw.GradientV(spriteBatch, new Rectangle(header.X + 1, header.Y, header.Width - 2, header.Height),
                SoAHudDraw.HeaderTop, SoAHudDraw.HeaderBottom, 10);
            SoAHudDraw.Fill(spriteBatch, new Rectangle(header.X + 2, header.Y, header.Width - 4, 1), Color.White * 0.1f);
            SoAHudDraw.Fill(spriteBatch, new Rectangle(panel.X + 1, panel.Y + HeaderHeight, panel.Width - 2, 1),
                SoAHudDraw.CardBorder);

            // Золотая риска слева от заголовка — тот же акцент, что у активной кнопки тулбара
            SoAHudDraw.Fill(spriteBatch, new Rectangle(panel.X + Padding - 8, panel.Y + 14, 3, HeaderHeight - 28),
                SoAHudDraw.TitleText);
            Vector2 titleSize = SoAHudDraw.Measure(title, 1f);
            var titlePosition = new Vector2(panel.X + Padding + 2, panel.Y + (HeaderHeight - titleSize.Y) / 2f + 4);
            SoAHudDraw.Text(spriteBatch, title, titlePosition, SoAHudDraw.TitleText);

            if (!string.IsNullOrEmpty(subtitle))
            {
                Rectangle close = CloseButtonBounds(panel);
                float maxWidth = close.X - 16 - (titlePosition.X + titleSize.X + 16);
                string shown = Ellipsize(subtitle, maxWidth, 0.78f);
                SoAHudDraw.Text(spriteBatch, shown, new Vector2(titlePosition.X + titleSize.X + 16, titlePosition.Y + 4),
                    SoAHudDraw.DimText, 0.78f);
            }

            DrawCloseButton(spriteBatch, CloseButtonBounds(panel), mouse);
        }

        private static void DrawCloseButton(SpriteBatch spriteBatch, Rectangle close, Point mouse)
        {
            bool hovered = close.Contains(mouse);
            if (hovered)
            {
                SoAHudDraw.RoundFill(spriteBatch, close, SoAHudDraw.CloseBorder, new[] { 2, 1 });
                Rectangle inner = close;
                inner.Inflate(-1, -1);
                SoAHudDraw.RoundFill(spriteBatch, inner, SoAHudDraw.CloseFill, new[] { 1 });
            }
            SoAHudDraw.Cross(spriteBatch, close.Center.ToVector2(), 11, 2.5f, hovered ? Color.White : SoAHudDraw.DimText);
        }

        // Подпись раздела: мелкий текст и тонкая черта до правого края колонки
        public static void SectionLabel(SpriteBatch spriteBatch, string text, int x, int y, int width)
        {
            const float Scale = 0.78f;
            SoAHudDraw.Text(spriteBatch, text, new Vector2(x, y), SoAHudDraw.DimText, Scale);
            int lineX = x + (int)SoAHudDraw.Measure(text, Scale).X + 8;
            if (lineX < x + width)
                SoAHudDraw.Fill(spriteBatch, new Rectangle(lineX, y + 10, x + width - lineX, 1), SoAHudDraw.CardBorder * 0.7f);
        }

        // Сетка «подпись — значение» в карточке: columns колонок, строки по RowHeight
        public const int StatRowHeight = 22;

        public static void StatGrid(SpriteBatch spriteBatch, Rectangle area, int columns,
            params (string Label, string Value)[] cells)
        {
            const float Scale = 0.8f;
            int columnWidth = area.Width / columns;
            for (int i = 0; i < cells.Length; i++)
            {
                int x = area.X + i % columns * columnWidth;
                int y = area.Y + i / columns * StatRowHeight;
                (string label, string value) = cells[i];
                SoAHudDraw.Text(spriteBatch, label, new Vector2(x, y), SoAHudDraw.DimText, Scale);
                float valueWidth = SoAHudDraw.Measure(value, Scale).X;
                SoAHudDraw.Text(spriteBatch, value, new Vector2(x + columnWidth - 14 - valueWidth, y), Color.White, Scale);
            }
        }

        // Полоса поверх нижнего края превью: что под курсором или подсказка управления
        public static void PreviewCaption(SpriteBatch spriteBatch, Rectangle preview, string hover, string hint)
        {
            string text = hover ?? hint;
            if (string.IsNullOrEmpty(text))
                return;

            const float Scale = 0.76f;
            var bar = new Rectangle(preview.X + 1, preview.Bottom - 25, preview.Width - 2, 24);
            SoAHudDraw.Fill(spriteBatch, bar, Color.Black * 0.55f);
            SoAHudDraw.Text(spriteBatch, Ellipsize(text, bar.Width - 16, Scale), new Vector2(bar.X + 8, bar.Y + 3),
                hover != null ? SoAHudDraw.BodyText : SoAHudDraw.DimText, Scale);
        }

        // Обрезает строку с многоточием, чтобы влезла в ширину
        public static string Ellipsize(string text, float maxWidth, float scale)
        {
            if (string.IsNullOrEmpty(text) || SoAHudDraw.Measure(text, scale).X <= maxWidth)
                return text;

            const string Ellipsis = "...";   // у шрифта Terraria может не быть символа «…»
            int length = text.Length;
            while (length > 0 && SoAHudDraw.Measure(text[..length] + Ellipsis, scale).X > maxWidth)
                length--;
            return text[..length] + Ellipsis;
        }
    }
}
