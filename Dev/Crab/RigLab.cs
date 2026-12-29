using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.Audio;
using Terraria.GameInput;
using Terraria.Graphics;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;
using SoADev.Common.Graphics.Animation;
using SoADev.Common.Systems;
using SoADev.Common.UI;
using SoADev.Content.NPCs.Bosses.KingCrab;

namespace SoADev.Dev
{
    // ЛАБОРАТОРИЯ РИГА КОРОЛЯ-КРАБА (F7; только одиночная игра и dev-сборка).
    // Окно поверх мира, ванильный интерфейс на это время спрятан, игрок стоит.
    //   слева  — все клипы: ЛКМ — поставить позой, ПКМ — сыграть один раз поверх (реакции);
    //   снизу  — пауза, шаг по тику, скорость, повтор и таймлайн (тянуть — перемотка,
    //            голубые черточки — ключи, золотые — события клипа);
    //   справа — камера, король (вызвать без кат-сцены, разворот, хитбоксы) и риг (ручки,
    //            отмена, сброс, запись чисел в King_crab.Rig.cs).
    // Камера своя: колесо — зум к курсору от 1x до 12x (ваниль — до 2x), перетаскивание —
    // панорама, F — вернуть кадр на короля. Квадраты — ручки рига, их тянут мышью.
    // Сторона короля (поза, стоп-кадр, перемотка) — Dev/Crab/King_crab.Lab.cs.
    public class RigLab : ModSystem
    {
        // --- Раскладка, координаты интерфейса ---
        private const int Margin = 16;
        private const int TopY = 76;
        private const int SideWidth = 230;
        private const int BarHeight = 118;
        private const int Pad = 10;
        private const int RowHeight = 22;
        private const int ButtonHeight = 26;
        private const int Gap = 6;

        // --- Камера ---
        private const float MinZoom = 1f;   // меньше — за краем экрана мир не дорисован
        private const float MaxZoom = 12f;
        private const float WheelZoomStep = 1.15f;
        private const float FrameZoom = 2.5f;

        // --- Ручки ---
        private const int HandleSize = 10;
        private const float HandlePickRadius = 12f;
        private const int UndoLimit = 100;
        private const int NudgeMergeTicks = 45; // нажатия стрелок подряд — одна запись отмены
        private const int MessageTicks = 360;

        private static readonly float[] Speeds = { 0.1f, 0.25f, 0.5f, 1f, 2f };

        private static readonly Color ArmColor = new(90, 220, 255);
        private static readonly Color JointColor = new(255, 160, 60);
        private static readonly Color LegColor = new(120, 255, 120);
        private static readonly Color KeyMarkColor = new(110, 170, 255);
        private static readonly Color EventMarkColor = new(255, 205, 90);
        private static readonly Color TrackFill = new(12, 14, 28, 240);

        private static readonly HashSet<string> HiddenVanillaLayers = new()
        {
            "Vanilla: Hotbar", "Vanilla: Resource Bars", "Vanilla: Map / Minimap", "Vanilla: Inventory",
            "Vanilla: Info Accessories Bar", "Vanilla: Builder Accessories Bar", "Vanilla: Radial Hotbars",
            "Vanilla: Entity Health Bars", "Vanilla: Invasion Progress Bars", "Vanilla: Settings Button",
            "Vanilla: Interact Item Icon", "Vanilla: Mouse Item / NPC Head", "Vanilla: Ruler", "Vanilla: Laser Ruler",
            "Vanilla: Smart Cursor Targets", "Vanilla: Tile Grid Option", "Vanilla: Emote Bubbles",
        };

        public static ModKeybind ToggleKeybind { get; private set; }

        public static bool IsOpen { get; private set; }
        public static bool Paused;
        public static float Speed = 1f;
        public static bool Repeat = true;
        public static int Facing;            // 0 — король смотрит на игрока, ±1 — зафиксирован
        public static bool ShowHandles = true;
        public static bool ShowHitboxes;

        // Камера: точка мира в центре экрана. Со слежением — смещение от короля
        private static float _zoom = FrameZoom;
        private static bool _follow = true;
        private static Vector2 _offset;
        private static Vector2 _focus;

        private enum Drag { None, Pan, Handle, Scrub }

        private static Drag _drag;
        private static bool _prevLeft, _prevRight, _prevMiddle;
        private static KeyboardState _prevKeys;
        private static Point _lastMouse;
        private static int _hover = -1;
        private static int _selected = -1;
        private static int _clipScroll;
        private static int _lockedHotbarSlot;
        private static int _suppressFrames;
        private static uint _lastNudgeTick;
        private static readonly List<King_crab.RigSnapshot> _undo = new();

        private static string _message;
        private static int _messageTimer;

        // Немедленный интерфейс: одна раскладка и для кликов (_sb == null), и для рисования
        private static SpriteBatch _sb;
        private static Point _mouse;
        private static bool _click, _rightClick;

        // ================= Открытие =================

        public override void Load()
        {
            ToggleKeybind = KeybindLoader.RegisterKeybind(Mod, "RigLab", Keys.F7);
        }

        public override void Unload() => ToggleKeybind = null;

