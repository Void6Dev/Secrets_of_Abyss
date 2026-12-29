using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Utils;

namespace SoADev.Common.UI
{
    // Библиотека построек: поиск, список файлов из мода, исходников и папки экспорта
    // с размерами, интерактивное превью выбранного и кнопка «Разместить» — жезл
    // переходит в режим размещения с призраком постройки за курсором.
    // Клавиатура: набор текста — поиск, стрелки — выбор, Enter — разместить,
    // Esc — сначала очистить поиск, потом закрыть, Del — удалить (дважды).
    // Двойной клик по строке — разместить.
    // Удаление не стирает файл, а переносит его в папку экспорта/deleted — вернуть
    // можно руками. Упакованные в .tmod файлы удалить нельзя, только из исходников.
    public static class StructureLibraryDialog
    {
        private const int ListWidth = 290;
        private const int ColumnGap = 22;
        private const int SearchHeight = 32;
        private const int RowHeight = 42;
        private const int RowPadding = 12;
        private const int ScrollbarWidth = 4;
        private const int InfoCardHeight = 62;
        private const int InfoWarningHeight = 20;   // добавочная строка про ненайденные типы
        private const int PlaceButtonWidth = 190;
        private const int CloseButtonWidth = 140;
        private const int DeleteButtonWidth = 150;
        private const int DeleteConfirmTicks = 180;    // столько ждёт второе нажатие
        private const int ButtonGap = 10;
        private const int MaxQueryLength = 32;
        private const int DoubleClickTicks = 18;

        private static readonly StructureViewport _preview = new();

        // Размеры по пути файла: считаются в фоне по одному файлу за кадр, чтобы
        // в списке были видны габариты, не открывая каждую постройку
        private static readonly Dictionary<string, Point> _sizes = new();
        private static readonly Point Unreadable = new(-1, -1);

        private static bool _open;
        private static List<StructureEntry> _all = new();
        private static List<StructureEntry> _shown = new();
        private static string _query = string.Empty;
        private static int _selected = -1;
        private static int _scrollRows;
        private static bool _loadFailed;
        private static StructureStats _stats;
        private static string _lastSelectedPath;   // выбор переживает закрытие окна
        private static string _loadedPath;          // что сейчас в превью
        private static int _lastClickRow = -1;
        private static uint _lastClickTick;
        private static string _deleteArmedPath;     // первое нажатие «Удалить» — ждём подтверждения
        private static uint _deleteArmedTick;

        public static bool IsOpen => _open;

        private static Mod Mod => ModContent.GetInstance<StructureToolUi>().Mod;

        private static StructureEntry? Selected
            => _selected >= 0 && _selected < _shown.Count ? _shown[_selected] : null;

        public static void Open()
        {
            _all = StructureLibrary.Scan(Mod);
            _sizes.Clear();    // файлы могли перезаписать между открытиями
            _query = string.Empty;
            _scrollRows = 0;
            _lastClickRow = -1;
            _deleteArmedPath = null;

            _open = true;
            StructureToolUi.NotifyModalOpened();
            ApplyFilter(forceLoad: true);
            SoundEngine.PlaySound(SoundID.MenuOpen);
        }

        public static void Close()
        {
            if (!_open)
                return;

            _open = false;
            _preview.Release();
            StructureToolUi.NotifyDialogClosed();
        }

        // Пересобрать видимый список по строке поиска; выбор держится за путь файла
        private static void ApplyFilter(bool forceLoad = false)
        {
            string keepPath = Selected?.Path ?? _lastSelectedPath;
            _shown = _query.Length == 0
                ? new List<StructureEntry>(_all)
                : _all.FindAll(entry => entry.Name.Contains(_query, StringComparison.OrdinalIgnoreCase));

            int index = _shown.FindIndex(entry => entry.Path == keepPath);
            if (index < 0 && _shown.Count > 0)
                index = 0;

            _selected = index;
            if (forceLoad || Selected?.Path != _loadedPath)
                LoadSelected();
            ScrollToSelected();
        }

