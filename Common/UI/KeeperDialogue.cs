using System;
using System.Collections.Generic;
using System.Text;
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
using SoA.Common.Config;
using SoA.Content.NPCs.Town;

namespace SoA.Common.UI
{
    // Своё окно разговора со Смотрительницей маяка вместо ванильного. Приёмы — из диалогов
    // Calamity Fables и The Stars Above (код не брался):
    //   - латунная рамка с табличкой имени, портрет в иллюминаторе-циферблате (часы с её шляпы);
    //     за ней в иллюминаторе — её море и небо как сейчас в игре, с лучом маяка (KeeperDialogue.Scene.cs);
    //   - поле с отсветом лампы, блеск по латуни при открытии, вспышки камней, пылинки,
    //     подчёркивание кнопки под мышью (KeeperDialogue.Fx.cs);
    //   - текст печатается по буквам: буква всплывает и проявляется, после запятой короткая пауза,
    //     под печать тикают часы; клик по окну — показать всё сразу;
    //   - в портрете она говорит (кадр 19) пока печатается текст, и иногда моргает (кадр 20);
    //   - *слово* в тексте выделяется сиреневым и чуть качается;
    //   - по окну время от времени проходит луч маяка;
    //   - стрелка часов стоит, а в кровавую луну идёт (Docs/Story.md, «Часы на шляпе»);
    //   - «Расспросить» открывает выбор темы (LighthouseKeeper.Topics) вместо обычных кнопок;
    //     темы, где она расскажет новое, сиреневые. Кнопки не влезли в строку — переносятся.
    // Текст — Main.npcChatText, «Купить» идёт через NPCLoader, как у ванили.
    // С геймпадом и при выключенной настройке остаётся ванильное окно (разметка * убирается).
    // Арт: Docs/art_refs/lighthouse_keeper/make_dialogue_ui.py, звук: make_tick.py
    public partial class KeeperDialogue : ModSystem
    {
        // ---------- раскладка, пиксели интерфейса ----------
        private const int PanelWidth = 680;
        private const int PanelTop = 100;
        // Рамка по картинке ChatGPT (gpt/frame_chatgpt.png): углы с накладками тянутся планками,
        // звезда сверху, ромб снизу и заклёпки по бокам рисуются поверх, не растягиваясь.
        // Размеры частей — из make_dialogue_ui.py (он печатает их при сборке)
        private const int SliceW = 56, SliceTop = 44, SliceBottom = 38;
        private const int TopOrnX = -64, TopOrnY = -24;      // от центра и верха рамки
        private const int BottomOrnX = -44, BottomOrnY = -24; // от центра и низа рамки
        private const int RivetY = -12;       // от середины высоты; правая заклёпка — зеркало левой у правого края
        private const int FillInset = 8;                     // поле окна заходит под планки
        private const int Inset = 18;                        // толщина планок
        private const int PortholeSize = 132;
        private const int PortholeX = 34, PortholeY = 20;
        private const int TextLeft = PortholeX + PortholeSize + 20;
        private const int TextTop = 40;
        private const int TextRight = 46;                    // справа угловая накладка
        private const int BottomClear = 26;                  // нижняя планка и ромб
        private const int MinHeight = 180;
        private const int PlateX = 60;
        private const int LineHeight = 28;
        private const int ButtonRow = 32;
        private const int DividerGap = 10;
        private const int PlateCap = 10;
        private const int PlateTextPad = 16;

        // ---------- время, тики ----------
        private const int OpenTicks = 12;
        private const float CharsPerTick = 1.2f;
        private const float CharFadeTicks = 5f;
        private const float CharRise = 5f;
        private const int CommaPause = 4;
        private const int TickEveryLetters = 3;
        private const int MouthTicks = 5;
        private const int BeamPeriod = 480;
        private const int BeamTicks = 80;
        private const int BloodClockStepTicks = 15;
        private const int StandingClockHour = 11;   // стоит без пяти полночь

