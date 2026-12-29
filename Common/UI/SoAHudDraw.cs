using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.UI.Chat;

namespace SoADev.Common.UI
{
    // Примитивы самодельного интерфейса инструмента построек: всё рисуется из
    // MagicPixel и шрифта, отдельных спрайтов под иконки пока нет.
    public static class SoAHudDraw
    {
        public const int BorderThickness = 2;

        // Палитра по мокапу инструмента
        public static readonly Color PanelFill = new(24, 27, 52, 235);
        public static readonly Color PanelBorder = new(72, 84, 150);
        public static readonly Color ButtonFill = new(40, 45, 84);
        public static readonly Color ButtonHoverFill = new(56, 63, 110);
        public static readonly Color ActiveFill = new(232, 193, 74);
        public static readonly Color ActiveBorder = new(255, 226, 130);
        public static readonly Color TitleText = new(244, 205, 96);
        public static readonly Color BodyText = new(198, 204, 228);
        public static readonly Color DimText = new(140, 148, 180);
        public static readonly Color SaveFill = new(64, 148, 72);
        public static readonly Color SaveBorder = new(126, 214, 130);
        public static readonly Color CancelFill = new(56, 68, 138);
        public static readonly Color CancelBorder = new(110, 130, 210);
        public static readonly Color CloseFill = new(176, 52, 52);
        public static readonly Color CloseBorder = new(240, 120, 120);

        // Скруглённые карточки (инструмент построек): чуть светлее и плотнее старых панелей
        public static readonly Color CardFill = new(22, 25, 48);
        public static readonly Color CardBorder = new(66, 76, 138);
        public static readonly Color CardBorderHot = new(118, 134, 214);
        public static readonly Color InsetFill = new(13, 15, 30);
        public static readonly Color HeaderTop = new(44, 50, 96);
        public static readonly Color HeaderBottom = new(28, 32, 62);
        public static readonly Color WarnText = new(255, 170, 70);

        private static readonly int[] SmallCorner = { 2, 1 };
        private static readonly int[] TinyCorner = { 1 };
        private static readonly int[] ShadowCorner = { 4, 2, 1, 1 };

        private static Texture2D Pixel => TextureAssets.MagicPixel.Value;

        // --- Текст ---

        public static void Text(SpriteBatch spriteBatch, string text, Vector2 position, Color color, float scale = 1f)
            => ChatManager.DrawColorCodedStringWithShadow(spriteBatch, FontAssets.MouseText.Value, text,
                position, color, 0f, Vector2.Zero, new Vector2(scale));

        public static void TextCentered(SpriteBatch spriteBatch, string text, Rectangle area, Color color, float scale = 1f)
        {
            Vector2 size = Measure(text, scale);
            var position = new Vector2(area.X + (area.Width - size.X) / 2f, area.Y + (area.Height - size.Y) / 2f);
            Text(spriteBatch, text, position, color, scale);
        }

        public static Vector2 Measure(string text, float scale = 1f)
            => FontAssets.MouseText.Value.MeasureString(text) * scale;

        // --- Плашки и рамки ---

        public static void Fill(SpriteBatch spriteBatch, Rectangle area, Color color)
            => spriteBatch.Draw(Pixel, area, color);

        public static void Frame(SpriteBatch spriteBatch, Rectangle area, Color color, int thickness = BorderThickness)
        {
            spriteBatch.Draw(Pixel, new Rectangle(area.X, area.Y, area.Width, thickness), color);
            spriteBatch.Draw(Pixel, new Rectangle(area.X, area.Bottom - thickness, area.Width, thickness), color);
            spriteBatch.Draw(Pixel, new Rectangle(area.X, area.Y, thickness, area.Height), color);
            spriteBatch.Draw(Pixel, new Rectangle(area.Right - thickness, area.Y, thickness, area.Height), color);
        }

        public static void Panel(SpriteBatch spriteBatch, Rectangle area, Color fill, Color border)
        {
            Fill(spriteBatch, area, fill);
            Frame(spriteBatch, area, border);
        }

        // Кнопка окна: по наведению заливка темнеет до цвета рамки, выключенная — тусклая
        public static void Button(SpriteBatch spriteBatch, Rectangle area, string label, Color fill, Color border,
            bool hovered, bool enabled = true)
        {
            Color shownFill = !enabled ? ButtonFill * 0.6f : hovered ? border * 0.6f : fill;
            Panel(spriteBatch, area, shownFill, enabled ? border : PanelBorder * 0.6f);
            TextCentered(spriteBatch, label, area, enabled ? Color.White : DimText, 0.95f);
        }

