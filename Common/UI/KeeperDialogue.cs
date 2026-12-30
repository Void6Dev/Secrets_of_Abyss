using System;
using System.Collections.Generic;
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
using SoADev.Common.Config;
using SoADev.Content.NPCs.Town;

namespace SoADev.Common.UI
{
    // Своё окно разговора со Смотрительницей маяка вместо ванильного. Приёмы — из диалогов
    // Calamity Fables и The Stars Above (код не брался). Части класса:
    //   - KeeperDialogue.cs — раскладка, рамка, кнопки, такт;
    //   - .Text.cs     — разметка реплик, печать по буквам, паузы;
    //   - .Portrait.cs — она сама в иллюминаторе: лицо, рот, часы на шляпе;
    //   - .Scene.cs    — её море и небо за ней, как сейчас в игре, с лучом маяка;
    //   - .Fx.cs       — поле, волны по низу, блеск по латуни, камни, плашки кнопок.
    //
    // «Расспросить» открывает темы (LighthouseKeeper.Topics) плашками в два столбца: значок, название
    // и ромбики — сколько кусков она уже рассказала и сколько ещё может. О чём говорим, видно на
    // табличке справа от звезды. Когда есть продолжение, в конце текста сиреневая стрелка: клик по
    // окну — рассказывает дальше. Esc в темах — назад, а не вон из разговора (EscReader).
    //
    // Закрытое окно тает ещё несколько тиков (DrawLeaving) — уже без кнопок.
    // Текст — Main.npcChatText, «Купить» идёт через NPCLoader, как у ванили.
    // С геймпадом и при выключенной настройке остаётся ванильное окно (разметка убирается).
    // Арт: Docs/art_refs/lighthouse_keeper/make_dialogue_ui.py и make_bust.py, звук: make_tick.py
    public partial class KeeperDialogue : ModSystem
    {
        // ---------- раскладка, пиксели интерфейса ----------
        private const int PanelWidth = 700;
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
        private const int PortholeSize = 160;
        private const int PortholeX = 26;                    // по высоте иллюминатор стоит посередине окна
        private const int TextLeft = PortholeX + PortholeSize + 20;
        private const int TextTop = 36;
        private const int TextRight = 40;                    // справа угловая накладка
        private const int TextWidth = PanelWidth - TextLeft - TextRight;
        private const int MinTextLines = 3;
        private const int BottomClear = 30;                  // нижняя планка и ромб
        private const int MinHeight = 216;
        private const int LineHeight = 28;
        private const int DividerGap = 12;
        private const int PlateX = 60;
        private const int PlateCap = 10;
        private const int PlateTextPad = 16;
        private const int PlateRise = 12;                    // табличка выше верха рамки
        private const float PlateTextScale = 0.85f;
        private const int TabRight = 62;                     // табличка темы от правого края

        // ---------- кнопки ----------
        private const int IdShop = 0, IdAsk = 1, IdClose = 2, IdBack = 3, IdTopic = 100;
        private const int PlaqueHeight = 32, PlaqueGap = 6;
        private const int MainColumns = 3, TopicColumns = 2;
        private const int IconSize = 24;
        private const int IconBack = 3, IconTopics = 4;      // порядок значков в листе — ICONS в make_dialogue_ui.py
        private const int PipStep = 12;

        // ---------- время, тики ----------
        private const int OpenTicks = 12;
        private const int LeaveTicks = 9;
        private const int TabTicks = 8;
        private const int BeamPeriod = 480;
        private const int BeamTicks = 80;

        private static readonly Color TextColor = new(232, 222, 186);
        private static readonly Color AccentColor = new(201, 158, 255);
        private static readonly Color HoverColor = new(255, 226, 150);
        private static readonly Color Border = new(8, 8, 20);
        private static readonly Color PlateText = new(40, 28, 18);
        private static readonly Color DividerColor = new(150, 108, 44);
        private static readonly Color DividerLight = new(236, 198, 110);