        public override void OnWorldUnload()
        {
            IsOpen = false;
            _drag = Drag.None;
            _undo.Clear();
        }

        public static void Toggle()
        {
            if (IsOpen)
                Hide();
            else
                Show();
        }

        public static void Show()
        {
            if (Main.netMode != NetmodeID.SinglePlayer)
            {
                Main.NewText("Rig Lab: single player only.", Color.Orange);
                return;
            }
            if (IsOpen)
                return;

            IsOpen = true;
            Paused = false;
            _messageTimer = 0;
            _drag = Drag.None;
            _selected = -1;
            _lockedHotbarSlot = Main.LocalPlayer.selectedItem;
            King_crab.RigInitial ??= King_crab.TakeRigSnapshot();

            King_crab king = FindKing();
            if (king != null && king.LabClip == null)
                Say(king.DebugPose("idle"));
            if (king == null)
                Say("No King here: 'Summon here' on the right.");
            FrameKing(king, keepZoom: true);
            SoundEngine.PlaySound(SoundID.MenuOpen);
        }

        public static void Hide()
        {
            if (!IsOpen)
                return;
            IsOpen = false;
            _drag = Drag.None;
            _suppressFrames = 3;
            DevMouseCapture.Active = false;
            SoundEngine.PlaySound(SoundID.MenuClose);
        }

        internal static King_crab FindKing()
        {
            int index = NPC.FindFirstNPC(ModContent.NPCType<King_crab>());
            return index >= 0 ? Main.npc[index].ModNPC as King_crab : null;
        }

        private static void Say(string text)
        {
            _message = text;
            _messageTimer = MessageTicks;
        }

        // ================= Камера =================

        private static Vector2 ScreenHalf => new(Main.screenWidth / 2f, Main.screenHeight / 2f);
        private static float ViewZoom => Main.GameViewMatrix.Zoom.X;

        private static Vector2 WorldToUi(Vector2 world)
            => ((world - Main.screenPosition - ScreenHalf) * ViewZoom + ScreenHalf) / Main.UIScale;

        private static Vector2 UiToWorld(Vector2 ui)
            => (ui * Main.UIScale - ScreenHalf) / ViewZoom + ScreenHalf + Main.screenPosition;

        private static Vector2 Focus(King_crab king)
            => _follow && king != null ? king.NPC.Center + _offset : _focus;

        private static void Pan(Vector2 worldDelta)
        {
            if (_follow && FindKing() != null)
                _offset += worldDelta;
            else
                _focus += worldDelta;
        }

        private static void FrameKing(King_crab king, bool keepZoom = false)
        {
            if (king != null)
            {
                _follow = true;
                _offset = king.LabBodyCenter - king.NPC.Center;
            }
            else
            {
                _focus = Main.LocalPlayer.Center;
            }
            if (!keepZoom)
                _zoom = FrameZoom;
        }

        // Точка мира под курсором остаётся под курсором
        private static void ZoomAt(Point uiPoint, float factor)
        {
            float target = MathHelper.Clamp(_zoom * factor, MinZoom, MaxZoom);
            if (target == _zoom)
                return;
            Vector2 ui = uiPoint.ToVector2();
            Vector2 world = UiToWorld(ui);
            Vector2 newFocus = world - (ui * Main.UIScale - ScreenHalf) / target;
            Pan(newFocus - (Main.screenPosition + ScreenHalf));
            _zoom = target;
        }

        public override void ModifyTransformMatrix(ref SpriteViewMatrix transform)
        {
            if (IsOpen && !Main.gameMenu)
                transform.Zoom = new Vector2(Math.Max(_zoom, Main.ForcedMinimumZoom));
        }

        // Системы мода идут по полному имени типа: SoADev.Dev.* — после SoADev.Common.* (CameraFocusFx),
        // так что кадр лаборатории перебивает и кинематографическую камеру, и тряску
        public override void ModifyScreenPosition()
        {
            if (!IsOpen || Main.gameMenu)
                return;
            Vector2 pos = Focus(FindKing()) - ScreenHalf;
            pos.X = MathHelper.Clamp(pos.X, Main.leftWorld + 16f, Main.rightWorld - Main.screenWidth - 16f);
            pos.Y = MathHelper.Clamp(pos.Y, Main.topWorld + 16f, Main.bottomWorld - Main.screenHeight - 16f);
            Main.screenPosition = pos;
        }

        // ================= Ввод =================

        public override void PreUpdatePlayers() => DevMouseCapture.Active = IsOpen;

