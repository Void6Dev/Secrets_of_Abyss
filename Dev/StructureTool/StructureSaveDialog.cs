using System;
using System.IO;
using System.Text;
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
    // Окно сохранения постройки. Слева — имя, куда сохранить, галочки игнорируемых
    // тайлов и сводка; справа — интерактивное превью ровно того, что уйдёт в файл.
    public static class StructureSaveDialog
    {
        private const int LeftColumnWidth = 310;
        private const int ColumnGap = 22;
        private const int MaxNameLength = 48;
        private const int FieldHeight = 34;
        private const int FilterColumnWidth = 155;
        private const int FilterRowHeight = 26;
        private const int ToggleRowHeight = 24;
        private const int CancelButtonWidth = 124;
        private const int ButtonGap = 10;

        // Вертикальная раскладка левой колонки, от верха содержимого
        private const int FieldY = 22;
        private const int FileLineY = FieldY + FieldHeight + 8;
        private const int TargetRowY = FileLineY + 26;
        private const int FiltersLabelY = TargetRowY + ToggleRowHeight + StructureDialogFrame.SectionGap;
        private const int FiltersTop = FiltersLabelY + 22;
        private const int SummaryLabelY = FiltersTop + 3 * FilterRowHeight + StructureDialogFrame.SectionGap;
        private const int SummaryTop = SummaryLabelY + 22;

        // Порядок галочек в две колонки: слева направо, сверху вниз
        private static readonly (StructureFilter Flag, string Key)[] Filters =
        {
            (StructureFilter.SkipWalls, "Walls"),
            (StructureFilter.SkipLiquids, "Liquids"),
            (StructureFilter.SkipGrass, "Grass"),
            (StructureFilter.SkipCobwebs, "Cobwebs"),
            (StructureFilter.SkipVines, "Vines"),
            (StructureFilter.SkipLightSources, "LightSources")
        };

        private static readonly StructureViewport _preview = new();

        private static bool _open;
        private static string _name = string.Empty;
        private static bool _fieldFocused;
        private static Rectangle _area;
        private static StructureStats _stats;
        private static bool _sourcesAvailable;
        private static bool _saveToSources;     // запоминается между открытиями
        private static string _checkedPath;
        private static bool _fileExists;

        public static bool IsOpen => _open;

        private static Mod Mod => ModContent.GetInstance<StructureToolUi>().Mod;

        public static void Open()
        {
            if (StructureSelection.Count == 0)
            {
                Main.NewText(ToolText.Get("Chat.NothingSelected"), Color.Orange);
                return;
            }

            int expanded = StructureSelection.ExpandToWholeObjects();
            if (expanded > 0)
                Main.NewText(ToolText.Get("Chat.Snapped", expanded), Color.LightBlue);

            if (StructureSelection.OverLimit)
            {
                Rectangle over = StructureSelection.Bounds;
                Main.NewText(ToolText.Get("Chat.OverLimit", over.Width, over.Height,
                    StructureIO.MaxWidth, StructureIO.MaxHeight), Color.Orange);
                return;
            }

            _open = true;
            _fieldFocused = true;
            _name = StructureSelection.SourceName ?? "struct_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            _area = StructureSelection.Bounds;
            _sourcesAvailable = Directory.Exists(StructureIO.SourceDirectory(Mod));
            _checkedPath = null;
            StructureToolUi.NotifyModalOpened();
            Recapture(resetView: true);
        }

        public static void Close()
        {
            if (!_open)
                return;

            _open = false;
            _fieldFocused = false;
            _preview.Release();
            StructureToolUi.NotifyDialogClosed();
        }

        // Превью и сводка показывают ровно то, что уйдёт в файл с текущими галочками
        private static void Recapture(bool resetView)
        {
            StructureData data = StructureIO.Capture(_area, StructureSelection.Filters, StructureSelection.Cells);
            _stats = data.ComputeStats();
            _preview.Show(data, resetView);
        }

        private static string TargetDirectory => _saveToSources && _sourcesAvailable
            ? StructureIO.SourceDirectory(Mod)
            : StructureIO.ExportDirectory;

        // Набранный текст читаем в фазе отрисовки, а не обновления: буфер введённых
        // символов ванилла наполняет позже, и в UpdateUI он ещё пуст — стирание
        // работает (оно идёт по состоянию клавиш), а буквы теряются.
        // Так же это делает и собственное поле ввода tML.
        public static void ReadTypedText()
        {
            if (!_open || !_fieldFocused)
                return;

            PlayerInput.WritingText = true;
            Main.instance.HandleIME();

            string typed = Main.GetInputText(_name);
            _name = typed.Length > MaxNameLength ? typed[..MaxNameLength] : typed;

            // Флаги ванильного ввода забираем себе, иначе на то же нажатие
            // среагирует ещё и чат
            Main.inputTextEnter = false;
            Main.inputTextEscape = false;
        }

        public static void HandleInput(in UiInput input)
        {
            if (input.EscapePressed)
            {
                Cancel();
                return;
            }

            if (input.EnterPressed)
            {
                Save();
                return;
            }

            Rectangle panel = StructureDialogFrame.PanelBounds();
            Rectangle preview = PreviewBounds(panel);
            _preview.HandleInput(input, preview);

            if (!input.LeftClick)
                return;

            if (StructureDialogFrame.CloseButtonBounds(panel).Contains(input.Mouse)
                || CancelButtonBounds(panel).Contains(input.Mouse))
            {
                Cancel();
                return;
            }

            if (SaveButtonBounds(panel).Contains(input.Mouse))
            {
                Save();
                return;
            }

            if (FieldBounds(panel).Contains(input.Mouse))
            {
                _fieldFocused = true;
                Main.clrInput();
                return;
            }

            // Двигать превью можно, не теряя фокус с поля имени
            if (preview.Contains(input.Mouse))
                return;

            if (_sourcesAvailable && TargetRowBounds(panel).Contains(input.Mouse))
            {
                _saveToSources = !_saveToSources;
                SoundEngine.PlaySound(SoundID.MenuTick);
                return;
            }

            for (int i = 0; i < Filters.Length; i++)
            {
                if (!FilterRowBounds(panel, i).Contains(input.Mouse))
                    continue;

                StructureSelection.ToggleFilter(Filters[i].Flag);
                SoundEngine.PlaySound(SoundID.MenuTick);
                Recapture(resetView: false);
                return;
            }

            _fieldFocused = false;
        }

        private static void Cancel()
        {
            Close();
            SoundEngine.PlaySound(SoundID.MenuClose);
        }

        private static void Save()
        {
            string name = SanitizeFileName(_name);
            if (name.Length == 0)
            {
                Main.NewText(ToolText.Get("Chat.EnterName"), Color.Orange);
                return;
            }

            string path = StructureIO.FilePath(TargetDirectory, name);
            StructureData data = StructureIO.Capture(_area, StructureSelection.Filters, StructureSelection.Cells);
            try
            {
                StructureIO.Write(data, path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Main.NewText(ToolText.Get("Chat.SaveFailed", exception.Message), Color.OrangeRed);
                return;
            }

            StructureSelection.SetSourceName(name);
            bool toSources = _saveToSources && _sourcesAvailable;
            Main.NewText(ToolText.Get(toSources ? "Chat.SavedToSources" : "Chat.Saved",
                _area.Width, _area.Height, StructureSelection.Count, path), Color.LightGreen);
            Close();
            SoundEngine.PlaySound(SoundID.MenuOpen);
        }

        // Имя уходит в путь файла, поэтому оставляем только безопасные символы
        private static string SanitizeFileName(string raw)
        {
            var result = new StringBuilder(raw.Length);
            foreach (char c in raw.Trim())
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                    result.Append(c);
                else if (c == ' ' || c == '.')
                    result.Append('_');
            }
            return result.ToString();
        }

        // Проверка диска — только когда имя или папка сменились, а не каждый кадр
        private static void RefreshFileExists()
        {
            string name = SanitizeFileName(_name);
            string path = name.Length == 0 ? string.Empty : StructureIO.FilePath(TargetDirectory, name);
            if (path == _checkedPath)
                return;

            _checkedPath = path;
            _fileExists = path.Length > 0 && File.Exists(path);
        }

        // --- Раскладка ---

        private static int LeftX(Rectangle panel) => panel.X + StructureDialogFrame.Padding;

        private static int Top(Rectangle panel) => panel.Y + StructureDialogFrame.ContentTop;

        private static Rectangle FieldBounds(Rectangle panel)
            => new(LeftX(panel), Top(panel) + FieldY, LeftColumnWidth, FieldHeight);

        private static Rectangle TargetRowBounds(Rectangle panel)
            => new(LeftX(panel), Top(panel) + TargetRowY, LeftColumnWidth, ToggleRowHeight);

        private static Rectangle FilterRowBounds(Rectangle panel, int index)
            => new(LeftX(panel) + index % 2 * FilterColumnWidth,
                Top(panel) + FiltersTop + index / 2 * FilterRowHeight,
                FilterColumnWidth - 8, ToggleRowHeight);

        private static Rectangle PreviewBounds(Rectangle panel)
        {
            int x = LeftX(panel) + LeftColumnWidth + ColumnGap;
            int y = Top(panel);
            return new Rectangle(x, y, panel.Right - StructureDialogFrame.Padding - x,
                panel.Bottom - StructureDialogFrame.Padding - y);
        }

        private static Rectangle CancelButtonBounds(Rectangle panel)
            => new(LeftX(panel), StructureDialogFrame.ButtonTop(panel), CancelButtonWidth, StructureDialogFrame.ButtonHeight);

        private static Rectangle SaveButtonBounds(Rectangle panel)
            => new(LeftX(panel) + CancelButtonWidth + ButtonGap, StructureDialogFrame.ButtonTop(panel),
                LeftColumnWidth - CancelButtonWidth - ButtonGap, StructureDialogFrame.ButtonHeight);

        // --- Отрисовка ---

        public static void Draw(SpriteBatch spriteBatch)
        {
            Rectangle panel = StructureDialogFrame.PanelBounds();
            Point mouse = Main.MouseScreen.ToPoint();
            RefreshFileExists();

            StructureDialogFrame.Draw(spriteBatch, panel, ToolText.Get("Dialog.Title"),
                ToolText.Get("Stats.SizeValue", _area.Width, _area.Height), mouse);
            DrawNameField(spriteBatch, panel);
            DrawTarget(spriteBatch, panel, mouse);
            DrawFilters(spriteBatch, panel, mouse);
            DrawSummary(spriteBatch, panel);
            DrawPreview(spriteBatch, panel);

            Rectangle cancel = CancelButtonBounds(panel);
            SoAHudDraw.ActionButton(spriteBatch, cancel, ToolText.Get("Dialog.Cancel"),
                SoAHudDraw.CancelFill, SoAHudDraw.CancelBorder, cancel.Contains(mouse), key: "Esc");
            Rectangle save = SaveButtonBounds(panel);
            SoAHudDraw.ActionButton(spriteBatch, save, ToolText.Get(_fileExists ? "Dialog.Overwrite" : "Dialog.Save"),
                SoAHudDraw.SaveFill, SoAHudDraw.SaveBorder, save.Contains(mouse), key: "Enter");
        }

        private static void DrawNameField(SpriteBatch spriteBatch, Rectangle panel)
        {
            StructureDialogFrame.SectionLabel(spriteBatch, ToolText.Get("Dialog.NameLabel"), LeftX(panel), Top(panel),
                LeftColumnWidth);

            Rectangle field = FieldBounds(panel);
            Color border = _fileExists ? SoAHudDraw.WarnText
                : _fieldFocused ? SoAHudDraw.ActiveBorder : SoAHudDraw.CardBorder;
            SoAHudDraw.Inset(spriteBatch, field, border);

            bool caret = _fieldFocused && (int)(Main.GlobalTimeWrappedHourly * 2f) % 2 == 0;
            string shown = StructureDialogFrame.Ellipsize(_name, field.Width - 44, 0.9f);
            var textPosition = new Vector2(field.X + 10, field.Y + 7);
            SoAHudDraw.Text(spriteBatch, shown, textPosition, Color.White, 0.9f);
            if (caret)
            {
                float caretX = textPosition.X + SoAHudDraw.Measure(shown, 0.9f).X + 1;
                SoAHudDraw.Fill(spriteBatch, new Rectangle((int)caretX, field.Y + 8, 2, field.Height - 16), SoAHudDraw.ActiveBorder);
            }

            var pencil = new Rectangle(field.Right - 26, field.Y + 10, 14, 14);
            if (!DevIcons.TryDraw(spriteBatch, "Pencil", pencil, Color.White * (_fieldFocused ? 1f : 0.6f)))
                SoAHudDraw.Pencil(spriteBatch, pencil, SoAHudDraw.DimText);

            // Куда ляжет файл: метка папки и итоговое имя — видно, во что превратится введённое
            int y = Top(panel) + FileLineY;
            bool toSources = _saveToSources && _sourcesAvailable;
            StructureSource source = toSources ? StructureSource.Sources : StructureSource.Export;
            int pill = SoAHudDraw.Pill(spriteBatch, new Vector2(field.X, y), ToolText.Get("Library.Source." + source),
                StructureLibraryDialog.SourceColor(source));

            string file = SanitizeFileName(_name);
            string fileText = file.Length == 0 ? ToolText.Get("Dialog.NoName") : file + StructureIO.Extension;
            Color fileColor = file.Length == 0 ? SoAHudDraw.WarnText : _fileExists ? SoAHudDraw.WarnText : SoAHudDraw.DimText;
            if (_fileExists)
                fileText = ToolText.Get("Dialog.WarnOverwrite", fileText);
            SoAHudDraw.Text(spriteBatch, StructureDialogFrame.Ellipsize(fileText, LeftColumnWidth - pill - 8, 0.74f),
                new Vector2(field.X + pill + 8, y + 1), fileColor, 0.74f);
        }

        // Галочка «в исходники мода» есть, только если исходники лежат на этой машине
        private static void DrawTarget(SpriteBatch spriteBatch, Rectangle panel, Point mouse)
        {
            Rectangle row = TargetRowBounds(panel);
            if (_sourcesAvailable)
            {
                SoAHudDraw.Toggle(spriteBatch, row, ToolText.Get("Dialog.ToSources"), _saveToSources, row.Contains(mouse));
                return;
            }

            SoAHudDraw.Text(spriteBatch, ToolText.Get("Dialog.ToExport"), new Vector2(row.X, row.Y + 3),
                SoAHudDraw.DimText, 0.8f);
        }

        private static void DrawFilters(SpriteBatch spriteBatch, Rectangle panel, Point mouse)
        {
            StructureDialogFrame.SectionLabel(spriteBatch, ToolText.Get("Dialog.FiltersLabel"), LeftX(panel),
                Top(panel) + FiltersLabelY, LeftColumnWidth);

            for (int i = 0; i < Filters.Length; i++)
            {
                Rectangle row = FilterRowBounds(panel, i);
                SoAHudDraw.Toggle(spriteBatch, row, ToolText.Get("Filters." + Filters[i].Key),
                    StructureSelection.HasFilter(Filters[i].Flag), row.Contains(mouse), 0.8f);
            }
        }

        private static void DrawSummary(SpriteBatch spriteBatch, Rectangle panel)
        {
            int x = LeftX(panel);
            StructureDialogFrame.SectionLabel(spriteBatch, ToolText.Get("Dialog.SummaryLabel"), x,
                Top(panel) + SummaryLabelY, LeftColumnWidth);

            var card = new Rectangle(x, Top(panel) + SummaryTop, LeftColumnWidth, 3 * StructureDialogFrame.StatRowHeight + 14);
            SoAHudDraw.Card(spriteBatch, card, SoAHudDraw.InsetFill * 0.6f, SoAHudDraw.CardBorder * 0.7f, shadow: false);
            StructureDialogFrame.StatGrid(spriteBatch, new Rectangle(card.X + 12, card.Y + 8, card.Width - 12, card.Height), 2,
                (ToolText.Get("Stats.Size"), ToolText.Get("Stats.SizeValue", _area.Width, _area.Height)),
                (ToolText.Get("Stats.Cells"), _stats.Cells.ToString()),
                (ToolText.Get("Stats.Blocks"), _stats.Tiles.ToString()),
                (ToolText.Get("Stats.Kinds"), _stats.TileKinds.ToString()),
                (ToolText.Get("Stats.Walls"), _stats.Walls.ToString()),
                (ToolText.Get("Stats.Liquids"), _stats.Liquids.ToString()));

            StructureData data = _preview.Data;
            if (data != null && data.HasChests)
            {
                int y = card.Bottom + 8;
                SoAHudDraw.Text(spriteBatch, StructureDialogFrame.Ellipsize(ToolText.Get("Dialog.WarnChests"),
                    LeftColumnWidth, 0.76f), new Vector2(x, y), SoAHudDraw.WarnText, 0.76f);
            }
        }

        private static void DrawPreview(SpriteBatch spriteBatch, Rectangle panel)
        {
            Rectangle box = PreviewBounds(panel);
            _preview.Draw(spriteBatch, box);
            StructureDialogFrame.PreviewCaption(spriteBatch, box, _preview.DescribeHover(), ToolText.Get("Preview.Hint"));
        }
    }
}