        private static readonly Color TextColor = new(232, 222, 186);
        private static readonly Color AccentColor = new(201, 158, 255);
        private static readonly Color HoverColor = new(255, 208, 112);
        private static readonly Color Border = new(8, 8, 20);
        private static readonly Color PlateText = new(40, 28, 18);
        private static readonly Color DividerColor = new(150, 108, 44);
        private static readonly Color DividerLight = new(236, 198, 110);

        // Все куски окна — в одном листе DialogSheet.png. Раскладка общая со скриптом
        // Docs/art_refs/lighthouse_keeper/make_dialogue_ui.py (LAYOUT), менять вместе
        private static Asset<Texture2D> _sheet;
        private static readonly Rectangle Porthole = new(0, 0, 132, 130);
        private static readonly Rectangle PortholeBack = new(134, 0, 132, 132);
        private static readonly Rectangle PortholeGlass = new(268, 0, 132, 132);
        private static readonly Rectangle FrameSlices = new(0, 134, 114, 84);
        private static readonly Rectangle FrameTop = new(116, 134, 132, 52);
        private static readonly Rectangle FrameBottom = new(250, 134, 92, 28);
        private static readonly Rectangle FrameRivet = new(344, 134, 22, 28);   // левая; правая — она же зеркально
        private static readonly Rectangle Nameplate = new(250, 164, 32, 24);
        private static readonly Rectangle Diamond = new(284, 164, 10, 10);
        private static readonly Rectangle ClockBead = new(296, 164, 6, 6);
        private static readonly Rectangle BeamBand = new(304, 164, 48, 2);
        private static SoundStyle _tick;

        private struct Glyph
        {
            public string Ch;
            public Vector2 Pos;
            public bool Accent;
        }

        // Кусок слова с одним выделением: рисуется одной строкой, чтобы шрифт держал свой кернинг.
        // Поштучно рисуются только буквы, которые ещё проявляются
        private struct Run
        {
            public int Start, End;
            public string Text;
            public bool Accent;
        }

        private static readonly List<Glyph> _glyphs = new();
        private static readonly List<Run> _runs = new();
        private static string _source;
        private static int _lines;
        private static float _reveal;
        private static int _pause;
        // такт (_time), на котором буква появилась: проявление идёт по своим часам буквы,
        // поэтому доигрывает и в паузе, и после конца текста
        private static readonly List<float> _born = new();
        private static int _sinceTick;
        private static int _open;
        private static int _npc = -1;
        private static uint _lastDraw;
        private static bool _active;
        private static int _time;
        private static int _blink;
        private static int _nextBlink = 150;
        private static float _height;
        private static int _hover = -1;
        private static int _beamTimer;
        private static int _clockStep = StandingClockHour;
        private static int _clockTimer;

        // ---------- кнопки ----------
        private const int IdShop = 0, IdAsk = 1, IdClose = 2, IdBack = 3, IdTopic = 100;
        private const int ButtonPad = 16, ButtonGap = 44;

        private struct Button
        {
            public string Text;
            public int Id;
            public bool Fresh;
            public int Row, X;
        }

        private static readonly List<Button> _buttons = new();
        private static int _buttonRows = 1;
        private static bool _menu;   // открыт выбор темы

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _sheet = ModContent.Request<Texture2D>("SoA/Assets/Textures/UI/Keeper/DialogSheet");
            _tick = new SoundStyle("SoA/Assets/Sounds/Keeper/Tick", 1, 3)
            {
                Volume = 0.32f,
                PitchVariance = 0.12f,
                MaxInstances = 4,
                SoundLimitBehavior = SoundLimitBehavior.IgnoreNew
            };
            On_Main.GUIChatDrawInner += DrawChat;
        }

        public override void Unload()
        {
            _glyphs.Clear();
        }

        // ---------- разметка ----------

        // *слово* — выделение. В ванильном окне звёздочки не нужны
        public static string StripMarkup(string text) => text?.Replace("*", "");