        public override void UpdateUI(GameTime gameTime)
        {
            KeyboardState keys = Main.keyState;
            bool left = Main.mouseLeft, right = Main.mouseRight, middle = Main.mouseMiddle;
            bool leftPress = left && !_prevLeft;
            bool rightPress = right && !_prevRight;
            bool middlePress = middle && !_prevMiddle;
            KeyboardState prevKeys = _prevKeys;
            _prevKeys = keys;
            _prevLeft = left;
            _prevRight = right;
            _prevMiddle = middle;

            if (_messageTimer > 0)
                _messageTimer--;
            if (_suppressFrames > 0)
            {
                _suppressFrames--;
                Main.playerInventory = false;
            }
            if (!IsOpen)
                return;
            if (Main.gameMenu || Main.netMode != NetmodeID.SinglePlayer || Main.LocalPlayer == null || !Main.LocalPlayer.active)
            {
                Hide();
                return;
            }

            // Окно модальное для мыши: хотбар не листается, предметы не применяются
            Main.LocalPlayer.mouseInterface = true;
            Main.LocalPlayer.selectedItem = _lockedHotbarSlot;
            Main.playerInventory = false;
            PlayerInput.LockVanillaMouseScroll("SoADev/RigLab");

            King_crab king = FindKing();
            if (king == null)
                _selected = -1;
            _mouse = Main.MouseScreen.ToPoint();

            if (!Main.drawingPlayerChat && HandleKeys(keys, prevKeys, king))
                return;

            bool overPanel = OverPanel(_mouse);

            // Панели: клики по кнопкам (только когда ничего не тянем)
            _sb = null;
            _click = leftPress && _drag == Drag.None;
            _rightClick = rightPress && _drag == Drag.None;
            DoPanels(king);
            if (!IsOpen)
                return;

            int scroll = PlayerInput.ScrollWheelDeltaForUI;
            if (scroll != 0)
            {
                if (ClipListArea().Contains(_mouse))
                    _clipScroll -= Math.Sign(scroll) * RowHeight * 3;
                else if (!overPanel)
                    ZoomAt(_mouse, scroll > 0 ? WheelZoomStep : 1f / WheelZoomStep);
            }

            HandleWorld(king, overPanel, leftPress, rightPress || middlePress, left, right || middle);
            _lastMouse = _mouse;
        }

        private static bool Pressed(KeyboardState now, KeyboardState before, Keys key)
            => now.IsKeyDown(key) && !before.IsKeyDown(key);

        // true — окно закрылось
        private static bool HandleKeys(KeyboardState keys, KeyboardState prev, King_crab king)
        {
            bool ctrl = keys.IsKeyDown(Keys.LeftControl) || keys.IsKeyDown(Keys.RightControl);
            bool shift = keys.IsKeyDown(Keys.LeftShift) || keys.IsKeyDown(Keys.RightShift);

            if (Pressed(keys, prev, Keys.Escape))
            {
                if (_selected >= 0)
                {
                    _selected = -1;
                    return false;
                }
                Hide();
                return true;
            }
            if (Pressed(keys, prev, Keys.Space))
                Paused = !Paused;
            if (Pressed(keys, prev, Keys.OemComma))
                Step(king, -1f);
            if (Pressed(keys, prev, Keys.OemPeriod))
                Step(king, 1f);
            if (Pressed(keys, prev, Keys.Home))
                king?.LabSeek(0f);
            if (Pressed(keys, prev, Keys.F))
                FrameKing(king);
            if (Pressed(keys, prev, Keys.OemPlus) || Pressed(keys, prev, Keys.Add))
                ZoomAt((ScreenHalf / Main.UIScale).ToPoint(), WheelZoomStep);
            if (Pressed(keys, prev, Keys.OemMinus) || Pressed(keys, prev, Keys.Subtract))
                ZoomAt((ScreenHalf / Main.UIScale).ToPoint(), 1f / WheelZoomStep);
            if (ctrl && Pressed(keys, prev, Keys.Z))
                Undo(king);
            if (ctrl && Pressed(keys, prev, Keys.S))
                Say(King_crab.SaveRigToSource());

            if (king != null && king.RigReady && _selected >= 0)
            {
                King_crab.RigPoint[] points = king.RigPoints();
                if (_selected < points.Length)
                {
                    float step = shift ? 4f : 1f;
                    Vector2 nudge = Vector2.Zero;
                    if (Pressed(keys, prev, Keys.Left)) nudge.X -= step;
                    if (Pressed(keys, prev, Keys.Right)) nudge.X += step;
                    if (Pressed(keys, prev, Keys.Up)) nudge.Y -= step;
                    if (Pressed(keys, prev, Keys.Down)) nudge.Y += step;
                    if (nudge != Vector2.Zero)
                    {
                        if (Main.GameUpdateCount - _lastNudgeTick > NudgeMergeTicks)
                            PushUndo();
                        _lastNudgeTick = Main.GameUpdateCount;
                        king.RigMove(points[_selected], nudge);
                    }
                }
            }
            return false;
        }