        public const int CheckboxSize = 18;

        // Строка-галочка: квадрат слева, подпись справа, вся строка кликабельна
        public static void Checkbox(SpriteBatch spriteBatch, Rectangle row, string label, bool isChecked, bool hovered)
        {
            var box = new Rectangle(row.X, row.Y + (row.Height - CheckboxSize) / 2, CheckboxSize, CheckboxSize);
            Panel(spriteBatch, box, new Color(16, 18, 36, 235), hovered ? ActiveBorder : PanelBorder);
            if (isChecked)
                CheckMark(spriteBatch, box, Color.White);

            Text(spriteBatch, label, new Vector2(box.Right + 8, row.Y + 1), hovered ? Color.White : BodyText, 0.85f);
        }

        // Пунктирная рамка — иконка режима выделения
        public static void DashedFrame(SpriteBatch spriteBatch, Rectangle area, Color color,
            int dash = 4, int gap = 3, int thickness = 2)
        {
            int step = dash + gap;

            for (int x = area.X; x < area.Right; x += step)
            {
                int width = Math.Min(dash, area.Right - x);
                spriteBatch.Draw(Pixel, new Rectangle(x, area.Y, width, thickness), color);
                spriteBatch.Draw(Pixel, new Rectangle(x, area.Bottom - thickness, width, thickness), color);
            }

            for (int y = area.Y; y < area.Bottom; y += step)
            {
                int height = Math.Min(dash, area.Bottom - y);
                spriteBatch.Draw(Pixel, new Rectangle(area.X, y, thickness, height), color);
                spriteBatch.Draw(Pixel, new Rectangle(area.Right - thickness, y, thickness, height), color);
            }
        }

        // --- Фигуры ---

        public static void Line(SpriteBatch spriteBatch, Vector2 from, Vector2 to, float thickness, Color color)
        {
            Vector2 delta = to - from;
            float rotation = MathF.Atan2(delta.Y, delta.X);
            spriteBatch.Draw(Pixel, from, new Rectangle(0, 0, 1, 1), color, rotation,
                new Vector2(0f, 0.5f), new Vector2(delta.Length(), thickness), SpriteEffects.None, 0f);
        }

        public static void Plus(SpriteBatch spriteBatch, Vector2 center, int size, int thickness, Color color)
        {
            int half = size / 2;
            spriteBatch.Draw(Pixel, new Rectangle((int)center.X - half, (int)center.Y - thickness / 2, size, thickness), color);
            spriteBatch.Draw(Pixel, new Rectangle((int)center.X - thickness / 2, (int)center.Y - half, thickness, size), color);
        }

        public static void Cross(SpriteBatch spriteBatch, Vector2 center, int size, float thickness, Color color)
        {
            float half = size / 2f;
            Line(spriteBatch, center + new Vector2(-half, -half), center + new Vector2(half, half), thickness, color);
            Line(spriteBatch, center + new Vector2(half, -half), center + new Vector2(-half, half), thickness, color);
        }

        public static void CheckMark(SpriteBatch spriteBatch, Rectangle box, Color color)
        {
            var low = new Vector2(box.X + box.Width * 0.24f, box.Y + box.Height * 0.52f);
            var corner = new Vector2(box.X + box.Width * 0.44f, box.Y + box.Height * 0.74f);
            var high = new Vector2(box.X + box.Width * 0.78f, box.Y + box.Height * 0.26f);
            Line(spriteBatch, low, corner, 2.5f, color);
            Line(spriteBatch, corner, high, 2.5f, color);
        }

        public static void Circle(SpriteBatch spriteBatch, Vector2 center, int radius, Color color, int ringThickness = 0)
        {
            int innerRadius = radius - ringThickness;

            for (int dy = -radius; dy <= radius; dy++)
            {
                int half = (int)MathF.Sqrt(radius * radius - dy * dy);
                int y = (int)center.Y + dy;

                int innerSquared = innerRadius * innerRadius - dy * dy;
                if (ringThickness <= 0 || innerSquared <= 0)
                {
                    spriteBatch.Draw(Pixel, new Rectangle((int)center.X - half, y, half * 2 + 1, 1), color);
                    continue;
                }

                int innerHalf = (int)MathF.Sqrt(innerSquared);
                int segment = half - innerHalf + 1;
                spriteBatch.Draw(Pixel, new Rectangle((int)center.X - half, y, segment, 1), color);
                spriteBatch.Draw(Pixel, new Rectangle((int)center.X + innerHalf, y, segment, 1), color);
            }
        }