        private static void LoadSelected()
        {
            _loadFailed = false;
            _loadedPath = Selected?.Path;
            if (Selected is not StructureEntry entry)
            {
                _preview.Show(null, resetView: true);
                return;
            }

            _lastSelectedPath = entry.Path;
            StructureData data = StructureLibrary.Load(Mod, entry);
            _loadFailed = data == null;
            _stats = data?.ComputeStats() ?? default;
            _sizes[entry.Path] = data == null ? Unreadable : new Point(data.Width, data.Height);
            _preview.Show(data, resetView: true);
        }

        private static void Select(int index)
        {
            if (_shown.Count == 0)
                return;

            index = Math.Clamp(index, 0, _shown.Count - 1);
            if (index == _selected)
                return;

            _selected = index;
            LoadSelected();
            ScrollToSelected();
            SoundEngine.PlaySound(SoundID.MenuTick);
        }

        // Один непосчитанный файл за кадр — окно открывается сразу, размеры дописываются следом
        private static void MeasureNextEntry()
        {
            foreach (StructureEntry entry in _all)
            {
                if (_sizes.ContainsKey(entry.Path))
                    continue;

                StructureData data = StructureLibrary.Load(Mod, entry);
                _sizes[entry.Path] = data == null ? Unreadable : new Point(data.Width, data.Height);
                return;
            }
        }

        // Набранный текст читаем в фазе отрисовки — как и в окне сохранения
        public static void ReadTypedText()
        {
            if (!_open)
                return;

            PlayerInput.WritingText = true;
            Main.instance.HandleIME();

            string typed = Main.GetInputText(_query);
            if (typed.Length > MaxQueryLength)
                typed = typed[..MaxQueryLength];
            Main.inputTextEnter = false;
            Main.inputTextEscape = false;

            if (typed == _query)
                return;

            _query = typed;
            ApplyFilter();
        }

        public static void HandleInput(in UiInput input)
        {
            MeasureNextEntry();

            if (input.EscapePressed)
            {
                if (_query.Length > 0)
                {
                    _query = string.Empty;
                    Main.clrInput();
                    ApplyFilter();
                    return;
                }

                Close();
                SoundEngine.PlaySound(SoundID.MenuClose);
                return;
            }

            if (input.EnterPressed)
            {
                Place();
                return;
            }

            if (input.DeletePressed)
                RequestDelete();

            if (input.UpPressed)
                Select(_selected - 1);
            if (input.DownPressed)
                Select(_selected + 1);

            Rectangle panel = StructureDialogFrame.PanelBounds();
            Rectangle list = ListBounds(panel);
            _preview.HandleInput(input, PreviewBounds(panel));

            if (input.Scroll != 0 && list.Contains(input.Mouse))
                _scrollRows = Math.Clamp(_scrollRows - Math.Sign(input.Scroll), 0, MaxScroll(list));

            if (!input.LeftClick)
                return;

            if (StructureDialogFrame.CloseButtonBounds(panel).Contains(input.Mouse)
                || CloseButtonBounds(panel).Contains(input.Mouse))
            {
                Close();
                SoundEngine.PlaySound(SoundID.MenuClose);
                return;
            }

            if (PlaceButtonBounds(panel).Contains(input.Mouse))
            {
                Place();
                return;
            }

            if (FolderButtonBounds(panel).Contains(input.Mouse))
            {
                OpenFolder();
                return;
            }

            if (DeleteButtonBounds(panel).Contains(input.Mouse))
            {
                RequestDelete();
                return;
            }

            int row = RowAt(list, input.Mouse);
            if (row < 0)
                return;

            bool doubleClick = row == _lastClickRow && Main.GameUpdateCount - _lastClickTick <= DoubleClickTicks;
            _lastClickRow = row;
            _lastClickTick = Main.GameUpdateCount;
            if (doubleClick && row == _selected)
            {
                Place();
                return;
            }

            Select(row);
        }

        private static void Place()
        {
            if (Selected is not StructureEntry entry || _preview.Data == null)
                return;

            StructurePlacement.Begin(_preview.Data, entry.Name);
            Close();
            SoundEngine.PlaySound(SoundID.MenuTick);
            if (Main.netMode != NetmodeID.SinglePlayer)
                Main.NewText(ToolText.Get("Chat.PlaceSingleplayerOnly"), Color.Orange);
        }

        private static bool CanDelete => Selected is StructureEntry entry && entry.Source != StructureSource.Mod;