        private static void HandleWorld(King_crab king, bool overPanel, bool leftPress, bool panPress, bool leftHeld, bool panHeld)
        {
            King_crab.RigPoint[] points = ShowHandles && king != null && king.RigReady ? king.RigPoints() : null;

            if (_drag == Drag.None)
            {
                _hover = -1;
                if (points != null && !overPanel)
                {
                    float best = HandlePickRadius * HandlePickRadius;
                    for (int i = 0; i < points.Length; i++)
                    {
                        float d = Vector2.DistanceSquared(WorldToUi(points[i].World), _mouse.ToVector2());
                        if (d < best)
                        {
                            best = d;
                            _hover = i;
                        }
                    }
                }

                if (!overPanel && leftPress)
                {
                    if (_hover >= 0)
                    {
                        PushUndo();
                        _selected = _hover;
                        _drag = Drag.Handle;
                    }
                    else
                    {
                        _drag = Drag.Pan;
                    }
                }
                else if (!overPanel && panPress)
                {
                    _drag = Drag.Pan;
                }
                return;
            }

            Vector2 uiDelta = (_mouse - _lastMouse).ToVector2();
            Vector2 worldDelta = uiDelta * Main.UIScale / ViewZoom;
            switch (_drag)
            {
                case Drag.Pan:
                    if (!leftHeld && !panHeld)
                        _drag = Drag.None;
                    else
                        Pan(-worldDelta);
                    break;
                case Drag.Handle:
                    if (!leftHeld || points == null || _selected >= points.Length)
                    {
                        _drag = Drag.None;
                        DropUnchangedUndo();
                    }
                    else if (uiDelta != Vector2.Zero)
                    {
                        king.RigMove(points[_selected], worldDelta);
                    }
                    break;
                case Drag.Scrub:
                    if (!leftHeld)
                        _drag = Drag.None;
                    else
                        ScrubTo(king, _mouse.X);
                    break;
            }
        }

        private static void Step(King_crab king, float ticks)
        {
            if (king?.LabClip == null)
                return;
            Paused = true;
            king.LabSeek(king.LabAnim.Time + ticks);
        }

        private static void ScrubTo(King_crab king, int mouseX)
        {
            AnimClip clip = king?.LabAnim.Current;
            if (clip == null || king.LabClip == null)
                return;
            Rectangle track = TimelineArea();
            float share = MathHelper.Clamp((mouseX - track.X) / (float)track.Width, 0f, 1f);
            // Луп: последняя точка трека — это снова нулевой кадр
            float time = MathF.Round(share * clip.Duration * 2f) / 2f;
            if (clip.Loop && time >= clip.Duration)
                time = clip.Duration - 0.01f;
            king.LabSeek(time);
        }

        // --- Отмена ---

        private static void PushUndo()
        {
            _undo.Add(King_crab.TakeRigSnapshot());
            if (_undo.Count > UndoLimit)
                _undo.RemoveAt(0);
        }

        private static void DropUnchangedUndo()
        {
            if (_undo.Count > 0 && _undo[^1].SameAs(King_crab.TakeRigSnapshot()))
                _undo.RemoveAt(_undo.Count - 1);
        }

        private static void Undo(King_crab king)
        {
            if (_undo.Count == 0)
            {
                Say("Nothing to undo.");
                return;
            }
            King_crab.ApplyRigSnapshot(_undo[^1], king);
            _undo.RemoveAt(_undo.Count - 1);
            Say("Undone.");
        }

        // --- Король ---

        private static void Summon()
        {
            Player player = Main.LocalPlayer;
            float x = player.Center.X + player.direction * 360f;
            King_crab.LabSpawnPending = true;
            NPC.NewNPC(player.GetSource_FromThis(), (int)x, (int)player.Bottom.Y, ModContent.NPCType<King_crab>());
            King_crab.LabSpawnPending = false;
            _offset = Vector2.Zero;
            _follow = true;
            Say("King summoned for the lab (no intro).");
        }

        // ================= Раскладка =================

        private static int UiWidth => (int)(Main.screenWidth / Main.UIScale);
        private static int UiHeight => (int)(Main.screenHeight / Main.UIScale);

        private static Rectangle LeftPanel()
            => new(Margin, TopY, SideWidth, UiHeight - TopY - BarHeight - Margin * 2);

        private static Rectangle RightPanel()
            => new(UiWidth - Margin - SideWidth, TopY, SideWidth, UiHeight - TopY - BarHeight - Margin * 2);

        private static Rectangle BottomBar()
            => new(Margin, UiHeight - Margin - BarHeight, UiWidth - Margin * 2, BarHeight);

        private static Rectangle ClipListArea()
        {
            Rectangle p = LeftPanel();
            return new Rectangle(p.X + Pad, p.Y + 34, p.Width - Pad * 2, p.Height - 34 - Pad - 22);
        }

        private static Rectangle TimelineArea()
        {
            Rectangle bar = BottomBar();
            return new Rectangle(bar.X + Pad, bar.Y + Pad + ButtonHeight + 16, bar.Width - Pad * 2, 24);
        }

        private static bool OverPanel(Point p)
            => LeftPanel().Contains(p) || RightPanel().Contains(p) || BottomBar().Contains(p);

        // ================= Немедленный интерфейс =================

        private static bool Button(Rectangle box, string label, bool active = false, bool enabled = true,
            Color? fill = null, Color? border = null)
        {
            bool hovered = enabled && box.Contains(_mouse) && _drag == Drag.None;
            if (_sb != null)
            {
                if (active)
                    SoAHudDraw.Button(_sb, box, label, SoAHudDraw.ActiveFill * 0.55f, SoAHudDraw.ActiveBorder, hovered, enabled);
                else
                    SoAHudDraw.Button(_sb, box, label, fill ?? SoAHudDraw.ButtonFill, border ?? SoAHudDraw.PanelBorder, hovered, enabled);
                return false;
            }
            if (hovered && _click)
            {
                _click = false;
                SoundEngine.PlaySound(SoundID.MenuTick);
                return true;
            }
            return false;
        }