        // Курсор-стрелка: заглушка под иконку режима выделения
        public static void CursorArrow(SpriteBatch spriteBatch, Vector2 tip, float size, Color color, Color outline)
        {
            for (int row = 0; row < (int)size; row++)
            {
                int width = Math.Max(1, (int)(row * 0.62f));
                spriteBatch.Draw(Pixel, new Rectangle((int)tip.X, (int)tip.Y + row, width, 1), color);
            }
            Line(spriteBatch, tip, tip + new Vector2(0f, size), 1f, outline);
            Line(spriteBatch, tip, tip + new Vector2(size * 0.62f, size), 1f, outline);
        }

        // Глиф мыши для строк управления в тултипе; highlightLeft — подсветить ЛКМ
        public static void MouseGlyph(SpriteBatch spriteBatch, Rectangle area, bool highlightLeft, Color body, Color highlight)
        {
            Panel(spriteBatch, area, body, highlight * 0.5f);

            int buttonHeight = area.Height / 2 - 2;
            int buttonWidth = area.Width / 2 - 2;
            var button = highlightLeft
                ? new Rectangle(area.X + 2, area.Y + 2, buttonWidth, buttonHeight)
                : new Rectangle(area.Right - 2 - buttonWidth, area.Y + 2, buttonWidth, buttonHeight);
            Fill(spriteBatch, button, highlight);
        }

        // Карандаш у поля ввода имени
        public static void Pencil(SpriteBatch spriteBatch, Rectangle area, Color color)
        {
            var tip = new Vector2(area.X, area.Bottom);
            var end = new Vector2(area.Right, area.Y);
            Line(spriteBatch, tip, end, 2.5f, color);
            Line(spriteBatch, tip, tip + new Vector2(area.Width * 0.28f, -area.Height * 0.1f), 2f, color);
        }

        // Стрелка-разворот «отменить»: дуга из отрезков и наконечник у левого конца
        public static void UndoArrow(SpriteBatch spriteBatch, Rectangle area, Color color)
        {
            const int Segments = 8;
            var center = new Vector2(area.Center.X + area.Width * 0.08f, area.Center.Y + area.Height * 0.1f);
            float radius = area.Width * 0.34f;

            Vector2 previous = center + new Vector2(-radius, 0f);
            for (int i = 1; i <= Segments; i++)
            {
                float angle = MathF.PI + MathF.PI * 1.25f * i / Segments;
                Vector2 point = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
                Line(spriteBatch, previous, point, 2.5f, color);
                previous = point;
            }

            Vector2 tip = center + new Vector2(-radius, 0f);
            float head = area.Width * 0.22f;
            Line(spriteBatch, tip, tip + new Vector2(-head * 0.7f, -head * 0.8f), 2.5f, color);
            Line(spriteBatch, tip, tip + new Vector2(head * 0.8f, -head * 0.5f), 2.5f, color);
        }

        // Штамп «разместить»: постройка-коробка и стрелка вниз над ней
        public static void Stamp(SpriteBatch spriteBatch, Rectangle area, Color color)
        {
            var house = new Rectangle(area.X + 2, area.Y + area.Height / 2, area.Width - 4, area.Height / 2);
            DashedFrame(spriteBatch, house, color);

            var top = new Vector2(area.Center.X, area.Y);
            var bottom = new Vector2(area.Center.X, area.Y + area.Height * 0.62f);
            Line(spriteBatch, top, bottom, 3f, color);
            Line(spriteBatch, bottom, bottom + new Vector2(-5f, -5f), 2.5f, color);
            Line(spriteBatch, bottom, bottom + new Vector2(5f, -5f), 2.5f, color);
        }

        // Жезл на кнопке сохранения: палочка с ромбовидным навершием
        public static void Wand(SpriteBatch spriteBatch, Rectangle area, Color shaft, Color gem)
        {
            var bottom = new Vector2(area.X + area.Width * 0.28f, area.Bottom - 2);
            var top = new Vector2(area.Right - area.Width * 0.3f, area.Y + area.Height * 0.34f);
            Line(spriteBatch, bottom, top, 3f, shaft);

            int gemSize = Math.Max(4, area.Width / 4);
            for (int row = -gemSize; row <= gemSize; row++)
            {
                int width = gemSize - Math.Abs(row);
                if (width <= 0)
                    continue;
                spriteBatch.Draw(Pixel, new Rectangle((int)top.X - width, (int)top.Y + row, width * 2, 1), gem);
            }
        }

