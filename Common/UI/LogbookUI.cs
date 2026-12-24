using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using ReLogic.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.UI;
using SoA.Common.Systems.Fishing;
using SoA.Common.Systems.Telescope;
using SoA.Content.Biomes;
using SoA.Content.Items.Tools;

namespace SoA.Common.UI
{
    // Журнал смотрительницы (Items/Tools/KeepersLogbook): раскрытая книга. Слева воды — Ничий берег
    // и остальной мир, справа их улов с шансами при базовой силе рыбалки (CatchOdds.BasePower).
    // Мышь на шансе — плашка над ним: на сколько процентов его меняет снасть игрока сейчас и каким
    // он выходит. Видны только открытые воды и те, где герой уже ловил (FishingWater.ShownTo).
    // Книга не держит игрока на месте. Закрыть: Esc, крестик, предмет ещё раз, разговор, сундук.
    // Арт: ~/.cache/soa-art/logbook/book.py
    public class LogbookUI : ModSystem
    {
        // ---------- раскладка, пиксели интерфейса от угла книги ----------
        private const int BookWidth = 760, BookHeight = 524;
        private const int WatersTop = 44, WaterRow = 28;
        private const int ShoreX = 46, WorldX = 204, WaterWidth = 150;
        private const int PageX = 404, PageWidth = 304;
        private const int TitleY = 40, SubtitleY = 70, ListY = 104, ListRow = 26, ListRows = 14;
        private const int ShareRight = PageX + PageWidth - 14;
        private const int SketchBottom = 484;

        private static readonly Rectangle Book = new(0, 0, BookWidth, BookHeight);
        private static readonly Rectangle Marker = new(0, 526, 150, 26);       // выбранные воды
        private static readonly Rectangle CloseMark = new(152, 526, 18, 18);
        private static readonly Rectangle Thumb = new(172, 526, 8, 26);        // бегунок прокрутки
        private static readonly Rectangle Flourish = new(182, 526, 10, 10);    // ромбик по краям заголовка группы
        private static readonly Rectangle Sketch = new(194, 526, 130, 190);    // маяк пером

        private const int OpenTicks = 12;
        private const int InkTicks = 10;        // строка проступает
        private const int InkStep = 1;          // и каждая следующая на столько позже
        private const float NameScale = 0.84f, HeaderScale = 0.8f, TitleScale = 1.15f;

        private static readonly Color Ink = new(58, 40, 30);
        private static readonly Color InkSoft = new(128, 98, 70);
        private static readonly Color InkBlue = new(38, 74, 118);
        private static readonly Color InkRed = new(150, 48, 38);
        private static readonly Color RowHover = new Color(120, 84, 44) * 0.15f;
        private static readonly Color MoreText = new(140, 226, 130);
        private static readonly Color LessText = new(255, 138, 112);

        private const int BiomeColumns = 16, BiomeSide = 30;   // лист значков бестиария

        private static Asset<Texture2D> _sheet, _biomes, _shoreIcon;

        private static bool _open;
        private static float _show;
        private static int _time;
        private static FishingWater _water;
        private static WaterDepth _depth;
        private static CatchOdds _odds;
        private static int _inkFrom;            // когда страница начала проступать
        private static int _scroll;
        private static string _hover;
        private static bool _mouseOver;
        private static CatchOdds.Tackle _tackle;
        private static readonly Dictionary<(string, WaterDepth), CatchOdds> _pages = new();

        // Строка правой страницы: заголовок группы или улов
        private readonly record struct Row(string Header, CatchOdds.Entry Entry);
        private static readonly List<Row> _rows = new();

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _sheet = ModContent.Request<Texture2D>("SoA/Assets/Textures/UI/LogbookSheet");
            _biomes = ModContent.Request<Texture2D>("Terraria/Images/UI/Bestiary/Icon_Tags_Shadow");
        }

        public override void ClearWorld()
        {
            _open = false;
            KeepersLogbook.ShowReading(false);
            _show = 0f;
            _water = null;
            _odds = null;
            _pages.Clear();
        }

        // ---------- открыть и закрыть ----------

