using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Systems;
using SoADev.Common.Utils;

namespace SoADev.Common.UI
{
    // Вертикальный тулбар инструмента: три режима выделения, кисть зон зрения и размещение из библиотеки,
    // под чертой — отмена и сохранение, ниже — плашка статуса (размер выделения или
    // размещаемая постройка). Тултип по наведению. Иконки берутся из icons/*.png,
    // пока файла нет — рисуются примитивами в DrawIcon.
    public static class StructureToolbar
    {
        private const int MarginX = 22;
        private const int ButtonSize = 44;
        private const int ButtonGap = 5;
        private const int DividerGap = 17;
        private const int StripPadding = 7;
        private const int StatusGap = 8;
        private const int StatusHeight = 38;

        private const int ZoneButtonIndex = 3;   // = SelectionMode.Zone
        private const int PlaceButtonIndex = 4;
        private const int UndoButtonIndex = 5;
        private const int SaveButtonIndex = 6;
        private const int FirstActionIndex = UndoButtonIndex;  // черта отделяет действия от режимов
        private const int ButtonCount = 7;

        private const int TooltipWidth = 310;
        private const int TooltipPadding = 12;
        private const int TooltipLineHeight = 20;
        private const int GlyphWidth = 14;
        private const int GlyphHeight = 20;

        public static readonly Color PlaceColor = new(240, 200, 90);
        public static readonly Color LimitColor = new(255, 60, 60);
        public static readonly Color ZoneColor = new(170, 120, 255);

        // Ключ локализации и файл иконки совпадают; есть ли у кнопки строка про ПКМ
        private static readonly (string Key, bool HasRightClick)[] Tools =
        {
            ("Select", true),
            ("Add", true),
            ("Erase", true),
            ("Zone", true),
            ("Place", true),
            ("Undo", false),
            ("Save", false)
        };

        private static int _hovered = -1;

        public static Color ModeColor(SelectionMode mode) => mode switch
        {
            SelectionMode.Add => new Color(80, 220, 120),
            SelectionMode.Erase => new Color(255, 90, 90),
            SelectionMode.Zone => ZoneColor,
            _ => new Color(90, 180, 255)
        };

        // Вся занятая тулбаром область вместе с плашкой статуса — по ней мышь не уходит в мир
        public static Rectangle Bounds()
        {
            Rectangle strip = StripBounds();
            return new Rectangle(strip.X, strip.Y, strip.Width, strip.Height + StatusGap + StatusHeight);
        }

        private static Rectangle StripBounds()
        {
            int height = ButtonCount * ButtonSize + (ButtonCount - 2) * ButtonGap + DividerGap;
            int top = (Main.screenHeight - height - StatusGap - StatusHeight) / 2;
            return new Rectangle(MarginX - StripPadding, top - StripPadding,
                ButtonSize + StripPadding * 2, height + StripPadding * 2);
        }

        private static Rectangle StatusBounds()
        {
            Rectangle strip = StripBounds();
            return new Rectangle(strip.X, strip.Bottom + StatusGap, strip.Width, StatusHeight);
        }

        private static Rectangle ButtonBounds(int index)
        {
            Rectangle strip = StripBounds();
            int y = strip.Y + StripPadding + index * (ButtonSize + ButtonGap);
            if (index >= FirstActionIndex)
                y += DividerGap - ButtonGap;
            return new Rectangle(strip.X + StripPadding, y, ButtonSize, ButtonSize);
        }

        public static void ClearHover() => _hovered = -1;

        public static void HandleInput(in UiInput input)
        {
            _hovered = -1;
            for (int i = 0; i < ButtonCount; i++)
            {
                if (!ButtonBounds(i).Contains(input.Mouse))
                    continue;
                _hovered = i;
                break;
            }

            if (_hovered < 0)
                return;

            Main.LocalPlayer.mouseInterface = true;
            if (!input.LeftClick)
                return;

            switch (_hovered)
            {
                case PlaceButtonIndex:
                    StructureLibraryDialog.Open();
                    break;
                case UndoButtonIndex:
                    StructureToolUi.Undo();
                    break;
                case SaveButtonIndex:
                    StructureSaveDialog.Open();
                    break;
                default:
                    StructurePlacement.End();
                    StructureSelection.SetMode((SelectionMode)_hovered);
                    SoundEngine.PlaySound(SoundID.MenuTick);
                    break;
            }
        }

