using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.UI;
using Terraria.UI.Chat;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    // Игрок в пинцере Короля-краба (King_crab.Grip.cs): вырывание по подсказке, запрет управления,
    // покачивание от рывков. Держит его король — каждый тик зовёт MarkHeld; перестал звать
    // (стадия сменилась, король умер, ярость) — игрок отпущен сам, без отдельного сигнала.
    //
    // ВЫРЫВАНИЕ. Подсвечивается одна клавиша: на клавиатуре — влево / вправо / прыжок, на геймпаде —
    // направление стика (← → ↑ ↓). Нажал подсвеченную — рывок засчитан, загорается другая. Нажал
    // не ту (или несколько сразу — долбить всё подряд нельзя) — клавиша мигает красным, и на
    // треть секунды пинцер не поддаётся. Прогресс при этом НЕ сгорает: раньше ошибка откатывала
    // рывок, и с окном в 1.4 с на 4–6 случайных клавиш вырваться было нельзя вовсе
    public class KingCrabGripPlayer : ModPlayer
    {
        // Сколько верных рывков нужно. Окно в фазе 1 — 120 тиков (2 с) до единственного удара; на
        // случайную подсказку уходит 0.4–0.5 с, первая ещё и читается. Стенд «человеческим» темпом
        // (первое нажатие через 0.5 с, дальше раз в 0.47 с): 3 рывка — вырвался за 0.6 с до удара,
        // 4 — за 0.1 с, впритык. В фазе 2 и агонии король бьёт больше раз, вырваться можно и между ударами
        public static int PressesNeeded => Main.masterMode ? 4 : 3;
        private const int WrongLockTicks = 20;  // не та клавиша: пинцер на треть секунды не поддаётся

        private const int EscapeGraceTicks = 45; // после вырывания пинцер его не берёт
        private const int FlashTicks = 10;

        // Клавиши подсказки: на клавиатуре прыжок, на геймпаде — стик вверх/вниз
        internal enum Key { Left, Right, Jump, Up, Down }
        private static readonly Key[] KeyboardKeys = { Key.Left, Key.Right, Key.Jump };
        private static readonly Key[] GamepadKeys = { Key.Left, Key.Up, Key.Down, Key.Right };
        internal static Key[] ActiveKeys => PlayerInput.UsingGamepad ? GamepadKeys : KeyboardKeys;

        public int HeldBy = -1;
        private uint _heldStamp;
        private int _presses;
        private int _escapedTimer;
        private Key _prompt;
        private readonly int[] _keyFlash = new int[5];   // верное нажатие: золотая вспышка
        private readonly int[] _wrongFlash = new int[5]; // не та клавиша: красная
        private Vector2 _struggle;
        private float _struggleTilt;
        private float _hintAlpha;
        private int _hintPop;
        private int _hintShake;
        private int _wrongLock;

        public bool Held => HeldBy >= 0;
        public bool EscapedRecently => _escapedTimer > 0;
        public bool CanBeCaught => !Held && _escapedTimer <= 0;
        public Vector2 StruggleOffset => _struggle;
        public float StruggleTilt => _struggleTilt;
        public int Presses => _presses;
        public float HintAlpha => _hintAlpha;
        public int HintPop => _hintPop;
        public int HintShake => _hintShake;
        public bool Locked => _wrongLock > 0;
        internal Key Prompt => _prompt;
        internal int KeyFlash(Key key) => _keyFlash[(int)key];
        internal int WrongFlash(Key key) => _wrongFlash[(int)key];

        public void MarkHeld(int npc)
        {
            if (!Held)
            {
                _presses = 0;
                _hintPop = 0;
                NewPrompt();
            }
            HeldBy = npc;
            _heldStamp = Main.GameUpdateCount;
        }

        public void Release()
        {
            HeldBy = -1;
            _presses = 0;
            _struggle = Vector2.Zero;
            _struggleTilt = 0f;
            Player.fullRotation = 0f;
        }

        public override void PreUpdate()
        {
            if (_escapedTimer > 0)
                _escapedTimer--;
            for (int i = 0; i < _keyFlash.Length; i++)
            {
                if (_keyFlash[i] > 0)
                    _keyFlash[i]--;
                if (_wrongFlash[i] > 0)
                    _wrongFlash[i]--;
            }
            if (_hintPop > 0)
                _hintPop--;
            if (_hintShake > 0)
                _hintShake--;
            if (_wrongLock > 0)
                _wrongLock--;

            // Король больше не держит: смена стадии, смерть, ярость, переход фазы
            if (Held && Main.GameUpdateCount - _heldStamp > 1)
                Release();

            _struggle *= 0.72f;
            _struggleTilt *= 0.78f;
            _hintAlpha = MathHelper.Clamp(_hintAlpha + (Held ? 0.2f : -0.25f), 0f, 1f); // отпустили — гаснет сразу
        }

        public override void SetControls()
        {
            if (!Held || Player.whoAmI != Main.myPlayer)
                return;

            // Сменил устройство посреди захвата — подсказка переходит на его набор клавиш
            if (Array.IndexOf(ActiveKeys, _prompt) < 0)
                NewPrompt();

            // Что нажато в этом тике из набора подсказки
            TriggersSet pressed = PlayerInput.Triggers.JustPressed;
            int count = 0;
            Key hit = _prompt;
            foreach (Key key in ActiveKeys)
            {
                if (JustPressed(pressed, key))
                {
                    count++;
                    hit = key;
                }
            }
            if (_wrongLock > 0)
                count = 0; // после ошибки нажатия на миг не считаются — частая долбёжка не окупается
            if (count == 1 && hit == _prompt)
                Correct(hit);
            else if (count > 0)
                Wrong(count == 1 ? hit : _prompt);

            // В пинцере ни ходить, ни бить, ни цепляться крюком — только рваться
            Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = false;
            Player.controlJump = Player.controlUseItem = Player.controlUseTile = false;
            Player.controlHook = Player.controlMount = Player.controlThrow = false;
            if (Player.dashDelay >= 0)
                Player.dashDelay = Math.Max(Player.dashDelay, 2);

            if (_presses >= PressesNeeded)
                BreakFree();
        }

        private static bool JustPressed(TriggersSet pressed, Key key) => key switch
        {
            Key.Left => pressed.Left,
            Key.Right => pressed.Right,
            Key.Jump => pressed.Jump,
            Key.Up => pressed.Up,
            _ => pressed.Down,
        };

        // Следующая подсвеченная — всегда другая: одну и ту же не задолбить
        private void NewPrompt()
        {
            Key[] keys = ActiveKeys;
            Key next;
            do
                next = keys[Main.rand.Next(keys.Length)];
            while (next == _prompt && keys.Length > 1);
            _prompt = next;
        }

        private void Correct(Key key)
        {
            _presses++;
            _keyFlash[(int)key] = FlashTicks;
            _hintPop = 8;
            Jerk(key, 1f);
            NewPrompt();
            float t = _presses / (float)PressesNeeded;
            SoundEngine.PlaySound(CrabSounds.KingClawSnap with { Pitch = 0.2f + 0.5f * t, Volume = 0.3f + 0.2f * t, MaxInstances = 3 }, Player.Center);
        }

        private void Wrong(Key key)
        {
            _wrongLock = WrongLockTicks;
            _wrongFlash[(int)key] = FlashTicks + 4;
            _hintShake = 10;
            Jerk(key, 0.4f); // дёрнулся, но пинцер держит
            SoundEngine.PlaySound(SoundID.Tink with { Pitch = -0.9f, Volume = 0.6f, MaxInstances = 2 }, Player.Center);
        }

        private void Jerk(Key key, float power)
        {
            switch (key)
            {
                case Key.Left:
                case Key.Right:
                    int dir = key == Key.Left ? -1 : 1;
                    Player.direction = dir;
                    _struggle += new Vector2(dir * 6f * power, 0f);
                    _struggleTilt += dir * 0.22f * power;
                    break;
                case Key.Down:
                    _struggle += new Vector2(0f, 5f * power);
                    break;
                default:
                    _struggle += new Vector2(0f, -7f * power);
                    break;
            }
        }

        private void BreakFree()
        {
            King_crab king = King_crab.FindHolder(Player.whoAmI);
            _escapedTimer = EscapeGraceTicks;
            king?.BreakFreeLocal(Player);
            Release();
        }
    }

    // Подвижный коготь поверх зажатого игрока: игрок между половинками пинцера, а не перед клешнёй
    public class KingCrabGripLayer : PlayerDrawLayer
    {
        public override Position GetDefaultPosition() => PlayerDrawLayers.AfterLastVanillaLayer;

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo)
            => !drawInfo.headOnlyRender && drawInfo.shadow == 0f && King_crab.FindHolder(drawInfo.drawPlayer.whoAmI) != null;

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            King_crab king = King_crab.FindHolder(drawInfo.drawPlayer.whoAmI);
            if (king == null || !king.TryGetGripOverlay(drawInfo.drawPlayer.whoAmI, out Texture2D tex, out Vector2 world,
                    out float rotation, out Vector2 origin, out Vector2 scale, out SpriteEffects effects))
                return;
            Color light = Lighting.GetColor(world.ToTileCoordinates());
            drawInfo.DrawDataCache.Add(new DrawData(tex, world - Main.screenPosition, null, light, rotation, origin, scale, effects, 0));
        }
    }

    // Подсказка над зажатым игроком: «Вырвись!», ряд клавиш (как они назначены у игрока; на
    // геймпаде — стрелки направлений), одна подсвечена и пульсирует; шкала рывков и тающая
    // полоска времени до удара
    public class KingCrabGripHint : ModSystem
    {
        private static readonly Color ChipFill = new(22, 18, 34, 220);
        private static readonly Color ChipBorder = new(150, 132, 176);
        private static readonly Color ChipLit = new(255, 214, 110);
        private static readonly Color ChipWrong = new(235, 60, 50);
        private static readonly Color CellEmpty = new(40, 34, 58, 220);

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            int at = layers.FindIndex(l => l.Name == "Vanilla: Entity Health Bars");
            if (at < 0)
                return;
            layers.Insert(at + 1, new LegacyGameInterfaceLayer("SoA: King Crab Grip Hint", () =>
            {
                Draw(Main.spriteBatch);
                return true;
            }, InterfaceScaleType.Game));
        }

        private static void Draw(SpriteBatch sb)
        {
            if (Main.gameMenu || Main.LocalPlayer is not { active: true } me)
                return;
            KingCrabGripPlayer grip = me.GetModPlayer<KingCrabGripPlayer>();
            float alpha = grip.HintAlpha;
            if (alpha <= 0.01f)
                return;

            King_crab king = King_crab.FindHolder(me.whoAmI);
            float pop = grip.HintPop / 8f;
            Vector2 shake = Main.rand.NextVector2Circular(1.5f, 1.5f) * pop
                + new Vector2((float)Math.Sin(grip.HintShake * 2.1f) * grip.HintShake * 0.6f, 0f);
            // Над клешней, а не на ней: пинцер с игроком торчит над его макушкой ещё на ~60 px
            Vector2 anchor = (me.Center - Main.screenPosition + new Vector2(0f, -156f) + shake).Floor();
            DynamicSpriteFont font = FontAssets.MouseText.Value;

            KingCrabGripPlayer.Key[] keys = KingCrabGripPlayer.ActiveKeys;
            bool pad = PlayerInput.UsingGamepad;
            const float gap = 8f;
            const float chipH = 30f;
            Span<float> widths = stackalloc float[keys.Length];
            float total = -gap;
            for (int i = 0; i < keys.Length; i++)
            {
                widths[i] = pad ? chipH : Math.Max(chipH, ChatManager.GetStringSize(font, KeyLabel(keys[i]), Vector2.One * 0.9f).X + 16f);
                total += widths[i] + gap;
            }

            // Подложка: подсказка висит над пёстрой клешнёй и листвой — без неё текст тонет
            string title = Language.GetTextValue("Mods.SoA.Misc.KingCrabGripHint");
            float titleScale = 1.05f + 0.15f * pop;
            Vector2 titleSize = ChatManager.GetStringSize(font, title, new Vector2(titleScale));
            float plateW = Math.Max(total, titleSize.X) + 34f;
            Rectangle plate = new((int)(anchor.X - plateW / 2f), (int)anchor.Y - 6, (int)plateW, 92);
            Fill(sb, plate, new Color(10, 8, 18) * (0.58f * alpha));
            Frame(sb, plate, ChipBorder * (0.35f * alpha), 2);

            Color titleColor = Color.Lerp(new Color(255, 236, 200), Color.White, pop) * alpha;
            ChatManager.DrawColorCodedStringWithShadow(sb, font, title,
                anchor - new Vector2(titleSize.X / 2f, 0f), titleColor, 0f, Vector2.Zero, new Vector2(titleScale));

            // Ряд клавиш: подсвеченная пульсирует и приподнята, остальные приглушены
            float pulse = 0.5f + 0.5f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * 14f);
            float x = anchor.X - total / 2f;
            float y = anchor.Y + titleSize.Y + 2f;
            for (int i = 0; i < keys.Length; i++)
            {
                KingCrabGripPlayer.Key key = keys[i];
                bool prompt = key == grip.Prompt;
                float ok = grip.KeyFlash(key) / 10f;
                float bad = Math.Min(1f, grip.WrongFlash(key) / 10f);
                float lift = prompt ? 3f + pulse * 2f : 0f;
                Rectangle chip = new((int)x, (int)(y - lift), (int)widths[i], (int)chipH);

                Color fill = prompt ? Color.Lerp(ChipLit * 0.75f, ChipLit, pulse) : ChipFill * 0.75f;
                if (grip.Locked && prompt)
                    fill = Color.Lerp(fill, ChipFill, 0.6f); // пока пинцер не поддаётся — подсказка гаснет
                fill = Color.Lerp(fill, ChipWrong, bad);
                fill = Color.Lerp(fill, Color.White, ok * 0.6f);
                Color border = prompt ? Color.White : ChipBorder * 0.6f;
                Color ink = prompt ? new Color(50, 26, 8) : new Color(170, 160, 190);
                if (bad > 0f)
                    ink = Color.White;

                if (prompt) // ореол вокруг подсвеченной
                    Frame(sb, new Rectangle(chip.X - 3, chip.Y - 3, chip.Width + 6, chip.Height + 6), ChipLit * (0.35f + 0.4f * pulse) * alpha, 2);
                Fill(sb, chip, fill * alpha);
                Frame(sb, chip, border * alpha);

                if (pad)
                {
                    DrawArrow(sb, chip.Center.ToVector2(), key, 9f, ink * alpha);
                }
                else
                {
                    string label = KeyLabel(key);
                    Vector2 size = ChatManager.GetStringSize(font, label, Vector2.One * 0.9f);
                    ChatManager.DrawColorCodedString(sb, font, label,
                        new Vector2(chip.Center.X - size.X / 2f, chip.Y + (chipH - size.Y) / 2f + 4f),
                        ink * alpha, 0f, Vector2.Zero, Vector2.One * 0.9f);
                }
                x += widths[i] + gap;
            }

            // Шкала рывков: ячейка на каждое верное нажатие
            int need = KingCrabGripPlayer.PressesNeeded;
            const float cellW = 16f, cellH = 8f, cellGap = 3f;
            float barW = need * cellW + (need - 1) * cellGap;
            float bx = anchor.X - barW / 2f;
            float by = y + chipH + 8f;
            for (int i = 0; i < need; i++)
            {
                bool filled = i < grip.Presses;
                Rectangle cell = new((int)(bx + i * (cellW + cellGap)), (int)by, (int)cellW, (int)cellH);
                Fill(sb, cell, (filled ? Color.Lerp(ChipLit, Color.White, i / (float)need) : CellEmpty) * alpha);
                Frame(sb, cell, (filled ? Color.White : ChipBorder * 0.7f) * alpha, 1);
            }

            // Сколько осталось до следующего удара об землю
            if (king != null)
            {
                float left = 1f - king.GripHoldProgress;
                Color timer = Color.Lerp(new Color(255, 70, 50), new Color(255, 240, 220), left) * alpha;
                Fill(sb, new Rectangle((int)bx, (int)(by + cellH + 4f), (int)(barW * left), 2), timer);
            }
        }

        // Клавиша действия, как она назначена у игрока. Несколько клавиш — первая
        private static string KeyLabel(KingCrabGripPlayer.Key key)
        {
            string trigger = key.ToString();
            string tag = PlayerInput.GenerateInputTag_ForCurrentGamemode(true, trigger);
            if (string.IsNullOrEmpty(tag))
                return key switch { KingCrabGripPlayer.Key.Left => "<", KingCrabGripPlayer.Key.Right => ">", _ => "^" };
            if (!tag.Contains('[') && tag.Contains('/'))
                tag = tag[..tag.IndexOf('/')];
            return tag;
        }

        // Стрелка направления из пиксельных строк (сетка 2 px, как арт): у шрифта стрелок нет
        private static void DrawArrow(SpriteBatch sb, Vector2 center, KingCrabGripPlayer.Key key, float size, Color color)
        {
            Texture2D px = TextureAssets.MagicPixel.Value;
            int s = (int)size;
            int cx = (int)center.X, cy = (int)center.Y;
            for (int row = 0; row <= s; row += 2)
            {
                int half = row / 2 * 2 + 1;
                // Треугольник остриём к направлению + короткий хвост
                Rectangle r = key switch
                {
                    KingCrabGripPlayer.Key.Up => new Rectangle(cx - half, cy - s / 2 + row - 2, half * 2, 2),
                    KingCrabGripPlayer.Key.Down => new Rectangle(cx - half, cy + s / 2 - row, half * 2, 2),
                    KingCrabGripPlayer.Key.Left => new Rectangle(cx - s / 2 + row - 2, cy - half, 2, half * 2),
                    _ => new Rectangle(cx + s / 2 - row, cy - half, 2, half * 2),
                };
                sb.Draw(px, r, new Rectangle(0, 0, 1, 1), color);
            }
            Rectangle tail = key switch
            {
                KingCrabGripPlayer.Key.Up => new Rectangle(cx - 2, cy + s / 2, 4, 5),
                KingCrabGripPlayer.Key.Down => new Rectangle(cx - 2, cy - s / 2 - 5, 4, 5),
                KingCrabGripPlayer.Key.Left => new Rectangle(cx + s / 2, cy - 2, 5, 4),
                _ => new Rectangle(cx - s / 2 - 5, cy - 2, 5, 4),
            };
            sb.Draw(px, tail, new Rectangle(0, 0, 1, 1), color);
        }

        private static void Fill(SpriteBatch sb, Rectangle r, Color c) => sb.Draw(TextureAssets.MagicPixel.Value, r, c);

        private static void Frame(SpriteBatch sb, Rectangle r, Color c, int t = 2)
        {
            Texture2D px = TextureAssets.MagicPixel.Value;
            sb.Draw(px, new Rectangle(r.X, r.Y, r.Width, t), c);
            sb.Draw(px, new Rectangle(r.X, r.Bottom - t, r.Width, t), c);
            sb.Draw(px, new Rectangle(r.X, r.Y, t, r.Height), c);
            sb.Draw(px, new Rectangle(r.Right - t, r.Y, t, r.Height), c);
        }
    }
}