        // --- Скруглённые карточки ---

        // Прямоугольник со срезанными углами: insets[i] — отступ i-й строки от края
        public static void RoundFill(SpriteBatch spriteBatch, Rectangle area, Color color, int[] insets)
        {
            int rows = Math.Min(insets.Length, area.Height / 2);
            for (int i = 0; i < rows; i++)
            {
                int inset = insets[i];
                spriteBatch.Draw(Pixel, new Rectangle(area.X + inset, area.Y + i, area.Width - inset * 2, 1), color);
                spriteBatch.Draw(Pixel, new Rectangle(area.X + inset, area.Bottom - 1 - i, area.Width - inset * 2, 1), color);
            }
            spriteBatch.Draw(Pixel, new Rectangle(area.X, area.Y + rows, area.Width, area.Height - rows * 2), color);
        }

        // Мягкая тень под карточкой: два слоя, второй шире и прозрачнее
        public static void Shadow(SpriteBatch spriteBatch, Rectangle area, float strength = 1f)
        {
            Rectangle near = area;
            near.Inflate(1, 1);
            near.Offset(0, 3);
            Rectangle far = area;
            far.Inflate(4, 4);
            far.Offset(0, 6);
            RoundFill(spriteBatch, far, Color.Black * (0.18f * strength), ShadowCorner);
            RoundFill(spriteBatch, near, Color.Black * (0.32f * strength), ShadowCorner);
        }

        // Вертикальный градиент полосами — MagicPixel не умеет вершинные цвета
        public static void GradientV(SpriteBatch spriteBatch, Rectangle area, Color top, Color bottom, int steps = 12)
        {
            steps = Math.Clamp(steps, 1, Math.Max(1, area.Height));
            for (int i = 0; i < steps; i++)
            {
                int y0 = area.Y + area.Height * i / steps;
                int y1 = area.Y + area.Height * (i + 1) / steps;
                Color color = Color.Lerp(top, bottom, steps == 1 ? 0f : i / (float)(steps - 1));
                spriteBatch.Draw(Pixel, new Rectangle(area.X, y0, area.Width, y1 - y0), color);
            }
        }

        // Карточка: рамка 1 px со скруглением, блик по верхнему краю, по желанию тень
        public static void Card(SpriteBatch spriteBatch, Rectangle area, Color fill, Color border, bool shadow = true)
        {
            if (shadow)
                Shadow(spriteBatch, area);
            RoundFill(spriteBatch, area, border, SmallCorner);
            Rectangle inner = area;
            inner.Inflate(-1, -1);
            RoundFill(spriteBatch, inner, fill, TinyCorner);
            spriteBatch.Draw(Pixel, new Rectangle(inner.X + 2, inner.Y, inner.Width - 4, 1), Color.White * 0.07f);
        }

        // Утопленное поле (ввод, список, превью): темнее фона, тень по верхней кромке
        public static void Inset(SpriteBatch spriteBatch, Rectangle area, Color border)
        {
            RoundFill(spriteBatch, area, border, SmallCorner);
            Rectangle inner = area;
            inner.Inflate(-1, -1);
            RoundFill(spriteBatch, inner, InsetFill, TinyCorner);
            spriteBatch.Draw(Pixel, new Rectangle(inner.X + 1, inner.Y, inner.Width - 2, 2), Color.Black * 0.35f);
        }

        // Кнопка с градиентом и «толщиной» снизу; key — подсказка клавиши справа (Enter, Esc)
        public static void ActionButton(SpriteBatch spriteBatch, Rectangle area, string label, Color fill, Color border,
            bool hovered, bool enabled = true, string key = null)
        {
            if (!enabled)
            {
                fill = ButtonFill * 0.7f;
                border = PanelBorder * 0.6f;
            }
            else if (hovered)
            {
                fill = Color.Lerp(fill, Color.White, 0.14f);
                border = Color.Lerp(border, Color.White, 0.25f);
            }

            RoundFill(spriteBatch, area, border, SmallCorner);
            Rectangle inner = area;
            inner.Inflate(-1, -1);
            RoundFill(spriteBatch, inner, Color.Lerp(fill, Color.Black, 0.35f), TinyCorner);
            var face = new Rectangle(inner.X, inner.Y, inner.Width, inner.Height - 3);
            GradientV(spriteBatch, face, Color.Lerp(fill, Color.White, 0.10f), fill, 8);
            spriteBatch.Draw(Pixel, new Rectangle(face.X + 2, face.Y, face.Width - 4, 1), Color.White * 0.18f);

            Color text = enabled ? Color.White : DimText;
            const float Scale = 0.92f;
            float labelWidth = Measure(label, Scale).X;
            float keyWidth = key == null ? 0f : KeyChipWidth(key) + 8f;
            if (labelWidth + keyWidth > face.Width - 16)
                keyWidth = 0f;

            float x = face.X + (face.Width - labelWidth - keyWidth) / 2f;
            Text(spriteBatch, label, new Vector2(x, face.Y + (face.Height - Measure(label, Scale).Y) / 2f + 3), text, Scale);
            if (keyWidth > 0f)
                KeyChip(spriteBatch, new Vector2(x + labelWidth + 8f, face.Center.Y - KeyChipHeight / 2), key,
                    enabled ? 1f : 0.5f);
        }