        private static bool IsKeeperChat()
        {
            Player p = Main.LocalPlayer;
            return p.sign == -1 && p.talkNPC >= 0 && Main.npc[p.talkNPC].active
                && Main.npc[p.talkNPC].type == ModContent.NPCType<LighthouseKeeper>();
        }

        private static bool TakeOver() =>
            IsKeeperChat() && SoAClientConfig.Instance.KeeperDialogue && !PlayerInput.UsingGamepadUI
            && !string.IsNullOrEmpty(Main.npcChatText);

        private static void DrawChat(On_Main.orig_GUIChatDrawInner orig, Main self)
        {
            if (TakeOver())
            {
                Draw(Main.spriteBatch);
                return;
            }
            if (IsKeeperChat() && Main.npcChatText.Contains('*'))
                Main.npcChatText = StripMarkup(Main.npcChatText);
            orig(self);
        }

        // ---------- раскладка текста ----------

        private static void Build(string text)
        {
            _glyphs.Clear();
            _runs.Clear();
            DynamicSpriteFont font = FontAssets.MouseText.Value;
            float maxWidth = PanelWidth - TextLeft - TextRight;
            float space = font.MeasureString(" ").X;

            var chars = new List<(char c, bool accent)>(text.Length);
            bool accent = false;
            foreach (char c in text)
            {
                if (c == '*')
                    accent = !accent;
                else
                    chars.Add((c, accent));
            }

            float x = 0f, y = 0f;
            int lines = 1;
            var word = new StringBuilder();
            int i = 0;
            while (i < chars.Count)
            {
                char c = chars[i].c;
                if (c == '\n')
                {
                    x = 0f; y += LineHeight; lines++; i++;
                    continue;
                }
                if (c == ' ')
                {
                    if (x > 0f)
                        x += space;
                    i++;
                    continue;
                }
                int j = i;
                word.Clear();
                while (j < chars.Count && chars[j].c != ' ' && chars[j].c != '\n')
                    word.Append(chars[j++].c);
                string w = word.ToString();
                float width = font.MeasureString(w).X;
                if (x > 0f && x + width > maxWidth)
                {
                    x = 0f; y += LineHeight; lines++;
                }
                for (int k = i; k < j; k++)
                {
                    float off = k == i ? 0f : font.MeasureString(w.Substring(0, k - i)).X;
                    _glyphs.Add(new Glyph { Ch = chars[k].c.ToString(), Pos = new Vector2(x + off, y), Accent = chars[k].accent });
                }
                int runStart = _glyphs.Count - (j - i);
                for (int k = runStart; k < _glyphs.Count; k++)
                {
                    if (k == _glyphs.Count - 1 || _glyphs[k + 1].Accent != _glyphs[runStart].Accent)
                    {
                        var sbRun = new StringBuilder();
                        for (int m = runStart; m <= k; m++)
                            sbRun.Append(_glyphs[m].Ch);
                        _runs.Add(new Run { Start = runStart, End = k + 1, Text = sbRun.ToString(), Accent = _glyphs[runStart].Accent });
                        runStart = k + 1;
                    }
                }
                x += width;
                i = j;
            }
            _lines = lines;
        }

        private static void Restart(string text, bool opening)
        {
            _source = text;
            Build(text);
            _reveal = 0f;
            _born.Clear();
            _pause = opening ? OpenTicks / 2 : 2;
            _sinceTick = TickEveryLetters - 1;
        }

        private static bool Typing => _reveal < _glyphs.Count;

        // отметить время появления у букв, которые только что открылись
        private static void StampBorn()
        {
            while (_born.Count < _glyphs.Count && _born.Count < _reveal)
                _born.Add(_time - (_reveal - _born.Count) / CharsPerTick);
        }

        private static float Age(int i) => i < _born.Count ? _time - _born[i] : -1f;

        // ---------- такт ----------