        // Все куски окна, кроме бюста, — в одном листе. Раскладка общая со скриптом
        // Docs/art_refs/lighthouse_keeper/make_dialogue_ui.py (LAYOUT), менять вместе
        private static Asset<Texture2D> _sheet;
        private static readonly Rectangle Porthole = new(0, 0, 160, 160);
        private static readonly Rectangle PortholeGlass = new(162, 0, 160, 160);
        private static readonly Rectangle FrameSlices = new(0, 162, 114, 84);
        private static readonly Rectangle FrameTop = new(116, 162, 132, 52);
        private static readonly Rectangle FrameBottom = new(250, 162, 92, 28);
        private static readonly Rectangle FrameRivet = new(344, 162, 22, 28);   // левая; правая — она же зеркально
        private static readonly Rectangle Nameplate = new(250, 192, 32, 24);
        private static readonly Rectangle Tab = new(250, 218, 32, 24);
        private static readonly Rectangle Diamond = new(284, 192, 10, 10);
        private static readonly Rectangle More = new(284, 204, 10, 12);
        private static readonly Rectangle PipHeard = new(296, 204, 10, 10);
        private static readonly Rectangle PipFresh = new(308, 204, 10, 10);
        private static readonly Rectangle ClockBead = new(296, 192, 6, 6);
        private static readonly Rectangle BeamBand = new(304, 192, 48, 2);
        private static readonly Point Icons = new(0, 250);
        private static SoundStyle _tick;

        private struct Button
        {
            public string Text;
            public int Id, Icon;
            public int Heard, Total;    // ромбики темы
            public bool Fresh;
            public Rectangle Hit;
        }

        private static readonly List<Button> _buttons = new();
        private static int _rows = 1;
        private static bool _menu;          // открыт выбор темы
        private static int _topic = -1;     // о чём она сейчас рассказывает
        private static int _tab;            // табличка темы выезжает, 0..TabTicks
        private static int _tabTopic;       // чья табличка: при «Назад» она ещё уезжает

        private static string _name = "";
        private static int _open;
        private static int _leave;
        private static int _npc = -1;
        private static uint _lastDraw;
        private static bool _active;
        private static int _time;
        private static float _height;
        private static int _hover = -1;
        private static int _beamTimer;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _sheet = ModContent.Request<Texture2D>("SoADev/Assets/Textures/UI/KeeperDialogSheet");
            _bust = ModContent.Request<Texture2D>("SoADev/Assets/Textures/UI/KeeperDialogBust");
            _tick = new SoundStyle("SoADev/Assets/Sounds/Keeper/Tick", 1, 3)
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
            _runs.Clear();
            _buttons.Clear();
        }