        public static void Draw(SpriteBatch spriteBatch)
        {
            Rectangle strip = StripBounds();
            SoAHudDraw.Card(spriteBatch, strip, SoAHudDraw.CardFill * 0.94f, SoAHudDraw.CardBorder);

            Rectangle firstAction = ButtonBounds(FirstActionIndex);
            int dividerY = firstAction.Y - DividerGap / 2 - 1;
            SoAHudDraw.Fill(spriteBatch, new Rectangle(strip.X + StripPadding + 4, dividerY, ButtonSize - 8, 1),
                SoAHudDraw.CardBorder);
            SoAHudDraw.Fill(spriteBatch, new Rectangle(strip.X + StripPadding + 4, dividerY + 1, ButtonSize - 8, 1),
                Color.Black * 0.35f);

            for (int i = 0; i < ButtonCount; i++)
                DrawButton(spriteBatch, i);

            DrawStatus(spriteBatch, StatusBounds());

            if (_hovered >= 0)
                DrawTooltip(spriteBatch, _hovered);
        }

        private static bool IsActive(int index)
        {
            if (index == PlaceButtonIndex)
                return StructurePlacement.Active;
            return index < PlaceButtonIndex && !StructurePlacement.Active && (int)StructureSelection.Mode == index;
        }

        private static bool IsEnabled(int index) => index != UndoButtonIndex || StructureHistory.CanUndo;

        private static void DrawButton(SpriteBatch spriteBatch, int index)
        {
            Rectangle button = ButtonBounds(index);
            bool active = IsActive(index);
            bool enabled = IsEnabled(index);
            bool hovered = _hovered == index && enabled;

            if (active)
            {
                SoAHudDraw.RoundFill(spriteBatch, button, SoAHudDraw.ActiveBorder, new[] { 2, 1 });
                Rectangle inner = button;
                inner.Inflate(-1, -1);
                SoAHudDraw.RoundFill(spriteBatch, inner, new Color(176, 136, 40), new[] { 1 });
                var face = new Rectangle(inner.X, inner.Y, inner.Width, inner.Height - 2);
                SoAHudDraw.GradientV(spriteBatch, face, new Color(250, 214, 104), SoAHudDraw.ActiveFill, 8);

                // Полоска цвета режима — тем же цветом рисуется мазок в мире
                Color accent = index == PlaceButtonIndex ? PlaceColor : ModeColor((SelectionMode)index);
                if (index != PlaceButtonIndex)
                    SoAHudDraw.Fill(spriteBatch, new Rectangle(face.X + 8, face.Bottom - 4, face.Width - 16, 2),
                        Color.Lerp(accent, Color.Black, 0.25f));
            }
            else if (hovered)
            {
                SoAHudDraw.RoundFill(spriteBatch, button, SoAHudDraw.CardBorderHot, new[] { 2, 1 });
                Rectangle inner = button;
                inner.Inflate(-1, -1);
                SoAHudDraw.RoundFill(spriteBatch, inner, SoAHudDraw.ButtonHoverFill, new[] { 1 });
            }
            else
            {
                SoAHudDraw.RoundFill(spriteBatch, button, SoAHudDraw.ButtonFill * (enabled ? 0.75f : 0.4f), new[] { 2, 1 });
            }

            Color icon = active ? new Color(28, 30, 58) : SoAHudDraw.BodyText;
            DrawIcon(spriteBatch, index, button, enabled ? icon : SoAHudDraw.DimText * 0.6f, enabled);
        }