        public override void UpdateUI(GameTime gameTime)
        {
            if (Main.dedServ)
                return;

            bool shown = Main.GameUpdateCount - _lastDraw <= 2 && TakeOver();
            if (!shown)
            {
                if (_active)
                {
                    _active = false;
                    _source = null;
                    _open = 0;
                    _height = 0f;
                    _hover = -1;
                    _menu = false;
                    ResetFx();
                }
                return;
            }
            _active = true;
            _time++;
            if (_open < OpenTicks)
                _open++;
            UpdateScene();
            UpdateFx();

            // печать
            if (_pause > 0)
                _pause--;
            else if (Typing)
            {
                int from = (int)_reveal;
                _reveal = Math.Min(_glyphs.Count, _reveal + CharsPerTick);
                int to = (int)_reveal;
                for (int g = from; g < to; g++)
                {
                    char c = _glyphs[g].Ch[0];
                    if (char.IsLetterOrDigit(c) && ++_sinceTick >= TickEveryLetters)
                    {
                        _sinceTick = 0;
                        SoundEngine.PlaySound(_tick);
                    }
                    bool last = g == _glyphs.Count - 1;
                    if (!last && (c == ',' || c == ';' || c == ':' || c == '—'))
                    {
                        _reveal = g + 1;
                        _pause = CommaPause;
                        break;
                    }
                }
                StampBorn();
            }

            // моргание
            if (_blink > 0)
                _blink--;
            else if (--_nextBlink <= 0)
            {
                _blink = 6;
                _nextBlink = Main.rand.Next(150, 330);
            }

            // часы: стоят, в кровавую луну идут
            if (Main.bloodMoon)
            {
                if (++_clockTimer >= BloodClockStepTicks)
                {
                    _clockTimer = 0;
                    _clockStep = (_clockStep + 1) % 12;
                }
            }
            else
            {
                _clockStep = StandingClockHour;
                _clockTimer = 0;
            }

            _beamTimer = (_beamTimer + 1) % BeamPeriod;
        }

        // ---------- отрисовка ----------

        private static void Draw(SpriteBatch sb)
        {
            Player player = Main.LocalPlayer;
            NPC npc = Main.npc[player.talkNPC];
            bool opening = player.talkNPC != _npc || !_active;
            if (opening)
                _menu = false;
            _npc = player.talkNPC;
            _lastDraw = Main.GameUpdateCount;
            if (_source != Main.npcChatText)
                Restart(Main.npcChatText, opening && _open == 0);

            DynamicSpriteFont font = FontAssets.MouseText.Value;
            string shop = "", ask = "";
            NPCLoader.SetChatButtons(ref shop, ref ask);
            string close = Lang.inter[52].Value;
            LayoutButtons(font, shop, ask, close);

            int textBlock = Math.Max(3, _lines) * LineHeight;
            float target = Math.Max(MinHeight, TextTop + textBlock + DividerGap * 2 + ButtonRow * _buttonRows + BottomClear);
            _height = _height <= 0f ? target : MathHelper.Lerp(_height, target, 0.35f);
            if (Math.Abs(_height - target) < 1f)
                _height = target;

            float open = 1f - MathF.Pow(1f - Math.Min(1f, _open / (float)OpenTicks), 3f);
            int left = Main.screenWidth / 2 - PanelWidth / 2;
            int top = PanelTop + (int)Math.Round((1f - open) * 14f / 2f) * 2;
            int height = (int)Math.Round(_height / 2f) * 2;
            var panel = new Rectangle(left, top, PanelWidth, height);
            float a = open;
            var mouse = new Point(Main.mouseX, Main.mouseY);
            bool mouseOver = panel.Contains(mouse) && !PlayerInput.IgnoreMouseInterface;
            if (mouseOver)
                player.mouseInterface = true;

            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullCounterClockwise, null, Main.UIScaleMatrix);

            DrawFill(sb, panel, a);
            DrawBeam(sb, panel, a);
            DrawMotes(sb, panel, a);
            DrawFrame(sb, panel, Color.White * a);