        public static void Toggle()
        {
            if (_open)
            {
                Close();
                return;
            }
            Player player = Main.LocalPlayer;
            if (TelescopeView.Busy)
                return;

            _open = true;
            KeepersLogbook.ShowReading(true);
            _show = 0f;
            Main.playerInventory = false;
            _pages.Clear();     // мир мог шагнуть дальше: хардмод, новые моды в улове, найденный ключ

            // Книга открывается там, где стоишь; если эта страница закрыта — на прежней
            Point tile = player.Center.ToTileCoordinates();
            FishingWater here = FishingWaters.At(player, tile.X, tile.Y);
            if (!here.ShownTo(player))
                here = _water != null && _water.ShownTo(player) ? _water : FishingWaters.Find("Forest");
            WaterDepth depth = FishingWaters.HeightAt(tile.Y) >= 2 ? WaterDepth.Cavern : WaterDepth.Surface;
            Select(here, here.ShownDepths().Contains(depth) ? depth : here.Depths[0]);
            SoundEngine.PlaySound(SoundID.MenuOpen with { Pitch = -0.2f });
        }

        private static void Close()
        {
            if (!_open)
                return;
            _open = false;
            KeepersLogbook.ShowReading(false);
            SoundEngine.PlaySound(SoundID.MenuClose with { Pitch = -0.2f });
        }

        private static void Select(FishingWater water, WaterDepth depth)
        {
            _water = water;
            _depth = depth;
            _scroll = 0;
            _rows.Clear();
            if (!_pages.TryGetValue((water.Key, depth), out _odds))
                _pages[(water.Key, depth)] = _odds = new CatchOdds(water, depth);
        }

        // ---------- такт ----------

        public override void UpdateUI(GameTime gameTime)
        {
            if (Main.dedServ)
                return;

            _show = MathHelper.Clamp(_show + (_open ? 1f : -1.5f) / OpenTicks, 0f, 1f);
            if (_show <= 0f)
                return;
            _time++;

            Player player = Main.LocalPlayer;
            if (_open && (player.dead || player.talkNPC >= 0 || player.sign >= 0 || player.chest != -1 || Main.playerInventory
                || Main.mapFullscreen || Main.ingameOptionsWindow || TelescopeView.Busy))
                Close();
            if (!_open)
                return;

            _odds.Advance();
            if (_odds.Entries != null && _rows.Count == 0)
                BuildRows();
            _tackle = CatchOdds.Tackle.Of(player);

            if (_mouseOver)
            {
                PlayerInput.LockVanillaMouseScroll(nameof(LogbookUI));
                _scroll -= Math.Sign(PlayerInput.ScrollWheelDeltaForUI) * 2;
            }
            _scroll = Math.Clamp(_scroll, 0, Math.Max(0, _rows.Count - ListRows));
        }

        private static void BuildRows()
        {
            var group = CatchGroup.Fish;
            foreach (CatchOdds.Entry entry in _odds.Entries)
            {
                if (entry.Group != group)
                    _rows.Add(new Row(Text($"Groups.{entry.Group}"), default));
                group = entry.Group;
                _rows.Add(new Row(null, entry));
            }
            _inkFrom = _time;
        }

        // Esc закрывает книгу, а не открывает инвентарь. Клавишу глотаем, пока её не отпустят
        private class Reader : ModPlayer
        {
            private bool _escHeld;

            public override void SetControls()
            {
                if (Player.whoAmI != Main.myPlayer || !_open && !_escHeld)
                    return;
                _escHeld = Player.controlInv;
                if (!Player.controlInv)
                    return;
                Player.controlInv = false;
                Close();
            }
        }