        // Плашка под тулбаром: что сейчас в руках у жезла
        private static void DrawStatus(SpriteBatch spriteBatch, Rectangle status)
        {
            SoAHudDraw.Card(spriteBatch, status, SoAHudDraw.CardFill * 0.94f, SoAHudDraw.CardBorder);
            const float Scale = 0.66f;
            int width = status.Width - 8;

            string top;
            string bottom;
            Color topColor;
            if (StructurePlacement.Active)
            {
                StructureData data = StructurePlacement.Data;
                top = ToolText.Get("Stats.SizeValue", data.Width, data.Height);
                bottom = StructurePlacement.Name;
                topColor = PlaceColor;
            }
            else if (StructureSelection.Mode == SelectionMode.Zone)
            {
                // Кисть зон: сколько клеток в зонах во всём мире
                top = ToolText.Get("Toolbar.StatusZone");
                bottom = ToolText.Get("Toolbar.StatusCells", SightZoneSystem.Count);
                topColor = ZoneColor;
            }
            else if (StructureSelection.Count > 0)
            {
                Rectangle area = StructureSelection.Bounds;
                top = ToolText.Get("Stats.SizeValue", area.Width, area.Height);
                bottom = ToolText.Get("Toolbar.StatusCells", StructureSelection.Count);
                topColor = StructureSelection.OverLimit ? LimitColor : ModeColor(StructureSelection.Mode);
            }
            else
            {
                SoAHudDraw.TextCentered(spriteBatch, "-", new Rectangle(status.X, status.Y + 3, status.Width, status.Height),
                    SoAHudDraw.DimText, 0.8f);
                return;
            }

            top = StructureDialogFrame.Ellipsize(top, width, Scale);
            bottom = StructureDialogFrame.Ellipsize(bottom, width, Scale);
            SoAHudDraw.TextCentered(spriteBatch, top, new Rectangle(status.X, status.Y + 3, status.Width, 18), topColor, Scale);
            SoAHudDraw.TextCentered(spriteBatch, bottom, new Rectangle(status.X, status.Y + 19, status.Width, 18),
                SoAHudDraw.DimText, Scale);
        }

        private static void DrawIcon(SpriteBatch spriteBatch, int index, Rectangle button, Color color, bool enabled)
        {
            var box = new Rectangle(button.X + 10, button.Y + 10, button.Width - 20, button.Height - 20);

            // Нарисованный спрайт берём как есть, без подкраски: цвет в нём уже свой.
            // Тонируется только заглушка, чтобы читалась на золотом фоне активной кнопки
            if (DevIcons.TryDraw(spriteBatch, Tools[index].Key, box, enabled ? Color.White : Color.White * 0.35f))
                return;

            switch (index)
            {
                case 0:
                    SoAHudDraw.DashedFrame(spriteBatch, box, color);
                    SoAHudDraw.CursorArrow(spriteBatch, new Vector2(box.Right - 4, box.Bottom - 6), 11f,
                        color, SoAHudDraw.PanelFill);
                    break;
                case 1:
                    SoAHudDraw.DashedFrame(spriteBatch, box, color);
                    SoAHudDraw.Plus(spriteBatch, box.Center.ToVector2(), 12, 3, color);
                    break;
                case 2:
                    SoAHudDraw.DashedFrame(spriteBatch, box, color);
                    SoAHudDraw.Cross(spriteBatch, box.Center.ToVector2(), 12, 3f, new Color(232, 76, 76));
                    break;
                case ZoneButtonIndex:
                    DrawEyeIcon(spriteBatch, box, color);
                    break;
                case PlaceButtonIndex:
                    SoAHudDraw.Stamp(spriteBatch, box, color);
                    break;
                case UndoButtonIndex:
                    SoAHudDraw.UndoArrow(spriteBatch, box, color);
                    break;
                default:
                    SoAHudDraw.Wand(spriteBatch, box, color, new Color(120, 220, 150));
                    break;
            }
        }