            // иллюминатор с портретом; за ней — её море и небо (KeeperDialogue.Scene.cs)
            var port = new Vector2(left + PortholeX, top + PortholeY);
            DrawScene(sb, port, a);
            Texture2D npcTex = TextureAssets.Npc[npc.type].Value;
            int frameH = npcTex.Height / Main.npcFrameCount[npc.type];
            int frame = _blink > 0 ? 20 : (Typing && _pause == 0 && _time / MouthTicks % 2 == 0 ? 19 : 0);
            DrawPortrait(sb, npcTex, new Rectangle(PortraitSrcX, frame * frameH + PortraitSrcY, PortraitSrc, PortraitSrc), port, Color.White * a);
            sb.Draw(_sheet.Value, port, PortholeGlass, Color.White * a);
            sb.Draw(_sheet.Value, port, Porthole, Color.White * a);
            float ang = _clockStep * MathHelper.TwoPi / 12f;
            float center = PortholeSize / 2f;
            const float BeadRadius = 45f;   // по тёмному жёлобу кольца
            var bead = port + new Vector2(center + MathF.Sin(ang) * BeadRadius - ClockBead.Width / 2f, center - MathF.Cos(ang) * BeadRadius - ClockBead.Height / 2f);
            sb.Draw(_sheet.Value, Snap(bead), ClockBead, Color.White * a);

            // табличка с именем
            string name = npc.GivenOrTypeName;
            float nameW = font.MeasureString(name).X * 0.85f;
            int plateW = (int)nameW + PlateTextPad * 2;
            plateW += plateW % 2;
            var plate = new Rectangle(left + PlateX, top - 12, plateW, Nameplate.Height);
            ThreeSlice(sb, Nameplate, plate, PlateCap, Color.White * a);
            sb.DrawString(font, name, Snap(new Vector2(plate.X + PlateTextPad, plate.Y + 3)), PlateText * a, 0f, Vector2.Zero, 0.85f, SpriteEffects.None, 0f);

            // блеск по латуни при открытии и вспышки камней (KeeperDialogue.Fx.cs)
            DrawShine(sb, panel, port, plate, a);
            DrawGlint(sb, panel, port, a);

            // текст: устоявшаяся часть куска — одной строкой, проявляющиеся буквы — поштучно
            var origin = new Vector2(left + TextLeft, top + TextTop);
            for (int r = 0; r < _runs.Count; r++)
            {
                Run run = _runs[r];
                if (Age(run.Start) < 0f)
                    break;
                Color col = run.Accent ? AccentColor : TextColor;
                float wave = run.Accent ? MathF.Sin(_time * 0.09f + r * 1.3f) * 1.5f : 0f;
                int settled = run.Start;
                while (settled < run.End && Age(settled) >= CharFadeTicks)
                    settled++;
                Vector2 runPos = origin + _glyphs[run.Start].Pos;
                if (settled > run.Start)
                {
                    Vector2 pos = Snap(runPos + new Vector2(0f, wave));
                    Terraria.Utils.DrawBorderStringFourWay(sb, font, run.Text.Substring(0, settled - run.Start), pos.X, pos.Y,
                        col * a, Border * a, Vector2.Zero, 1f);
                }
                for (int i = settled; i < run.End; i++)
                {
                    float age = Age(i);
                    if (age < 0f)
                        break;
                    float t = Math.Min(1f, age / CharFadeTicks);
                    Vector2 pos = Snap(origin + _glyphs[i].Pos + new Vector2(0f, wave + (1f - t) * CharRise));
                    Terraria.Utils.DrawBorderStringFourWay(sb, font, _glyphs[i].Ch, pos.X, pos.Y, col * (t * a), Border * (t * a), Vector2.Zero, 1f);
                }
            }
            // текст кончился — мигает ромбик в конце
            if (!Typing && _glyphs.Count > 0 && _time / 30 % 2 == 0)
            {
                Glyph last = _glyphs[^1];
                Vector2 end = origin + last.Pos + new Vector2(font.MeasureString(last.Ch).X + 6f, 8f);
                sb.Draw(_sheet.Value, Snap(end), Diamond, Color.White * a);
            }