        private static bool DeleteArmed
            => Selected is StructureEntry entry && entry.Path == _deleteArmedPath
            && Main.GameUpdateCount - _deleteArmedTick <= DeleteConfirmTicks;

        // Первое нажатие взводит, второе (пока кнопка красная) удаляет
        private static void RequestDelete()
        {
            if (Selected is not StructureEntry entry)
                return;

            if (!CanDelete)
            {
                Main.NewText(ToolText.Get("Chat.DeleteModFile"), Color.Orange);
                return;
            }

            if (!DeleteArmed)
            {
                _deleteArmedPath = entry.Path;
                _deleteArmedTick = Main.GameUpdateCount;
                SoundEngine.PlaySound(SoundID.MenuTick);
                return;
            }

            _deleteArmedPath = null;
            string trash = Path.Combine(StructureIO.ExportDirectory, "deleted");
            string target = Path.Combine(trash, Path.GetFileName(entry.Path));
            try
            {
                Directory.CreateDirectory(trash);
                if (File.Exists(target))
                    target = Path.Combine(trash, $"{entry.Name}_{DateTime.Now:yyyyMMdd_HHmmss}{StructureIO.Extension}");
                File.Move(entry.Path, target);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Main.NewText(ToolText.Get("Chat.DeleteFailed", exception.Message), Color.OrangeRed);
                return;
            }

            Main.NewText(ToolText.Get("Chat.Deleted", entry.Name, target), Color.LightBlue);
            bool stillInMod = entry.Source == StructureSource.Sources
                && _all.Exists(other => other.Source == StructureSource.Mod && other.Name == entry.Name);
            if (stillInMod)
                Main.NewText(ToolText.Get("Chat.DeletedStillInMod"), Color.Orange);
            SoundEngine.PlaySound(SoundID.Grab);

            // Выбор переходит на соседа — на ту же позицию в списке
            int position = _selected;
            _all.Remove(entry);
            _sizes.Remove(entry.Path);
            _shown.RemoveAt(position);
            _selected = -1;
            _lastSelectedPath = _shown.Count > 0 ? _shown[Math.Min(position, _shown.Count - 1)].Path : null;
            ApplyFilter(forceLoad: true);
        }

        private static void OpenFolder()
        {
            string folder = Selected is StructureEntry entry
                ? StructureLibrary.FolderOf(Mod, entry)
                : StructureIO.ExportDirectory;

            Directory.CreateDirectory(folder);
            Terraria.Utils.OpenFolder(folder);
            SoundEngine.PlaySound(SoundID.MenuTick);
        }

        // --- Список ---

        private static int VisibleRows(Rectangle list) => Math.Max(1, (list.Height - 4) / RowHeight);

        private static int MaxScroll(Rectangle list) => Math.Max(0, _shown.Count - VisibleRows(list));

        private static void ScrollToSelected()
        {
            Rectangle list = ListBounds(StructureDialogFrame.PanelBounds());
            int visible = VisibleRows(list);
            if (_selected >= 0 && _selected >= _scrollRows + visible)
                _scrollRows = _selected - visible + 1;
            if (_selected >= 0 && _selected < _scrollRows)
                _scrollRows = _selected;
            _scrollRows = Math.Clamp(_scrollRows, 0, MaxScroll(list));
        }

        private static Rectangle RowBounds(Rectangle list, int visibleIndex)
            => new(list.X + 4, list.Y + 4 + visibleIndex * RowHeight, list.Width - 8 - ScrollbarWidth - 2, RowHeight - 3);

        private static int RowAt(Rectangle list, Point mouse)
        {
            int visible = VisibleRows(list);
            for (int i = 0; i < visible && _scrollRows + i < _shown.Count; i++)
            {
                if (RowBounds(list, i).Contains(mouse))
                    return _scrollRows + i;
            }
            return -1;
        }

        // --- Раскладка ---

        private static int LeftX(Rectangle panel) => panel.X + StructureDialogFrame.Padding;

        private static int Top(Rectangle panel) => panel.Y + StructureDialogFrame.ContentTop;

        private static int ContentBottom(Rectangle panel)
            => StructureDialogFrame.ButtonTop(panel) - StructureDialogFrame.FooterGap;