        // Заглушка иконки кисти зон: глаз в пунктирной рамке
        private static void DrawEyeIcon(SpriteBatch spriteBatch, Rectangle box, Color color)
        {
            SoAHudDraw.DashedFrame(spriteBatch, box, color);
            Vector2 center = box.Center.ToVector2();
            const float HalfWidth = 9f;
            const float Lid = 5f;
            var left = new Vector2(center.X - HalfWidth, center.Y);
            var right = new Vector2(center.X + HalfWidth, center.Y);
            SoAHudDraw.Line(spriteBatch, left, new Vector2(center.X, center.Y - Lid), 2f, color);
            SoAHudDraw.Line(spriteBatch, new Vector2(center.X, center.Y - Lid), right, 2f, color);
            SoAHudDraw.Line(spriteBatch, left, new Vector2(center.X, center.Y + Lid), 2f, color);
            SoAHudDraw.Line(spriteBatch, new Vector2(center.X, center.Y + Lid), right, 2f, color);
            SoAHudDraw.Circle(spriteBatch, center, 3, ZoneColor);
        }

        private static void DrawTooltip(SpriteBatch spriteBatch, int index)
        {
            (string key, bool hasRightClick) = Tools[index];
            string[] description = ToolText.Lines($"Toolbar.{key}.Description", UndoKeyName());
            int controlCount = hasRightClick ? 2 : 1;
            Rectangle button = ButtonBounds(index);

            int height = TooltipPadding * 2 + TooltipLineHeight + 8
                + description.Length * TooltipLineHeight + 8
                + controlCount * (GlyphHeight + 4);
            var panel = new Rectangle(StripBounds().Right + 14, button.Center.Y - 22, TooltipWidth, height);
            if (panel.Bottom > Main.screenHeight - 20)
                panel.Y = Main.screenHeight - 20 - panel.Height;

            SoAHudDraw.Card(spriteBatch, panel, SoAHudDraw.CardFill, SoAHudDraw.CardBorderHot);
            SoAHudDraw.PointerLeft(spriteBatch, new Vector2(panel.X - 7, button.Center.Y), 7,
                SoAHudDraw.CardFill, SoAHudDraw.CardBorderHot);

            int textX = panel.X + TooltipPadding;
            int y = panel.Y + TooltipPadding;

            SoAHudDraw.Text(spriteBatch, ToolText.Get($"Toolbar.{key}.Title"), new Vector2(textX, y),
                SoAHudDraw.TitleText, 0.95f);
            y += TooltipLineHeight + 3;
            SoAHudDraw.Fill(spriteBatch, new Rectangle(textX, y, panel.Width - TooltipPadding * 2, 1), SoAHudDraw.CardBorder);
            y += 5;

            foreach (string line in description)
            {
                SoAHudDraw.Text(spriteBatch, line, new Vector2(textX, y), SoAHudDraw.BodyText, 0.85f);
                y += TooltipLineHeight;
            }

            y += 8;
            DrawControlLine(spriteBatch, textX, ref y, key, leftButton: true);
            if (hasRightClick)
                DrawControlLine(spriteBatch, textX, ref y, key, leftButton: false);
        }

        // Клавиша отмены переназначается в настройках управления — показываем текущую
        private static string UndoKeyName()
        {
            List<string> keys = StructureToolUi.UndoKeybind?.GetAssignedKeys();
            return keys is { Count: > 0 } ? keys[0] : "—";
        }

        private static void DrawControlLine(SpriteBatch spriteBatch, int x, ref int y, string key, bool leftButton)
        {
            var glyph = new Rectangle(x, y, GlyphWidth, GlyphHeight);
            if (!DevIcons.TryDraw(spriteBatch, leftButton ? "MouseLeft" : "MouseRight", glyph, Color.White))
                SoAHudDraw.MouseGlyph(spriteBatch, glyph, leftButton,
                    SoAHudDraw.ButtonFill, new Color(140, 220, 140));

            string text = ToolText.Get($"Toolbar.{key}.{(leftButton ? "LeftClick" : "RightClick")}");
            SoAHudDraw.Text(spriteBatch, text, new Vector2(x + GlyphWidth + 8, y), SoAHudDraw.BodyText, 0.85f);
            y += GlyphHeight + 4;
        }
    }
}