            // разделитель
            int divY = top + height - BottomClear - ButtonRow * _buttonRows - DividerGap;
            int divL = left + TextLeft, divR = left + PanelWidth - TextRight - 6;
            sb.Draw(TextureAssets.MagicPixel.Value, new Rectangle(divL, divY, divR - divL, 2), DividerColor * a);
            sb.Draw(TextureAssets.MagicPixel.Value, new Rectangle(divL, divY - 2, divR - divL, 2), DividerLight * (0.25f * a));
            sb.Draw(_sheet.Value, Snap(new Vector2((divL + divR) / 2f - Diamond.Width / 2f, divY + 1 - Diamond.Height / 2f)), Diamond, Color.White * a);

            // кнопки
            int hovered = -1;
            bool clicked = false;
            foreach (Button b in _buttons)
            {
                Vector2 size = font.MeasureString(b.Text);
                int x = divL + b.X;
                int rowY = divY + DividerGap + b.Row * ButtonRow;
                var hit = new Rectangle(x - 18, rowY - 2, (int)size.X + 26, ButtonRow);
                bool hover = mouseOver && hit.Contains(mouse) && _open >= OpenTicks && !clicked;
                if (hover)
                    hovered = b.Id;
                Color col = hover ? HoverColor : b.Fresh ? AccentColor : TextColor * 0.85f;
                DrawButtonDecor(sb, b, x, rowY, size, hover, a);
                if (hover)
                    sb.Draw(_sheet.Value, Snap(new Vector2(x - 16, rowY + size.Y / 2f - Diamond.Height / 2f - 2f)), Diamond, Color.White * a);
                Vector2 pos = Snap(new Vector2(x + (hover ? 2 : 0), rowY));
                Terraria.Utils.DrawBorderStringFourWay(sb, font, b.Text, pos.X, pos.Y, col * a, Border * a, Vector2.Zero, 1f);
                if (hover && Main.mouseLeft && Main.mouseLeftRelease)
                {
                    Main.mouseLeftRelease = false;
                    player.releaseUseItem = false;
                    clicked = true;
                    Press(b.Id);
                }
            }
            if (hovered != _hover)
            {
                if (hovered >= 0)
                    SoundEngine.PlaySound(SoundID.MenuTick);
                _hover = hovered;
            }

            // клик по окну во время печати — показать всё сразу
            if (!clicked && mouseOver && hovered < 0 && Typing && Main.mouseLeft && Main.mouseLeftRelease)
            {
                Main.mouseLeftRelease = false;
                player.releaseUseItem = false;
                _reveal = _glyphs.Count;
                _pause = 0;
                StampBorn();
            }