        private static bool Check(Rectangle row, string label, bool on)
        {
            bool hovered = row.Contains(_mouse) && _drag == Drag.None;
            if (_sb != null)
            {
                SoAHudDraw.Checkbox(_sb, row, label, on, hovered);
                return false;
            }
            if (hovered && _click)
            {
                _click = false;
                SoundEngine.PlaySound(SoundID.MenuTick);
                return true;
            }
            return false;
        }

        private static void Label(string text, Vector2 at, Color color, float scale = 0.85f)
        {
            if (_sb != null)
                SoAHudDraw.Text(_sb, text, at, color, scale);
        }

        // Строки по ширине — сообщения бывают длинными
        private static int Wrapped(string text, int x, int y, int width, Color color, float scale)
        {
            string line = "";
            foreach (string word in text.Split(' '))
            {
                string attempt = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && SoAHudDraw.Measure(attempt, scale).X > width)
                {
                    Label(line, new Vector2(x, y), color, scale);
                    y += (int)(22 * scale);
                    line = word;
                }
                else
                {
                    line = attempt;
                }
            }
            if (line.Length > 0)
            {
                Label(line, new Vector2(x, y), color, scale);
                y += (int)(22 * scale);
            }
            return y;
        }

        private static void DoPanels(King_crab king)
        {
            DoClipPanel(king);
            DoRightPanel(king);
            if (IsOpen)
                DoTransportBar(king);
        }

        private static void DoClipPanel(King_crab king)
        {
            Rectangle panel = LeftPanel();
            if (_sb != null)
                SoAHudDraw.Panel(_sb, panel, SoAHudDraw.PanelFill, SoAHudDraw.PanelBorder);
            Label("Clips", new Vector2(panel.X + Pad, panel.Y + Pad), SoAHudDraw.TitleText, 0.95f);

            Rectangle area = ClipListArea();
            if (king == null)
            {
                Wrapped("Summon the King to see his clips.", area.X, area.Y, area.Width, SoAHudDraw.DimText, 0.8f);
                return;
            }

            IReadOnlyList<string> names = king.LabAnim.ClipNames;
            int content = names.Count * RowHeight;
            _clipScroll = Math.Clamp(_clipScroll, 0, Math.Max(0, content - area.Height));
            string current = king.LabClip;
            string playing = king.LabAnim.CurrentClip;

            for (int i = 0; i < names.Count; i++)
            {
                var row = new Rectangle(area.X, area.Y + i * RowHeight - _clipScroll, area.Width - 8, RowHeight);
                if (row.Y < area.Y || row.Bottom > area.Bottom)
                    continue;
                bool hovered = row.Contains(_mouse) && _drag == Drag.None;
                bool isCurrent = names[i] == current;
                if (_sb != null)
                {
                    if (isCurrent)
                        SoAHudDraw.Fill(_sb, row, SoAHudDraw.ActiveFill * 0.3f);
                    else if (hovered)
                        SoAHudDraw.Fill(_sb, row, SoAHudDraw.ButtonHoverFill);
                    Color color = isCurrent ? SoAHudDraw.ActiveBorder
                        : names[i] == playing ? Color.White
                        : hovered ? Color.White : SoAHudDraw.BodyText;
                    SoAHudDraw.Text(_sb, names[i], new Vector2(row.X + 6, row.Y + 2), color, 0.8f);
                }
                else if (hovered && (_click || _rightClick))
                {
                    if (_click)
                    {
                        string reply = king.DebugPose(names[i]);
                        if (!reply.StartsWith("Pose:"))
                            Say(reply);
                    }
                    else
                    {
                        king.LabPlayOnce(names[i]);
                    }
                    _click = _rightClick = false;
                    SoundEngine.PlaySound(SoundID.MenuTick);
                }
            }

            // Полоса прокрутки
            if (_sb != null && content > area.Height)
            {
                var track = new Rectangle(area.Right - 4, area.Y, 4, area.Height);
                SoAHudDraw.Fill(_sb, track, SoAHudDraw.PanelBorder * 0.4f);
                int thumb = Math.Max(24, area.Height * area.Height / content);
                int thumbY = area.Y + (area.Height - thumb) * _clipScroll / Math.Max(1, content - area.Height);
                SoAHudDraw.Fill(_sb, new Rectangle(track.X, thumbY, 4, thumb), SoAHudDraw.TitleText * 0.8f);
            }

            Label("LMB: pose   RMB: once on top", new Vector2(panel.X + Pad, panel.Bottom - Pad - 18), SoAHudDraw.DimText, 0.72f);
        }