        private static int RightX(Rectangle panel) => LeftX(panel) + ListWidth + ColumnGap;

        private static Rectangle SearchBounds(Rectangle panel) => new(LeftX(panel), Top(panel), ListWidth, SearchHeight);

        private static Rectangle ListBounds(Rectangle panel)
        {
            int y = Top(panel) + SearchHeight + 8;
            return new Rectangle(LeftX(panel), y, ListWidth, ContentBottom(panel) - y);
        }

        private static Rectangle InfoBounds(Rectangle panel)
        {
            int x = RightX(panel);
            int height = InfoCardHeight + (_preview.Data?.MissingTypes > 0 ? InfoWarningHeight : 0);
            return new Rectangle(x, ContentBottom(panel) - height, panel.Right - StructureDialogFrame.Padding - x, height);
        }

        private static Rectangle PreviewBounds(Rectangle panel)
        {
            Rectangle info = InfoBounds(panel);
            int y = Top(panel);
            return new Rectangle(info.X, y, info.Width, info.Y - 10 - y);
        }

        private static Rectangle FolderButtonBounds(Rectangle panel)
            => new(LeftX(panel), StructureDialogFrame.ButtonTop(panel), ListWidth, StructureDialogFrame.ButtonHeight);

        private static Rectangle PlaceButtonBounds(Rectangle panel)
            => new(panel.Right - StructureDialogFrame.Padding - PlaceButtonWidth, StructureDialogFrame.ButtonTop(panel),
                PlaceButtonWidth, StructureDialogFrame.ButtonHeight);

        private static Rectangle CloseButtonBounds(Rectangle panel)
        {
            Rectangle place = PlaceButtonBounds(panel);
            return new Rectangle(place.X - ButtonGap - CloseButtonWidth, place.Y, CloseButtonWidth, place.Height);
        }

        private static Rectangle DeleteButtonBounds(Rectangle panel)
            => new(RightX(panel), StructureDialogFrame.ButtonTop(panel), DeleteButtonWidth, StructureDialogFrame.ButtonHeight);

        // --- Отрисовка ---

        public static void Draw(SpriteBatch spriteBatch)
        {
            Rectangle panel = StructureDialogFrame.PanelBounds();
            Point mouse = Main.MouseScreen.ToPoint();

            StructureDialogFrame.Draw(spriteBatch, panel, ToolText.Get("Library.Title"),
                ToolText.Get("Library.Count", _all.Count), mouse);
            DrawSearch(spriteBatch, SearchBounds(panel));
            DrawList(spriteBatch, ListBounds(panel), mouse);

            Rectangle preview = PreviewBounds(panel);
            _preview.Draw(spriteBatch, preview);
            StructureDialogFrame.PreviewCaption(spriteBatch, preview, _preview.DescribeHover(),
                _preview.Data != null ? ToolText.Get("Preview.Hint") : null);
            DrawInfo(spriteBatch, InfoBounds(panel));

            Rectangle folder = FolderButtonBounds(panel);
            SoAHudDraw.ActionButton(spriteBatch, folder, ToolText.Get("Library.OpenFolder"),
                SoAHudDraw.ButtonFill, SoAHudDraw.CardBorderHot, folder.Contains(mouse));

            // Взведённая кнопка горит красным и спрашивает подтверждение
            Rectangle delete = DeleteButtonBounds(panel);
            bool armed = DeleteArmed;
            SoAHudDraw.ActionButton(spriteBatch, delete, ToolText.Get(armed ? "Library.DeleteConfirm" : "Library.Delete"),
                armed ? SoAHudDraw.CloseFill : SoAHudDraw.ButtonFill, armed ? SoAHudDraw.CloseBorder : SoAHudDraw.CardBorderHot,
                CanDelete && delete.Contains(mouse), CanDelete, "Del");

            Rectangle close = CloseButtonBounds(panel);
            SoAHudDraw.ActionButton(spriteBatch, close, ToolText.Get("Library.Close"),
                SoAHudDraw.CancelFill, SoAHudDraw.CancelBorder, close.Contains(mouse), key: "Esc");

            Rectangle place = PlaceButtonBounds(panel);
            bool canPlace = _preview.Data != null;
            SoAHudDraw.ActionButton(spriteBatch, place, ToolText.Get("Library.Place"),
                SoAHudDraw.SaveFill, SoAHudDraw.SaveBorder, canPlace && place.Contains(mouse), canPlace, "Enter");
        }