        public const int KeyChipHeight = 18;
        private const float KeyChipScale = 0.68f;

        public static int KeyChipWidth(string key) => (int)Measure(key, KeyChipScale).X + 10;

        // Клавиша-подсказка: маленький колпачок с подписью
        public static int KeyChip(SpriteBatch spriteBatch, Vector2 position, string key, float opacity = 1f)
        {
            int width = KeyChipWidth(key);
            var area = new Rectangle((int)position.X, (int)position.Y, width, KeyChipHeight);
            RoundFill(spriteBatch, area, new Color(8, 10, 22) * (0.85f * opacity), TinyCorner);
            var cap = new Rectangle(area.X, area.Y, area.Width, area.Height - 2);
            RoundFill(spriteBatch, cap, new Color(52, 58, 100) * opacity, TinyCorner);
            spriteBatch.Draw(Pixel, new Rectangle(cap.X + 1, cap.Y, cap.Width - 2, 1), Color.White * (0.2f * opacity));
            Vector2 size = Measure(key, KeyChipScale);
            Text(spriteBatch, key, new Vector2(area.X + (width - size.X) / 2f, area.Y + 1), BodyText * opacity, KeyChipScale);
            return width;
        }

        // Галочка в стиле карточек: зелёная заливка, когда отмечена
        public static void Toggle(SpriteBatch spriteBatch, Rectangle row, string label, bool isChecked, bool hovered,
            float scale = 0.85f)
        {
            if (hovered)
                RoundFill(spriteBatch, new Rectangle(row.X - 4, row.Y, row.Width + 4, row.Height), Color.White * 0.05f,
                    SmallCorner);

            var box = new Rectangle(row.X, row.Y + (row.Height - CheckboxSize) / 2, CheckboxSize, CheckboxSize);
            Color border = isChecked ? SaveBorder : hovered ? CardBorderHot : CardBorder;
            RoundFill(spriteBatch, box, border, SmallCorner);
            Rectangle inner = box;
            inner.Inflate(-1, -1);
            RoundFill(spriteBatch, inner, isChecked ? SaveFill : InsetFill, TinyCorner);
            if (isChecked)
                CheckMark(spriteBatch, box, Color.White);

            Text(spriteBatch, label, new Vector2(box.Right + 8, row.Y + (row.Height - Measure(label, scale).Y) / 2f + 3),
                hovered || isChecked ? Color.White : BodyText, scale);
        }

        // Маленькая цветная плашка-метка (источник файла, режим)
        public static int Pill(SpriteBatch spriteBatch, Vector2 position, string text, Color color, float scale = 0.68f)
        {
            Vector2 size = Measure(text, scale);
            var area = new Rectangle((int)position.X, (int)position.Y, (int)size.X + 12, 18);
            RoundFill(spriteBatch, area, color * 0.22f, SmallCorner);
            Text(spriteBatch, text, new Vector2(area.X + 6, area.Y + 1), color, scale);
            return area.Width;
        }

        // Треугольник-указатель влево (хвостик тултипа к кнопке)
        public static void PointerLeft(SpriteBatch spriteBatch, Vector2 tip, int size, Color fill, Color border)
        {
            for (int i = 0; i <= size; i++)
            {
                int half = i;
                spriteBatch.Draw(Pixel, new Rectangle((int)tip.X + i, (int)tip.Y - half, 1, half * 2 + 1), border);
                if (i > 1)
                    spriteBatch.Draw(Pixel, new Rectangle((int)tip.X + i, (int)tip.Y - half + 1, 1, half * 2 - 1), fill);
            }
        }
    }
}