        private static void DoRightPanel(King_crab king)
        {
            Rectangle panel = RightPanel();
            if (_sb != null)
                SoAHudDraw.Panel(_sb, panel, SoAHudDraw.PanelFill, SoAHudDraw.PanelBorder);

            int x = panel.X + Pad;
            int w = panel.Width - Pad * 2;
            int y = panel.Y + Pad;
            Label("RIG LAB", new Vector2(x, y), SoAHudDraw.TitleText, 1.05f);
            Label("King Crab", new Vector2(x + 96, y + 3), SoAHudDraw.DimText, 0.8f);
            y += 32;

            // --- Вид ---
            Label("View", new Vector2(x, y), SoAHudDraw.TitleText, 0.85f);
            y += 22;
            int third = (w - Gap * 2) / 3;
            if (Button(new Rectangle(x, y, 30, ButtonHeight), "-"))
                ZoomAt((ScreenHalf / Main.UIScale).ToPoint(), 1f / 1.25f);
            if (_sb != null)
                SoAHudDraw.TextCentered(_sb, $"{_zoom:0.0}x", new Rectangle(x + 34, y, 52, ButtonHeight), Color.White, 0.85f);
            if (Button(new Rectangle(x + 90, y, 30, ButtonHeight), "+"))
                ZoomAt((ScreenHalf / Main.UIScale).ToPoint(), 1.25f);
            if (Button(new Rectangle(x + 126, y, w - 126, ButtonHeight), "Frame (F)"))
                FrameKing(king);
            y += ButtonHeight + Gap;
            if (Check(new Rectangle(x, y, w, RowHeight), "Camera follows the King", _follow))
            {
                _focus = Main.screenPosition + ScreenHalf;
                _offset = king != null ? _focus - king.NPC.Center : Vector2.Zero;
                _follow = !_follow;
            }
            y += RowHeight + 12;

            // --- Король ---
            Label("King", new Vector2(x, y), SoAHudDraw.TitleText, 0.85f);
            y += 22;
            if (king == null)
            {
                if (Button(new Rectangle(x, y, w, ButtonHeight), "Summon here (no intro)"))
                    Summon();
                y += ButtonHeight + Gap;
            }
            else
            {
                Label("Facing", new Vector2(x, y + 4), SoAHudDraw.BodyText, 0.8f);
                int fx = x + 62;
                int fw = (w - 62 - Gap * 2) / 3;
                if (Button(new Rectangle(fx, y, fw, ButtonHeight), "<", Facing == -1))
                    Facing = -1;
                if (Button(new Rectangle(fx + fw + Gap, y, fw, ButtonHeight), "auto", Facing == 0))
                    Facing = 0;
                if (Button(new Rectangle(fx + (fw + Gap) * 2, y, fw, ButtonHeight), ">", Facing == 1))
                    Facing = 1;
                y += ButtonHeight + Gap;

                if (Check(new Rectangle(x, y, w, RowHeight), "Hitboxes", ShowHitboxes))
                    ShowHitboxes = !ShowHitboxes;
                y += RowHeight + Gap;

                int half = (w - Gap) / 2;
                if (king.LabClip != null)
                {
                    if (Button(new Rectangle(x, y, half, ButtonHeight), "Let him fight"))
                    {
                        king.LabRelease();
                        Say("The King fights again. Pick a clip to pose him.");
                    }
                }
                else if (Button(new Rectangle(x, y, half, ButtonHeight), "Pose idle"))
                {
                    Say(king.DebugPose("idle"));
                }
                if (Button(new Rectangle(x + half + Gap, y, half, ButtonHeight), "Despawn",
                        fill: SoAHudDraw.CloseFill * 0.6f, border: SoAHudDraw.CloseBorder))
                {
                    king.NPC.active = false;
                    _selected = -1;
                    Say("King removed.");
                }
                y += ButtonHeight + 12;
            }

            // --- Риг ---
            Label("Rig", new Vector2(x, y), SoAHudDraw.TitleText, 0.85f);
            y += 22;
            if (Check(new Rectangle(x, y, w, RowHeight), "Handles", ShowHandles))
            {
                ShowHandles = !ShowHandles;
                _selected = -1;
            }
            y += RowHeight + Gap;

            // Как рука соединяет плечо с клешнёй — сохраняется вместе с ригом
            Label("Arm", new Vector2(x, y + 4), SoAHudDraw.BodyText, 0.8f);
            int ax = x + 40;
            int aw = (w - 40 - Gap * 2) / 3;
            (King_crab.ArmStyle Style, string Name)[] arms =
            {
                (King_crab.ArmStyle.Chain, "chain"), (King_crab.ArmStyle.Under, "under"), (King_crab.ArmStyle.Segments, "3 seg"),
            };
            for (int i = 0; i < arms.Length; i++)
            {
                if (Button(new Rectangle(ax + i * (aw + Gap), y, aw, ButtonHeight), arms[i].Name, King_crab.LabArmLook == arms[i].Style))
                    King_crab.LabArmLook = arms[i].Style;
            }
            y += ButtonHeight + Gap;

            int shown = _hover >= 0 ? _hover : _selected;
            if (king != null && king.RigReady && shown >= 0)
            {
                King_crab.RigPoint[] points = king.RigPoints();
                if (shown < points.Length)
                {
                    Label(points[shown].Name, new Vector2(x, y), SoAHudDraw.ActiveBorder, 0.85f);
                    Label(King_crab.RigValue(points[shown]), new Vector2(x, y + 20), Color.White, 0.85f);
                }
            }
            else
            {
                Label("Drag a square to edit.", new Vector2(x, y), SoAHudDraw.DimText, 0.8f);
                Label("Arrows nudge 1 px (Shift: 4).", new Vector2(x, y + 20), SoAHudDraw.DimText, 0.8f);
            }
            y += 46;

            int halfW = (w - Gap) / 2;
            if (Button(new Rectangle(x, y, halfW, ButtonHeight), $"Undo ({_undo.Count})", enabled: _undo.Count > 0))
                Undo(king);
            if (Button(new Rectangle(x + halfW + Gap, y, halfW, ButtonHeight), "Reset", enabled: King_crab.RigInitial != null))
            {
                PushUndo();
                King_crab.ApplyRigSnapshot(King_crab.RigInitial, king);
                DropUnchangedUndo();
                Say("Rig reset to the values from the start of this session.");
            }
            y += ButtonHeight + Gap;
            if (Button(new Rectangle(x, y, w, ButtonHeight), "Save to King_crab.Rig.cs",
                    fill: SoAHudDraw.SaveFill, border: SoAHudDraw.SaveBorder))
                Say(King_crab.SaveRigToSource());
            y += ButtonHeight + 12;

            // Сообщение — над кнопкой закрытия
            var close = new Rectangle(x, panel.Bottom - Pad - ButtonHeight, w, ButtonHeight);
            if (_messageTimer > 0 && _message != null)
            {
                float alpha = Math.Min(1f, _messageTimer / 60f);
                Wrapped(_message, x, Math.Max(y, close.Y - 70), w, Color.White * alpha, 0.75f);
            }
            if (Button(close, "Close (F7 / Esc)"))
                Hide();
        }