        private static void DrawSearch(SpriteBatch spriteBatch, Rectangle field)
        {
            SoAHudDraw.Inset(spriteBatch, field, _query.Length > 0 ? SoAHudDraw.ActiveBorder : SoAHudDraw.CardBorder);

            // Лупа: кольцо и ручка
            var lens = new Vector2(field.X + 16, field.Y + 14);
            SoAHudDraw.Circle(spriteBatch, lens, 6, SoAHudDraw.DimText, 2);
            SoAHudDraw.Line(spriteBatch, lens + new Vector2(4f, 4f), lens + new Vector2(9f, 9f), 2.5f, SoAHudDraw.DimText);

            var textPosition = new Vector2(field.X + 32, field.Y + 6);
            bool caret = (int)(Main.GlobalTimeWrappedHourly * 2f) % 2 == 0;
            if (_query.Length == 0)
            {
                SoAHudDraw.Text(spriteBatch, ToolText.Get("Library.Search"), textPosition, SoAHudDraw.DimText * 0.8f, 0.85f);
                if (caret)
                    SoAHudDraw.Fill(spriteBatch, new Rectangle((int)textPosition.X - 2, field.Y + 8, 2, field.Height - 16),
                        SoAHudDraw.ActiveBorder * 0.7f);
                return;
            }

            string shown = StructureDialogFrame.Ellipsize(_query, field.Width - 44, 0.85f);
            SoAHudDraw.Text(spriteBatch, shown, textPosition, Color.White, 0.85f);
            if (caret)
            {
                float caretX = textPosition.X + SoAHudDraw.Measure(shown, 0.85f).X + 1;
                SoAHudDraw.Fill(spriteBatch, new Rectangle((int)caretX, field.Y + 8, 2, field.Height - 16), SoAHudDraw.ActiveBorder);
            }
        }

        private static void DrawList(SpriteBatch spriteBatch, Rectangle list, Point mouse)
        {
            SoAHudDraw.Inset(spriteBatch, list, SoAHudDraw.CardBorder);

            if (_shown.Count == 0)
            {
                string[] lines = _all.Count == 0
                    ? ToolText.Lines("Library.Empty")
                    : ToolText.Lines("Library.NoMatches", _query);
                var hintPosition = new Vector2(list.X + RowPadding, list.Y + RowPadding);
                foreach (string line in lines)
                {
                    SoAHudDraw.Text(spriteBatch, line, hintPosition, SoAHudDraw.DimText, 0.8f);
                    hintPosition.Y += 20;
                }
                return;
            }

            int visible = VisibleRows(list);
            for (int i = 0; i < visible && _scrollRows + i < _shown.Count; i++)
            {
                int index = _scrollRows + i;
                DrawRow(spriteBatch, RowBounds(list, i), _shown[index], index == _selected, RowBounds(list, i).Contains(mouse));
            }

            DrawScrollbar(spriteBatch, list, visible);
        }

        private static void DrawRow(SpriteBatch spriteBatch, Rectangle row, StructureEntry entry, bool selected, bool hovered)
        {
            if (selected)
            {
                SoAHudDraw.Card(spriteBatch, row, SoAHudDraw.ButtonHoverFill, SoAHudDraw.ActiveBorder * 0.8f, shadow: false);
                SoAHudDraw.Fill(spriteBatch, new Rectangle(row.X + 1, row.Y + 6, 3, row.Height - 12), SoAHudDraw.TitleText);
            }
            else if (hovered)
            {
                SoAHudDraw.RoundFill(spriteBatch, row, SoAHudDraw.ButtonFill, new[] { 2, 1 });
            }

            Color sourceColor = SourceColor(entry.Source);
            string source = SourceLabel(entry.Source);
            float sourceWidth = SoAHudDraw.Measure(source, 0.68f).X + 12;
            SoAHudDraw.Pill(spriteBatch, new Vector2(row.Right - 8 - sourceWidth, row.Y + 5), source, sourceColor);

            float nameWidth = row.Width - RowPadding - 16 - sourceWidth;
            SoAHudDraw.Text(spriteBatch, StructureDialogFrame.Ellipsize(entry.Name, nameWidth, 0.85f),
                new Vector2(row.X + RowPadding, row.Y + 3), selected ? Color.White : SoAHudDraw.BodyText, 0.85f);

            string size = !_sizes.TryGetValue(entry.Path, out Point measured) ? "..."
                : measured == Unreadable ? ToolText.Get("Library.Unreadable")
                : ToolText.Get("Stats.SizeValue", measured.X, measured.Y);
            SoAHudDraw.Text(spriteBatch, size, new Vector2(row.X + RowPadding, row.Y + 21),
                measured == Unreadable ? SoAHudDraw.WarnText : SoAHudDraw.DimText, 0.7f);
        }