            sb.End();
            sb.Begin(SpriteSortMode.Deferred, null, null, null, null, null, Main.UIScaleMatrix);
        }

        // Портрет в стекле: кадр NPC вдвое крупнее, отражён (смотрит на текст) и обрезан по кругу
        // стекла построчно, так что углы иллюминатора могут быть прозрачными и окно честно тает
        private const int PortraitSrcX = 0, PortraitSrcY = 2, PortraitSrc = 40;
        private const int PortraitOffset = (PortholeSize - PortraitSrc * 2) / 2;
        private const float GlassRadius = 42f;

        private static void DrawPortrait(SpriteBatch sb, Texture2D tex, Rectangle src, Vector2 port, Color col)
        {
            float c = PortholeSize / 2f;
            for (int row = 0; row < src.Height; row++)
            {
                float dy = PortraitOffset + row * 2 + 1 - c;
                if (Math.Abs(dy) >= GlassRadius)
                    continue;
                float half = MathF.Sqrt(GlassRadius * GlassRadius - dy * dy);
                // столбцы портрета (в пикселях окна от его левого края), попавшие в хорду
                int d0 = Math.Max(0, (int)MathF.Floor((c - half - PortraitOffset) / 2f));
                int d1 = Math.Min(src.Width, (int)MathF.Ceiling((c + half - PortraitOffset) / 2f));
                if (d1 <= d0)
                    continue;
                // портрет отражён: левый столбец на экране — правый в кадре
                var slice = new Rectangle(src.X + src.Width - d1, src.Y + row, d1 - d0, 1);
                sb.Draw(tex, port + new Vector2(PortraitOffset + d0 * 2, PortraitOffset + row * 2), slice, col, 0f, Vector2.Zero, 2f,
                    SpriteEffects.FlipHorizontally, 0f);
            }
        }

        // Кнопки в строки: слева направо с переносом, «Закрыть» / «Назад» — у правого края последней строки
        private static void LayoutButtons(DynamicSpriteFont font, string shop, string ask, string close)
        {
            _buttons.Clear();
            string right;
            int rightId;
            if (_menu)
            {
                LighthouseKeeper.Topic[] topics = LighthouseKeeper.Topics;
                for (int i = 0; i < topics.Length; i++)
                    if (topics[i].Available)
                        _buttons.Add(new Button { Text = topics[i].Label, Id = IdTopic + i, Fresh = topics[i].Fresh });
                right = Language.GetTextValue("Mods.SoA.NPCs.LighthouseKeeper.Ask.Back");
                rightId = IdBack;
            }
            else
            {
                if (!string.IsNullOrEmpty(shop))
                    _buttons.Add(new Button { Text = shop, Id = IdShop });
                if (!string.IsNullOrEmpty(ask))
                    _buttons.Add(new Button { Text = ask, Id = IdAsk, Fresh = LighthouseKeeper.AnyFresh() });
                right = close;
                rightId = IdClose;
            }

            int width = PanelWidth - TextRight - 6 - TextLeft;
            int row = 0, x = ButtonPad;
            for (int i = 0; i < _buttons.Count; i++)
            {
                int w = (int)font.MeasureString(_buttons[i].Text).X;
                if (x > ButtonPad && x + w > width - 4)
                {
                    row++;
                    x = ButtonPad;
                }
                Button b = _buttons[i];
                b.Row = row;
                b.X = x;
                _buttons[i] = b;
                x += w + ButtonGap;
            }
            int rw = (int)font.MeasureString(right).X;
            int rx = width - rw - 4;
            if (x - ButtonGap + 24 > rx)
                row++;
            _buttons.Add(new Button { Text = right, Id = rightId, Row = row, X = rx });
            _buttonRows = row + 1;
        }

        private static void Press(int id)
        {
            switch (id)
            {
                case IdClose:
                    Main.CloseNPCChatOrSign();
                    return;
                case IdAsk:
                    _menu = true;
                    Main.npcChatText = LighthouseKeeper.AskPrompt();
                    return;
                case IdBack:
                    _menu = false;
                    return;
                case >= IdTopic:
                    Main.npcChatText = LighthouseKeeper.Tell(LighthouseKeeper.Topics[id - IdTopic]);
                    _source = null;   // тот же ответ ещё раз — всё равно напечатать заново
                    return;
            }
            if (NPCLoader.PreChatButtonClicked(true))
                NPCLoader.OnChatButtonClicked(true);
        }

        // Луч маяка проходит по окну слева направо, в кровавую луну — красный
        private static void DrawBeam(SpriteBatch sb, Rectangle panel, float a)
        {
            if (_beamTimer >= BeamTicks)
                return;
            float t = _beamTimer / (float)BeamTicks;
            float fade = MathF.Sin(t * MathF.PI);
            var inner = new Rectangle(panel.X + Inset, panel.Y + Inset, panel.Width - Inset * 2, panel.Height - Inset * 2);
            Texture2D tex = _sheet.Value;
            int bw = BeamBand.Width;
            int cx = (int)Math.Round((inner.X - bw / 2f + t * (inner.Width + bw)) / 2f) * 2;
            int x0 = Math.Max(inner.X, cx - bw / 2), x1 = Math.Min(inner.Right, cx + bw / 2);
            if (x1 <= x0)
                return;
            var src = new Rectangle(BeamBand.X + x0 - (cx - bw / 2), BeamBand.Y, x1 - x0, BeamBand.Height);
            Color col = Main.bloodMoon ? new Color(255, 70, 60) : new Color(255, 236, 190);
            float strength = Main.bloodMoon ? 0.14f : 0.09f;

            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.Additive, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullCounterClockwise, null, Main.UIScaleMatrix);
            sb.Draw(tex, new Rectangle(x0, inner.Y, x1 - x0, inner.Height), src, col * (strength * fade * a));
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullCounterClockwise, null, Main.UIScaleMatrix);
        }

        private static Vector2 Snap(Vector2 v) => new(MathF.Round(v.X / 2f) * 2f, MathF.Round(v.Y / 2f) * 2f);

        // Рамка: 9 частей с разными углами (средние полоски по 2 пикселя тянутся), центр пустой,
        // поверх — звезда, ромб и боковые заклёпки по центрам сторон
        // clip — нарисовать только эту полосу (блеск при открытии, KeeperDialogue.Fx.cs)
        private static void DrawFrame(SpriteBatch sb, Rectangle r, Color col, Rectangle? clip = null)
        {
            Texture2D tex = _sheet.Value;
            Rectangle s = FrameSlices;
            int tw = s.Width, th = s.Height, mid = 2;
            int[] sx = { 0, SliceW, tw - SliceW }, sw = { SliceW, mid, SliceW };
            int[] sy = { 0, SliceTop, th - SliceBottom }, sh = { SliceTop, mid, SliceBottom };
            int[] dx = { r.X, r.X + SliceW, r.Right - SliceW }, dw = { SliceW, r.Width - 2 * SliceW, SliceW };
            int[] dy = { r.Y, r.Y + SliceTop, r.Bottom - SliceBottom }, dh = { SliceTop, r.Height - SliceTop - SliceBottom, SliceBottom };
            for (int j = 0; j < 3; j++)
                for (int i = 0; i < 3; i++)
                    if (i != 1 || j != 1)
                        Blit(sb, tex, new Rectangle(dx[i], dy[j], dw[i], dh[j]), new Rectangle(s.X + sx[i], s.Y + sy[j], sw[i], sh[j]), col, clip);

            int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            cx -= cx % 2; cy -= cy % 2;
            Blit(sb, tex, new Rectangle(r.X, cy + RivetY, FrameRivet.Width, FrameRivet.Height), FrameRivet, col, clip);
            Blit(sb, tex, new Rectangle(r.Right - FrameRivet.Width, cy + RivetY, FrameRivet.Width, FrameRivet.Height), FrameRivet, col, clip,
                SpriteEffects.FlipHorizontally);
            Blit(sb, tex, new Rectangle(cx + TopOrnX, r.Y + TopOrnY, FrameTop.Width, FrameTop.Height), FrameTop, col, clip);
            Blit(sb, tex, new Rectangle(cx + BottomOrnX, r.Bottom + BottomOrnY, FrameBottom.Width, FrameBottom.Height), FrameBottom, col, clip);
        }

        private static void ThreeSlice(SpriteBatch sb, Rectangle s, Rectangle r, int c, Color col)
        {
            Texture2D tex = _sheet.Value;
            int tw = s.Width, th = s.Height;
            sb.Draw(tex, new Rectangle(r.X, r.Y, c, th), new Rectangle(s.X, s.Y, c, th), col);
            sb.Draw(tex, new Rectangle(r.X + c, r.Y, r.Width - 2 * c, th), new Rectangle(s.X + c, s.Y, tw - 2 * c, th), col);
            sb.Draw(tex, new Rectangle(r.Right - c, r.Y, c, th), new Rectangle(s.X + tw - c, s.Y, c, th), col);
        }
    }
}