        private static void DoTransportBar(King_crab king)
        {
            Rectangle bar = BottomBar();
            if (_sb != null)
                SoAHudDraw.Panel(_sb, bar, SoAHudDraw.PanelFill, SoAHudDraw.PanelBorder);

            int x = bar.X + Pad;
            int y = bar.Y + Pad;
            bool posing = king?.LabClip != null;

            if (Button(new Rectangle(x, y, 34, ButtonHeight), "|<", enabled: posing))
                king.LabSeek(0f);
            x += 34 + Gap;
            if (Button(new Rectangle(x, y, 30, ButtonHeight), "<", enabled: posing))
                Step(king, -1f);
            x += 30 + Gap;
            if (Button(new Rectangle(x, y, 70, ButtonHeight), Paused ? "Play" : "Pause", active: Paused))
                Paused = !Paused;
            x += 70 + Gap;
            if (Button(new Rectangle(x, y, 30, ButtonHeight), ">", enabled: posing))
                Step(king, 1f);
            x += 30 + Gap * 4;

            foreach (float speed in Speeds)
            {
                string label = speed.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "x";
                if (Button(new Rectangle(x, y, 46, ButtonHeight), label, active: Speed == speed))
                    Speed = speed;
                x += 46 + 4;
            }
            x += Gap * 3;
            if (Check(new Rectangle(x, y + 2, 90, RowHeight), "Repeat", Repeat))
                Repeat = !Repeat;
            x += 96;

            AnimClip clip = posing ? king.LabAnim.Current : null;
            float time = posing ? king.LabAnim.Time : 0f;
            if (_sb != null)
            {
                string info = clip == null
                    ? (king == null ? "no King" : "not posing — pick a clip")
                    : $"{clip.Name}{(clip.Loop ? " (loop)" : "")}   {time:0.0} / {clip.Duration:0} ticks   {time / 60f:0.00}s";
                Vector2 size = SoAHudDraw.Measure(info, 0.85f);
                SoAHudDraw.Text(_sb, info, new Vector2(Math.Max(x, bar.Right - Pad - size.X), y + 4), Color.White, 0.85f);
            }

            DoTimeline(king, clip, time);

            Label("Wheel: zoom   Drag empty space / RMB / MMB: pan   Space: play   , . : step   Home: start   "
                + "Ctrl+Z: undo   Ctrl+S: save   F: frame   Esc: close",
                new Vector2(bar.X + Pad, bar.Bottom - Pad - 16), SoAHudDraw.DimText, 0.72f);
        }