        private static void DrawScrollbar(SpriteBatch spriteBatch, Rectangle list, int visible)
        {
            if (_shown.Count <= visible)
                return;

            int trackHeight = list.Height - 8;
            var track = new Rectangle(list.Right - ScrollbarWidth - 4, list.Y + 4, ScrollbarWidth, trackHeight);
            SoAHudDraw.Fill(spriteBatch, track, Color.White * 0.05f);
            int thumbHeight = Math.Max(20, trackHeight * visible / _shown.Count);
            int thumbY = track.Y + (trackHeight - thumbHeight) * _scrollRows / Math.Max(1, MaxScroll(list));
            SoAHudDraw.RoundFill(spriteBatch, new Rectangle(track.X, thumbY, ScrollbarWidth, thumbHeight),
                SoAHudDraw.CardBorderHot, new[] { 1 });
        }

        private static void DrawInfo(SpriteBatch spriteBatch, Rectangle card)
        {
            SoAHudDraw.Card(spriteBatch, card, SoAHudDraw.InsetFill * 0.6f, SoAHudDraw.CardBorder * 0.7f, shadow: false);
            if (Selected is not StructureEntry entry)
                return;

            int x = card.X + 12;
            int y = card.Y + 8;
            string source = SourceLabel(entry.Source);
            float pillWidth = SoAHudDraw.Measure(source, 0.68f).X + 12;
            string name = StructureDialogFrame.Ellipsize(entry.Name, card.Width - 36 - pillWidth, 0.95f);
            SoAHudDraw.Text(spriteBatch, name, new Vector2(x, y), SoAHudDraw.TitleText, 0.95f);
            SoAHudDraw.Pill(spriteBatch, new Vector2(x + SoAHudDraw.Measure(name, 0.95f).X + 10, y + 2), source,
                SourceColor(entry.Source));

            StructureData data = _preview.Data;
            y += 28;
            if (data == null)
            {
                if (_loadFailed)
                    SoAHudDraw.Text(spriteBatch, ToolText.Get("Library.LoadFailed"), new Vector2(x, y), SoAHudDraw.WarnText, 0.8f);
                return;
            }

            StructureDialogFrame.StatGrid(spriteBatch, new Rectangle(x, y, card.Width - 12, StructureDialogFrame.StatRowHeight), 4,
                (ToolText.Get("Stats.Size"), ToolText.Get("Stats.SizeValue", data.Width, data.Height)),
                (ToolText.Get("Stats.Cells"), _stats.Cells.ToString()),
                (ToolText.Get("Stats.Blocks"), _stats.Tiles.ToString()),
                (ToolText.Get("Stats.Walls"), _stats.Walls.ToString()));

            if (data.MissingTypes > 0)
                SoAHudDraw.Text(spriteBatch,
                    StructureDialogFrame.Ellipsize(ToolText.Get("Library.MissingTypes", data.MissingTypes), card.Width - 24, 0.74f),
                    new Vector2(x, y + StructureDialogFrame.StatRowHeight), SoAHudDraw.WarnText, 0.74f);
        }

        private static string SourceLabel(StructureSource source) => ToolText.Get("Library.Source." + source);

        public static Color SourceColor(StructureSource source) => source switch
        {
            StructureSource.Mod => new Color(126, 214, 130),
            StructureSource.Sources => new Color(244, 205, 96),
            _ => new Color(110, 170, 240)
        };
    }
}