        // ---------- когда окно наше ----------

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
            if (IsKeeperChat())
                Main.npcChatText = StripMarkup(Main.npcChatText);
            orig(self);
        }

        // Уходящее окно рисуем сами: ваниль после конца разговора сюда уже не заходит
        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (_leave <= 0)
                return;
            int index = layers.FindIndex(layer => layer.Name == "Vanilla: NPC / Sign Dialog");
            if (index < 0)
                return;
            layers.Insert(index, new LegacyGameInterfaceLayer("SoADev: Keeper's Farewell", () =>
            {
                DrawLeaving(Main.spriteBatch);
                return true;
            }, InterfaceScaleType.UI));
        }

        // ---------- такт ----------

        public override void UpdateUI(GameTime gameTime)
        {
            if (Main.dedServ)
                return;

            // Запас на рывок: при Frame Skip On несколько тиков подряд идут без отрисовки. Конец разговора ловит TakeOver
            bool shown = !Main.gameMenu && Main.GameUpdateCount - _lastDraw <= 30 && TakeOver();
            if (!shown)
            {
                if (_active)
                {
                    _active = false;
                    _npc = -1;   // заговорят снова до следующей отрисовки — Draw всё равно начнёт заново
                    _leave = Main.gameMenu ? 0 : LeaveTicks;
                    _open = 0;
                    _hover = -1;
                    _menu = false;
                }
                else if (_leave > 0 && --_leave == 0)
                {
                    _source = null;
                    _height = 0f;
                    _topic = -1;
                    _tab = 0;
                    ResetFx();
                }
                return;
            }

            _active = true;
            _leave = 0;
            _time++;
            if (_open < OpenTicks)
                _open++;
            _tab = Math.Clamp(_tab + (_topic >= 0 ? 1 : -1), 0, TabTicks);
            UpdateTyping();
            UpdatePortrait();
            UpdateScene();
            UpdateWaves();
            UpdateFx();
            _beamTimer = (_beamTimer + 1) % BeamPeriod;
        }

        // Тема, о которой она говорит, не кончилась
        private static bool HasMore => _topic >= 0 && LighthouseKeeper.Topics[_topic].Fresh;

        // ---------- отрисовка ----------

        private static void Draw(SpriteBatch sb)
        {
            Player player = Main.LocalPlayer;
            bool opening = player.talkNPC != _npc || !_active;
            if (opening)
            {
                _menu = false;
                _topic = -1;
                _tab = 0;
                _leave = 0;
            }
            _npc = player.talkNPC;
            _name = Main.npc[_npc].GivenOrTypeName;
            _lastDraw = Main.GameUpdateCount;
            if (_source != Main.npcChatText)
                Restart(Main.npcChatText, opening && _open == 0);

            CollectButtons();
            float target = Math.Max(MinHeight, TextTop + Math.Max(_menu ? 2 : MinTextLines, _lines) * LineHeight
                + DividerGap * 2 + _rows * (PlaqueHeight + PlaqueGap) - PlaqueGap + BottomClear);
            _height = _height <= 0f || opening ? target : MathHelper.Lerp(_height, target, 0.35f);
            if (Math.Abs(_height - target) < 1f)
                _height = target;

            float open = 1f - MathF.Pow(1f - Math.Min(1f, _open / (float)OpenTicks), 3f);
            Rectangle panel = PanelAt((1f - open) * 14f);
            LayoutButtons(panel);

            var mouse = new Point(Main.mouseX, Main.mouseY);
            bool mouseOver = panel.Contains(mouse) && !PlayerInput.IgnoreMouseInterface;
            if (mouseOver)
                player.mouseInterface = true;
            int hovered = -1;
            if (mouseOver && _open >= OpenTicks)
                foreach (Button b in _buttons)
                    if (b.Hit.Contains(mouse))
                        hovered = b.Id;
            if (hovered != _hover)
            {
                if (hovered >= 0)
                    SoundEngine.PlaySound(SoundID.MenuTick);
                _hover = hovered;
            }

            Render(sb, panel, open);

            if (!mouseOver || !Main.mouseLeft || !Main.mouseLeftRelease)
                return;
            Main.mouseLeftRelease = false;
            player.releaseUseItem = false;
            if (hovered >= 0)
                Press(hovered);
            else if (Typing)
                RevealAll();
            else if (HasMore)
                Press(IdTopic + _topic);
        }

        private static void DrawLeaving(SpriteBatch sb)
        {
            Player player = Main.LocalPlayer;
            bool talkingAgain = (player.talkNPC >= 0 || player.sign > -1) && !string.IsNullOrEmpty(Main.npcChatText);
            if (_leave <= 0 || _active || _height <= 0f || talkingAgain)
                return;
            float left = _leave / (float)LeaveTicks;
            Render(sb, PanelAt(-(1f - left) * 8f), left * left);
        }

        private static Rectangle PanelAt(float shift) => new(
            Main.screenWidth / 2 - PanelWidth / 2, PanelTop + (int)MathF.Round(shift / 2f) * 2, PanelWidth, (int)MathF.Round(_height / 2f) * 2);

        private static void Render(SpriteBatch sb, Rectangle panel, float a)
        {
            DynamicSpriteFont font = FontAssets.MouseText.Value;
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullCounterClockwise, null, Main.UIScaleMatrix);

            DrawFill(sb, panel, a);
            DrawWaves(sb, panel, a);
            DrawFillShade(sb, panel, a);
            DrawBeam(sb, panel, a);
            DrawMotes(sb, panel, a);
            DrawFrame(sb, panel, Color.White * a);

            var port = Snap(new Vector2(panel.X + PortholeX, panel.Y + (panel.Height - PortholeSize) / 2f));
            DrawScene(sb, port, a);
            DrawPortrait(sb, port, a);

            DrawTopicTab(sb, font, panel, a);
            int plateW = ((int)(font.MeasureString(_name).X * PlateTextScale) + PlateTextPad * 2 + 1) / 2 * 2;
            var plate = new Rectangle(panel.X + PlateX, panel.Y - PlateRise, plateW, Nameplate.Height);
            ThreeSlice(sb, Nameplate, plate, PlateCap, Color.White * a);
            sb.DrawString(font, _name, Snap(new Vector2(plate.X + PlateTextPad, plate.Y + 3)), PlateText * a, 0f, Vector2.Zero, PlateTextScale, SpriteEffects.None, 0f);

            // блеск по латуни при открытии и вспышки камней (KeeperDialogue.Fx.cs)
            DrawShine(sb, panel, port, plate, a);
            DrawGlint(sb, panel, port, a);

            DrawSpeech(sb, font, new Vector2(panel.X + TextLeft, panel.Y + TextTop), a);

            int divY = DividerY(panel), divL = panel.X + TextLeft, divR = panel.Right - TextRight;
            sb.Draw(TextureAssets.MagicPixel.Value, new Rectangle(divL, divY, divR - divL, 2), DividerColor * a);
            sb.Draw(TextureAssets.MagicPixel.Value, new Rectangle(divL, divY - 2, divR - divL, 2), DividerLight * (0.25f * a));
            sb.Draw(_sheet.Value, Snap(new Vector2((divL + divR) / 2f - Diamond.Width / 2f, divY + 1 - Diamond.Height / 2f)), Diamond, Color.White * a);

            foreach (Button b in _buttons)
                DrawButton(sb, font, b, a);

            sb.End();
            sb.Begin(SpriteSortMode.Deferred, null, null, null, null, null, Main.UIScaleMatrix);
        }

        // Табличка темы: выезжает из-за рамки, когда она начала рассказывать
        private static void DrawTopicTab(SpriteBatch sb, DynamicSpriteFont font, Rectangle panel, float a)
        {
            if (_tab <= 0)
                return;
            LighthouseKeeper.Topic topic = LighthouseKeeper.Topics[_tabTopic];
            string label = topic.Label;
            int textW = (int)(font.MeasureString(label).X * PlateTextScale);
            int pipsW = topic.Pieces > 0 ? topic.Pieces * PipStep + 6 : 0;
            int w = (textW + pipsW + PlateTextPad * 2 + 1) / 2 * 2;
            float t = _tab / (float)TabTicks;
            var r = new Rectangle(panel.Right - TabRight - w, panel.Y - PlateRise + (int)MathF.Round((1f - t) * 5f) * 2, w, Tab.Height);
            ThreeSlice(sb, Tab, r, PlateCap, Color.White * (a * t));
            sb.DrawString(font, label, Snap(new Vector2(r.X + PlateTextPad, r.Y + 3)), TextColor * (a * t), 0f, Vector2.Zero, PlateTextScale, SpriteEffects.None, 0f);
            DrawPips(sb, new Vector2(r.X + PlateTextPad + textW + 8, r.Y + 7), topic.Heard, topic.Pieces, a * t);
        }

        // ---------- кнопки ----------

        private static void CollectButtons()
        {
            _buttons.Clear();
            if (_menu)
            {
                LighthouseKeeper.Topic[] topics = LighthouseKeeper.Topics;
                for (int i = 0; i < topics.Length; i++)
                    if (topics[i].Available)
                        _buttons.Add(new Button
                        {
                            Text = topics[i].Label, Id = IdTopic + i, Icon = IconTopics + i,
                            Heard = topics[i].Heard, Total = topics[i].Pieces, Fresh = topics[i].Fresh
                        });
                _buttons.Add(new Button { Text = Language.GetTextValue("Mods.SoADev.NPCs.LighthouseKeeper.Ask.Back"), Id = IdBack, Icon = IconBack });
            }
            else
            {
                string shop = "", ask = "";
                NPCLoader.SetChatButtons(ref shop, ref ask);
                if (!string.IsNullOrEmpty(shop))
                    _buttons.Add(new Button { Text = shop, Id = IdShop, Icon = IdShop });
                if (!string.IsNullOrEmpty(ask))
                    _buttons.Add(new Button { Text = ask, Id = IdAsk, Icon = IdAsk, Fresh = LighthouseKeeper.AnyFresh() });
                _buttons.Add(new Button { Text = Lang.inter[52].Value, Id = IdClose, Icon = IdClose });
            }
            int columns = _menu ? TopicColumns : MainColumns;
            _rows = (_buttons.Count + columns - 1) / columns;
        }

        private static int DividerY(Rectangle panel) =>
            panel.Bottom - BottomClear - _rows * (PlaqueHeight + PlaqueGap) + PlaqueGap - DividerGap;

        // Плашки сеткой; последняя («Закрыть» / «Назад») всегда в правом нижнем углу
        private static void LayoutButtons(Rectangle panel)
        {
            int columns = _menu ? TopicColumns : MainColumns;
            int width = (TextWidth - PlaqueGap * (columns - 1)) / columns / 2 * 2;
            int top = DividerY(panel) + DividerGap;
            for (int i = 0; i < _buttons.Count; i++)
            {
                bool last = i == _buttons.Count - 1;
                int column = last ? columns - 1 : i % columns, row = last ? _rows - 1 : i / columns;
                Button b = _buttons[i];
                b.Hit = new Rectangle(panel.X + TextLeft + column * (TextWidth - width) / (columns - 1) / 2 * 2, top + row * (PlaqueHeight + PlaqueGap), width, PlaqueHeight);
                _buttons[i] = b;
            }
        }

        private static void DrawButton(SpriteBatch sb, DynamicSpriteFont font, Button b, float a)
        {
            float k = HoverOf(b.Id);
            bool current = _menu && b.Id == IdTopic + _topic;
            DrawPlaque(sb, b.Hit, current ? DividerColor : b.Fresh ? PlaqueFresh : PlaqueEdge, k, a);

            int nudge = k > 0.5f ? 2 : 0;
            var icon = new Rectangle(Icons.X + b.Icon * IconSize, Icons.Y, IconSize, IconSize);
            sb.Draw(_sheet.Value, new Vector2(b.Hit.X + 8 + nudge, b.Hit.Y + (b.Hit.Height - IconSize) / 2), icon, Color.White * a);

            int pips = b.Total * PipStep;
            float room = b.Hit.Width - 8 - IconSize - 6 - 8 - (pips > 0 ? pips + 4 : 0);
            Vector2 size = font.MeasureString(b.Text);
            float scale = Math.Min(1f, room / size.X);
            Color color = Color.Lerp(b.Fresh ? AccentColor : TextColor, HoverColor, k);
            var at = Snap(new Vector2(b.Hit.X + 8 + IconSize + 6 + nudge, b.Hit.Y + b.Hit.Height / 2f - size.Y * scale / 2f + 4f));
            Terraria.Utils.DrawBorderStringFourWay(sb, font, b.Text, at.X, at.Y, color * a, Border * a, Vector2.Zero, scale);
            if (pips > 0)
                DrawPips(sb, new Vector2(b.Hit.Right - 8 - pips, b.Hit.Y + b.Hit.Height / 2 - 5), b.Heard, b.Total, a);
        }

        private static void Press(int id)
        {
            switch (id)
            {
                case IdClose:
                    Main.CloseNPCChatOrSign();
                    return;
                case IdAsk:
                    SoundEngine.PlaySound(SoundID.MenuTick);
                    _menu = true;
                    Say(LighthouseKeeper.AskPrompt());
                    return;
                case IdBack:
                    SoundEngine.PlaySound(SoundID.MenuTick);
                    _menu = false;
                    _topic = -1;
                    return;
                case >= IdTopic:
                    SoundEngine.PlaySound(SoundID.MenuTick);
                    _topic = id - IdTopic;
                    _tabTopic = _topic;
                    _tab = 0;
                    Say(LighthouseKeeper.Tell(LighthouseKeeper.Topics[_topic]));
                    return;
            }
            if (NPCLoader.PreChatButtonClicked(true))
                NPCLoader.OnChatButtonClicked(true);
        }

        private static void Say(string text)
        {
            Main.npcChatText = text;
            _source = null;   // тот же ответ ещё раз — всё равно напечатать заново
        }

        // Esc в выборе темы — на шаг назад; держат дальше — разговор не закрывается
        private class EscReader : ModPlayer
        {
            private bool _held;

            public override void SetControls()
            {
                if (Player.whoAmI != Main.myPlayer || !_held && !(_active && _menu))
                    return;
                _held = Player.controlInv;
                if (!Player.controlInv)
                    return;
                Player.controlInv = false;
                if (_menu)
                    Press(IdBack);
            }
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