        private static void DoTimeline(King_crab king, AnimClip clip, float time)
        {
            Rectangle track = TimelineArea();
            bool hovered = track.Contains(_mouse) && _drag == Drag.None;

            if (_sb == null)
            {
                if (clip != null && hovered && _click)
                {
                    _click = false;
                    Paused = true;
                    _drag = Drag.Scrub;
                    ScrubTo(king, _mouse.X);
                }
                return;
            }

            SoAHudDraw.Panel(_sb, track, TrackFill, hovered ? SoAHudDraw.ActiveBorder : SoAHudDraw.PanelBorder);
            if (clip == null)
                return;

            float pxPerTick = track.Width / clip.Duration;
            int X(float t) => track.X + (int)(t * pxPerTick);

            // Деления: каждые 10 тиков, длиннее — каждую секунду
            for (int t = 0; t <= clip.Duration; t += 10)
            {
                int h = t % 60 == 0 ? 10 : 5;
                SoAHudDraw.Fill(_sb, new Rectangle(X(t), track.Bottom - h, 1, h), SoAHudDraw.DimText * 0.6f);
            }

            foreach (float key in clip.KeyTimes().Distinct())
                SoAHudDraw.Fill(_sb, new Rectangle(X(key) - 1, track.Y + 3, 2, 7), KeyMarkColor);

            string hoveredEvent = null;
            foreach ((float t, string name) in clip.Events)
            {
                var mark = new Rectangle(X(t) - 1, track.Y, 3, track.Height);
                SoAHudDraw.Fill(_sb, mark, EventMarkColor * 0.9f);
                if (Math.Abs(_mouse.X - X(t)) <= 4 && track.Contains(_mouse))
                    hoveredEvent = $"{name} @ {t:0}";
            }

            int head = X(time);
            SoAHudDraw.Fill(_sb, new Rectangle(head - 1, track.Y - 4, 3, track.Height + 8), Color.White);

            if (hoveredEvent != null)
                SoAHudDraw.Text(_sb, hoveredEvent, new Vector2(_mouse.X + 10, track.Y - 22), EventMarkColor, 0.8f);
            else if (hovered)
            {
                float at = MathHelper.Clamp((_mouse.X - track.X) / (float)track.Width, 0f, 1f) * clip.Duration;
                SoAHudDraw.Text(_sb, $"{at:0}", new Vector2(_mouse.X + 8, track.Y - 22), SoAHudDraw.DimText, 0.75f);
            }
        }

        // ================= Отрисовка =================

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (!IsOpen || Main.gameMenu)
                return;

            foreach (GameInterfaceLayer layer in layers)
            {
                if (HiddenVanillaLayers.Contains(layer.Name))
                    layer.Active = false;
            }

            int index = layers.FindIndex(layer => layer.Name == "Vanilla: Mouse Text");
            if (index < 0)
                index = layers.Count;
            layers.Insert(index, new LegacyGameInterfaceLayer("SoADev: Rig Lab", () =>
            {
                Draw(Main.spriteBatch);
                return true;
            }, InterfaceScaleType.UI));
        }

        private static void Draw(SpriteBatch sb)
        {
            if (!IsOpen)
                return;
            King_crab king = FindKing();
            _mouse = Main.MouseScreen.ToPoint();

            DrawHandles(sb, king);

            _sb = sb;
            _click = _rightClick = false;
            DoPanels(king);
            _sb = null;
        }

        private static void DrawHandles(SpriteBatch sb, King_crab king)
        {
            if (!ShowHandles || king == null || !king.RigReady)
                return;

            King_crab.RigPoint[] points = king.RigPoints();
            int legs = (points.Length - 4) / 2;

            // Каркас: плечо — запястье, бедро — стопа
            SoAHudDraw.Line(sb, WorldToUi(points[2].World), WorldToUi(points[3].World), 1.5f, JointColor * 0.5f);
            for (int i = 0; i < legs; i++)
                SoAHudDraw.Line(sb, WorldToUi(points[4 + i].World), WorldToUi(points[4 + legs + i].World), 1.5f, LegColor * 0.45f);

            for (int i = 0; i < points.Length; i++)
            {
                Color c = points[i].Kind switch
                {
                    King_crab.RigHandle.ArmBig or King_crab.RigHandle.ArmSmall => ArmColor,
                    King_crab.RigHandle.Shoulder or King_crab.RigHandle.Wrist => JointColor,
                    _ => LegColor,
                };
                if (i == _selected)
                    c = Color.Yellow;
                else if (i == _hover)
                    c = Color.White;
                Vector2 at = WorldToUi(points[i].World);
                int half = HandleSize / 2;
                SoAHudDraw.Fill(sb, new Rectangle((int)at.X - half - 1, (int)at.Y - half - 1, HandleSize + 2, HandleSize + 2), Color.Black);
                SoAHudDraw.Fill(sb, new Rectangle((int)at.X - half + 1, (int)at.Y - half + 1, HandleSize - 2, HandleSize - 2), c);
            }

            int label = _hover >= 0 ? _hover : _selected;
            if (label >= 0 && label < points.Length)
            {
                Vector2 at = WorldToUi(points[label].World) + new Vector2(10f, -26f);
                SoAHudDraw.Text(sb, $"{points[label].Name}: {King_crab.RigValue(points[label])}", at, Color.White, 0.8f);
            }
        }
    }

    // Пока лаборатория открыта, игрок стоит: клавиши лаборатории (пробел, стрелки) не должны
    // прыгать им и ходить
    public class RigLabPlayer : ModPlayer
    {
        public override void ProcessTriggers(TriggersSet triggersSet)
        {
            if (RigLab.ToggleKeybind?.JustPressed == true)
                RigLab.Toggle();
        }

        public override void SetControls()
        {
            if (!RigLab.IsOpen || Player.whoAmI != Main.myPlayer)
                return;
            Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = false;
            Player.controlJump = Player.controlUseItem = Player.controlUseTile = Player.controlThrow = false;
            Player.controlHook = Player.controlMount = Player.controlQuickHeal = Player.controlQuickMana = false;
            Player.mouseInterface = true;
        }
    }
}