        // ---------- отрисовка ----------

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (_show <= 0f || _water == null)
                return;
            int index = layers.FindIndex(layer => layer.Name == "Vanilla: Mouse Text");
            if (index < 0)
                return;
            layers.Insert(index, new LegacyGameInterfaceLayer("SoA: Keeper's Logbook", () =>
            {
                Draw(Main.spriteBatch);
                return true;
            }, InterfaceScaleType.UI));
        }

        private static string Text(string key) => Language.GetTextValue($"Mods.SoA.Logbook.{key}");

        private static void Draw(SpriteBatch sb)
        {
            float ease = 1f - MathF.Pow(1f - _show, 3f);
            int left = (Main.screenWidth - BookWidth) / 4 * 2;
            int top = Math.Max(4, (Main.screenHeight - BookHeight) / 4 * 2) + (int)((1f - ease) * 12f) * 2;
            var origin = new Vector2(left, top);
            var mouse = new Point(Main.mouseX, Main.mouseY);

            _mouseOver = _open && _show >= 1f && !PlayerInput.IgnoreMouseInterface
                && new Rectangle(left, top, BookWidth, BookHeight).Contains(mouse);
            if (_mouseOver)
                Main.LocalPlayer.mouseInterface = true;

            Restart(sb, SamplerState.PointClamp);
            sb.Draw(_sheet.Value, origin, Book, Color.White * ease);
            // Уменьшенным буквам и иконкам нужно сглаживание: точечная выборка съедает у них столбцы
            Restart(sb, SamplerState.LinearClamp);

            string hover = null;
            DrawWaters(sb, origin, mouse, ease, ref hover);
            DrawPage(sb, origin, mouse, ease, ref hover);

            var close = new Rectangle(left + BookWidth - 46, top + 24, CloseMark.Width, CloseMark.Height);
            bool closing = Hovered(close, mouse, 4);
            sb.Draw(_sheet.Value, close, CloseMark, (closing ? Color.White : Color.White * 0.6f) * ease);
            if (closing)
            {
                hover = "close";
                if (Clicked())
                    Close();
            }

            if (hover != null && hover != _hover)
                SoundEngine.PlaySound(SoundID.MenuTick);
            _hover = hover;

            sb.End();
            sb.Begin(SpriteSortMode.Deferred, null, null, null, null, null, Main.UIScaleMatrix);
        }

        private static void Restart(SpriteBatch sb, SamplerState sampler)
        {
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, sampler, DepthStencilState.None,
                RasterizerState.CullCounterClockwise, null, Main.UIScaleMatrix);
        }

        private static bool Hovered(Rectangle area, Point mouse, int grow = 0)
        {
            area.Inflate(grow, grow);
            return _mouseOver && area.Contains(mouse);
        }

        private static bool Clicked()
        {
            if (!Main.mouseLeft || !Main.mouseLeftRelease)
                return false;
            Main.mouseLeftRelease = false;
            return true;
        }

        // Левая страница: слева Ничий берег, справа остальной мир
        private static void DrawWaters(SpriteBatch sb, Vector2 origin, Point mouse, float alpha, ref string hover)
        {
            Player player = Main.LocalPlayer;
            foreach (bool shore in new[] { true, false })
            {
                FishingWater[] waters = FishingWaters.All.Where(water => water.Shore == shore && water.ShownTo(player)).ToArray();
                int x = (int)origin.X + (shore ? ShoreX : WorldX);
                int y = (int)origin.Y + WatersTop;
                if (waters.Length > 0)
                {
                    WriteFit(sb, Text(shore ? "Shore" : "World"), new Vector2(x + 4, y), InkSoft * alpha, HeaderScale, WaterWidth - 8);
                    y += WaterRow - 4;
                }

                foreach (FishingWater water in waters)
                {
                    var row = new Rectangle(x, y, WaterWidth, WaterRow - 2);
                    bool chosen = water == _water;
                    bool over = Hovered(row, mouse);
                    if (chosen)
                        sb.Draw(_sheet.Value, new Vector2(x, y), Marker, Color.White * alpha);
                    else if (over)
                        SoAHudDraw.Fill(sb, row, RowHover * alpha);

                    DrawBiomeIcon(sb, water.Icon, new Vector2(x + 2, y - 2), alpha);
                    WriteFit(sb, water.Name, new Vector2(x + 34, y + 3), (chosen ? InkBlue : Ink) * alpha, NameScale, WaterWidth - 40);

                    if (over)
                    {
                        hover = water.Key;
                        if (!chosen && Clicked())
                        {
                            Select(water, water.Depths[0]);
                            SoundEngine.PlaySound(SoundID.MenuOpen with { Pitch = 0.2f, Volume = 0.6f });
                        }
                    }
                    y += WaterRow;
                }

                // Под короткой колонкой берега — рисунок пером
                int sketchTop = (int)origin.Y + SketchBottom - Sketch.Height;
                if (shore && y <= sketchTop)
                    sb.Draw(_sheet.Value, new Vector2(x + 8, sketchTop), Sketch, Color.White * (0.8f * alpha));
            }
        }

        private static void DrawPage(SpriteBatch sb, Vector2 origin, Point mouse, float alpha, ref string hover)
        {
            Vector2 page = origin + new Vector2(PageX, 0f);
            WriteFit(sb, _water.Name, page + new Vector2(0f, TitleY), Ink * alpha, TitleScale, PageWidth - 40);

            // Слои: поверхность, пещеры, заражённый лёд
            List<WaterDepth> depths = _water.ShownDepths();
            float x = page.X;
            for (int i = 0; i < depths.Count && depths.Count > 1; i++)
            {
                WaterDepth depth = depths[i];
                string name = Text($"Depths.{depth}");
                Vector2 size = SoAHudDraw.Measure(name, HeaderScale);
                var area = new Rectangle((int)x, (int)page.Y + SubtitleY, (int)size.X, 22);
                bool chosen = depth == _depth;
                bool over = Hovered(area, mouse, 3);
                Write(sb, name, new Vector2(area.X, area.Y), (chosen ? InkBlue : over ? Ink : InkSoft) * alpha, HeaderScale);
                if (chosen)
                    SoAHudDraw.Fill(sb, new Rectangle(area.X, area.Y + 20, area.Width, 2), InkBlue * alpha);
                if (over)
                {
                    hover = $"depth{depth}";
                    if (!chosen && Clicked())
                    {
                        Select(_water, depth);
                        SoundEngine.PlaySound(SoundID.MenuOpen with { Pitch = 0.3f, Volume = 0.5f });
                    }
                }
                x += size.X + 16f;
            }

            // Сила рыбалки, для которой стоят числа
            string power = Language.GetTextValue("GameUI.FishingPower", CatchOdds.BasePower);
            Vector2 powerSize = SoAHudDraw.Measure(power, 0.72f);
            var powerAt = new Rectangle((int)(origin.X + ShareRight - powerSize.X), (int)page.Y + SubtitleY + 2, (int)powerSize.X, 18);
            // Длинные названия слоёв теснят подпись — тогда она уходит под список
            if (x > powerAt.X && depths.Count > 1)
                powerAt.Y = (int)page.Y + ListY + ListRow * ListRows + 6;
            Write(sb, power, new Vector2(powerAt.X, powerAt.Y), InkSoft * alpha, 0.72f);

            SoAHudDraw.Fill(sb, new Rectangle((int)page.X, (int)page.Y + ListY - 6, PageWidth - 12, 2), InkSoft * (0.45f * alpha));

            Action badge = null;
            if (Hovered(powerAt, mouse, 2))
                badge = () => DrawBadge(sb, powerAt, _tackle.Power / (float)CatchOdds.BasePower, _tackle.Power.ToString());

            for (int i = 0; i < ListRows && _scroll + i < _rows.Count; i++)
            {
                Row row = _rows[_scroll + i];
                float ink = MathHelper.Clamp((_time - _inkFrom - i * InkStep) / (float)InkTicks, 0f, 1f) * alpha;
                var area = new Rectangle((int)page.X, (int)page.Y + ListY + i * ListRow, PageWidth - 12, ListRow);
                if (row.Header != null)
                    DrawHeader(sb, row.Header, area, ink);
                else
                    DrawCatch(sb, row.Entry, area, mouse, ink, ref hover, ref badge);
            }

            int hidden = _rows.Count - ListRows;
            if (hidden > 0)
            {
                int track = ListRow * ListRows - Thumb.Height;
                var at = new Vector2(page.X + PageWidth - 6, page.Y + ListY + track * _scroll / hidden / 2 * 2);
                sb.Draw(_sheet.Value, at, Thumb, Color.White * alpha);
            }
            badge?.Invoke();
        }

        private static void DrawHeader(SpriteBatch sb, string text, Rectangle area, float ink)
        {
            Vector2 size = SoAHudDraw.Measure(text, HeaderScale);
            float x = area.X + (area.Width - size.X) / 2f;
            Write(sb, text, new Vector2(x, area.Y + 5), InkSoft * ink, HeaderScale);
            sb.Draw(_sheet.Value, new Vector2(x - 18, area.Y + 9), Flourish, Color.White * ink);
            sb.Draw(_sheet.Value, new Vector2(x + size.X + 8, area.Y + 9), Flourish, Color.White * ink);
        }

        private static void DrawCatch(SpriteBatch sb, CatchOdds.Entry entry, Rectangle area, Point mouse, float ink,
            ref string hover, ref Action badge)
        {
            Item item = ContentSamples.ItemsByType[entry.Item];
            string share = Percent(entry.BaseShare);
            float shareWidth = SoAHudDraw.Measure(share, NameScale).X;
            var shareAt = new Rectangle((int)(area.Right - 2 - shareWidth), area.Y + 3, (int)shareWidth, ListRow - 6);

            bool overRow = Hovered(area, mouse);
            bool overShare = overRow && mouse.X >= shareAt.X - 10;
            if (overRow)
                SoAHudDraw.Fill(sb, area, RowHover * ink);

            DrawIcon(sb, entry.Item, new Vector2(area.X + 14, area.Y + 13), ink);
            float nameWidth = WriteFit(sb, item.Name, new Vector2(area.X + 32, area.Y + 3), Ink * ink, NameScale, area.Width - 44 - shareWidth);
            for (float x = area.X + 38 + nameWidth; x < shareAt.X - 6; x += 6f)
                SoAHudDraw.Fill(sb, new Rectangle((int)x / 2 * 2, area.Y + 18, 2, 2), InkSoft * (0.55f * ink));
            Write(sb, share, new Vector2(shareAt.X, area.Y + 3), (overShare ? InkBlue : Ink) * ink, NameScale);

            if (!overRow)
                return;
            hover = $"catch{entry.Group}{entry.Item}{(overShare ? "%" : "")}";
            if (overShare)
            {
                float now = _odds.Share(entry, _tackle);
                badge = () => DrawBadge(sb, shareAt, now / entry.BaseShare, Percent(now));
                return;
            }
            Main.HoverItem = item.Clone();
            Main.hoverItemName = item.Name;
        }

        // Плашка над числом: насколько его меняет снасть и сколько выходит
        private static void DrawBadge(SpriteBatch sb, Rectangle over, float ratio, string result)
        {
            int change = (int)MathF.Round((ratio - 1f) * 100f);
            string text = change < 0 ? $"−{-change}%" : $"+{change}%";
            Color color = change < 0 ? LessText : change > 0 ? MoreText : SoAHudDraw.BodyText;

            Vector2 size = SoAHudDraw.Measure(text);
            Vector2 resultSize = SoAHudDraw.Measure(result, 0.8f);
            int width = (int)(size.X + resultSize.X) + 30;
            var card = new Rectangle(over.Center.X - width / 2, over.Y - 34, width, 30);
            SoAHudDraw.Card(sb, card, SoAHudDraw.CardFill, SoAHudDraw.CardBorderHot);
            SoAHudDraw.Text(sb, text, new Vector2(card.X + 10, card.Y + 3), color);
            SoAHudDraw.Text(sb, result, new Vector2(card.X + 20 + size.X, card.Y + 7), SoAHudDraw.BodyText, 0.8f);
        }

        private static string Percent(float share)
        {
            float percent = share * 100f;
            if (percent > 0f && percent < 0.01f)
                return "<0.01%";
            string format = percent >= 10f ? "0" : percent >= 1f ? "0.0" : "0.00";
            return percent.ToString(format, CultureInfo.InvariantCulture) + "%";
        }

        private static void DrawBiomeIcon(SpriteBatch sb, int icon, Vector2 position, float alpha)
        {
            if (icon == FishingWater.ShoreIcon)
            {
                _shoreIcon ??= ModContent.Request<Texture2D>(ModContent.GetInstance<NobodysShoreBiome>().BestiaryIcon);
                sb.Draw(_shoreIcon.Value, position, Color.White * alpha);
                return;
            }
            var frame = new Rectangle(icon % BiomeColumns * BiomeSide, icon / BiomeColumns * BiomeSide, BiomeSide, BiomeSide);
            sb.Draw(_biomes.Value, position, frame, Color.White * alpha);
        }

        private static void DrawIcon(SpriteBatch sb, int type, Vector2 center, float alpha)
        {
            const float side = 24f;
            Main.instance.LoadItem(type);
            Texture2D texture = TextureAssets.Item[type].Value;
            Rectangle frame = Main.itemAnimations[type]?.GetFrame(texture) ?? texture.Frame();
            float scale = Math.Min(1f, side / Math.Max(frame.Width, frame.Height));
            sb.Draw(texture, center, frame, Color.White * alpha, 0f, frame.Size() / 2f, scale, SpriteEffects.None, 0f);
        }

        // Чернила: без обводки, она на бумаге читается грязью
        private static void Write(SpriteBatch sb, string text, Vector2 position, Color color, float scale)
            => sb.DrawString(FontAssets.MouseText.Value, text, new Vector2((int)position.X, (int)position.Y), color, 0f, Vector2.Zero,
                scale, SpriteEffects.None, 0f);

        // Длинная надпись сжимается под место. Возвращает занятую ширину
        private static float WriteFit(SpriteBatch sb, string text, Vector2 position, Color color, float scale, float maxWidth)
        {
            float width = SoAHudDraw.Measure(text, 1f).X;
            float fit = Math.Min(scale, maxWidth / Math.Max(width, 1f));
            position.Y += (scale - fit) * 12f;
            Write(sb, text, position, color, fit);
            return width * fit;
        }
    }
}
