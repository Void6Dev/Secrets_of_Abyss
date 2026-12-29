using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ModLoader;
using Terraria.UI;
using Terraria.UI.Chat;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // СХВАТКА ЗА КОРОНУ (King_crab.CrownSnatch.cs): клешня вцепилась в корону на голове игрока.
    // Перетягивание: король тянет всё время, каждое НАЖАТИЕ атаки отыгрывает своё, удержание не
    // считается. Дотянул до края — исход. Считает машина самого игрока, серверу уходит только исход.
    public class CrownClashPlayer : ModPlayer
    {
        private const float PressGain = 0.085f;
        // Столько нажатий в секунду держат ничью, пока король не разогнался; 6–7 в секунду выигрывают за ~2 с
        private const float EvenRateNormal = 3.4f;
        private const float EvenRateExpert = 4f;
        private const float EvenRateMaster = 4.7f;
        private const float FrenzyPull = 0.25f;     // разогнавшийся король сильнее
        private const int ReadTicks = 34;           // столько король только набирает силу: успеть понять, что жать
        private const int StallTicks = 170;         // дольше — тянет всё сильнее, ничьей не бывает
        private const int PressGapTicks = 4;        // чаще 15 раз в секунду — уже макрос
        private const float AllyHelp = 5f;          // урон союзников по королю: 1% его здоровья двигает на 5%
        private const int AfterTicks = 45;          // ждём ответа сервера; и повторно сразу не хватает
        private const int WonGraceTicks = 40;

        private bool _active;
        private float _tug;
        private int _ticks, _sincePress, _after, _grace;
        private float _shown, _alpha, _pop;

        public bool Active => _active;
        public bool CanClash => !_active && _after <= 0;
        public float Shown => _shown;
        public float Alpha => _alpha;
        public float Pop => _pop;
        public int Ticks => _ticks;

        private static float EvenRate => Main.masterMode ? EvenRateMaster : Main.expertMode ? EvenRateExpert : EvenRateNormal;

        private King_crab Clash() => _after <= 0 && King_crab.FindCrownWar() is { } king && king.ClashHolder == Player.whoAmI ? king : null;

        public override void PreUpdate()
        {
            if (Player.whoAmI != Main.myPlayer)
                return;
            if (_after > 0)
                _after--;
            if (_grace > 0)
                _grace--;
            _pop *= 0.8f;

            King_crab king = Clash();
            _alpha = MathHelper.Clamp(_alpha + (king != null ? 0.2f : -0.12f), 0f, 1f);
            if (king == null)
            {
                _active = false;
                return;
            }
            if (!_active)
            {
                _active = true;
                _tug = _shown = 0.5f;
                _ticks = 0;
                _sincePress = PressGapTicks;
            }

            _ticks++;
            _sincePress++;
            float pull = EvenRate * PressGain / 60f * Math.Min(1f, _ticks / (float)ReadTicks)
                * (1f + FrenzyPull * king.ClashFrenzy)
                * (1f + Math.Max(0, _ticks - StallTicks) / 120f)
                * (1f + 0.5f * (float)Math.Sin(_ticks * 0.17f)); // рывками, а не ровно
            _tug = MathHelper.Clamp(_tug - pull, 0f, 1f);
            _shown = MathHelper.Lerp(_shown, _tug, 0.35f);
            if (_tug <= 0f)
                Finish(king, won: false);
        }

        public override void SetControls()
        {
            if (!_active || Player.whoAmI != Main.myPlayer)
                return;
            bool pressed = PlayerInput.Triggers.JustPressed.MouseLeft && !Main.drawingPlayerChat;

            // Руки заняты короной: ни ходить, ни бить, ни бросить её
            Player.controlLeft = Player.controlRight = Player.controlUp = Player.controlDown = false;
            Player.controlJump = Player.controlUseItem = Player.controlUseTile = false;
            Player.controlHook = Player.controlMount = Player.controlThrow = false;
            if (Player.dashDelay >= 0)
                Player.dashDelay = Math.Max(Player.dashDelay, 2);

            if (!pressed || _sincePress < PressGapTicks || Clash() is not { } king)
                return;
            _sincePress = 0;
            _pop = 1f;
            _tug = Math.Min(1f, _tug + PressGain);
            king.ClashPressFx(_tug);
            if (_tug >= 1f)
                Finish(king, won: true);
        }

        // Союзники бьют короля, пока он занят, — тянуть легче
        internal void AllyStrike(float lifeShare)
        {
            if (_active)
                _tug = Math.Min(0.99f, _tug + lifeShare * AllyHelp);
        }

        private void Finish(King_crab king, bool won)
        {
            _active = false; // до урона: в схватке игрок неуязвим
            _after = AfterTicks;
            _shown = won ? 1f : 0f;
            if (won)
                _grace = WonGraceTicks;
            king.FinishClashLocal(Player, won);
        }

        // Стоит у клешни: ближе или дальше, смотря кто перетягивает. Скоростью, а не позицией — стены держат
        public override void PreUpdateMovement()
        {
            if (!_active || Clash() is not { } king)
                return;
            float goal = king.ClashStand(_shown).X + Main.rand.NextFloatDirection() * 1.5f;
            Player.velocity.X = MathHelper.Clamp(goal - Player.Center.X, -11f, 11f);
            Player.velocity.Y = Math.Max(Player.velocity.Y, 0f);
            Player.direction = -king.ClashSide;
            Player.fallStart = (int)(Player.position.Y / 16f);
        }

        // Чужой пузырь не должен решать схватку
        public override bool ImmuneTo(PlayerDeathReason damageSource, int cooldownCounter, bool dodgeable) => _active || _grace > 0;
    }

    // Над игроком: мышь с мигающей левой кнопкой (назначена другая — её имя) и перетягивание
    public class CrownClashHint : ModSystem
    {
        private const int BarWidth = 148;
        private const int BarHeight = 12;
        private const int IconPixel = 2;
        private const int BlinkTicks = 5; // с такой частотой и надо жать

        private static readonly Color Plate = new(10, 8, 18);
        private static readonly Color Edge = new(150, 132, 176);
        private static readonly Color Gold = new(255, 206, 96);
        private static readonly Color King = new(214, 48, 40);
        private static readonly Color MouseBody = new(226, 220, 236);
        private static readonly Color MouseDark = new(38, 30, 54);

        // # контур, o корпус, L левая кнопка
        private static readonly string[] Mouse =
        {
            "..#######..",
            ".#LLL#ooo#.",
            "#LLLL#oooo#",
            "#LLLL#oooo#",
            "#LLLL#oooo#",
            "#LLLL#oooo#",
            "###########",
            "#ooooooooo#",
            "#ooooooooo#",
            "#ooooooooo#",
            "#ooooooooo#",
            ".#ooooooo#.",
            "..#######..",
        };

        private static Asset<Texture2D> _crown;

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            int at = layers.FindIndex(l => l.Name == "Vanilla: Entity Health Bars");
            if (at < 0)
                return;
            layers.Insert(at + 1, new LegacyGameInterfaceLayer("SoADev: Crown Clash Hint", () =>
            {
                Draw(Main.spriteBatch);
                return true;
            }, InterfaceScaleType.Game));
        }

        private static void Draw(SpriteBatch sb)
        {
            if (Main.gameMenu || Main.LocalPlayer is not { active: true } me)
                return;
            CrownClashPlayer clash = me.GetModPlayer<CrownClashPlayer>();
            if (clash.Alpha > 0.01f)
                DrawAt(sb, me.Top - Main.screenPosition, clash, King_crab.FindCrownWar()?.ClashSide ?? 1,
                    PlayerInput.GenerateInputTag_ForCurrentGamemode(true, TriggerNames.MouseLeft));
        }

        // side — с какой стороны от короля игрок: красное на полосе там же, где король
        private static void DrawAt(SpriteBatch sb, Vector2 head, CrownClashPlayer clash, int side, string key)
        {
            float alpha = clash.Alpha;
            Vector2 shake = Main.rand.NextVector2Circular(2f, 2f) * clash.Pop;
            Vector2 anchor = (head + new Vector2(0f, -150f) + shake).Floor();

            DrawButton(sb, anchor, clash, alpha, key);

            Rectangle bar = new((int)anchor.X - BarWidth / 2, (int)anchor.Y + 40, BarWidth, BarHeight);
            Fill(sb, new Rectangle(bar.X - 4, bar.Y - 4, bar.Width + 8, bar.Height + 8), Plate * (0.7f * alpha));
            int king = (int)(BarWidth * (1f - clash.Shown)) / 2 * 2;
            int kingX = side > 0 ? bar.X : bar.Right - king;
            int mineX = side > 0 ? bar.X + king : bar.X;
            Fill(sb, new Rectangle(kingX, bar.Y, king, bar.Height), King * alpha);
            Fill(sb, new Rectangle(kingX, bar.Y, king, 4), Color.Lerp(King, Color.White, 0.3f) * alpha);
            Fill(sb, new Rectangle(mineX, bar.Y, BarWidth - king, bar.Height), Gold * alpha);
            Fill(sb, new Rectangle(mineX, bar.Y, BarWidth - king, 4), Color.Lerp(Gold, Color.White, 0.55f) * alpha);
            Frame(sb, new Rectangle(bar.X - 2, bar.Y - 2, bar.Width + 4, bar.Height + 4), Edge * alpha);

            _crown ??= ModContent.Request<Texture2D>("SoADev/Content/NPCs/Bosses/KingCrab/KingCrabCrownWorn", AssetRequestMode.ImmediateLoad);
            Texture2D tex = _crown.Value;
            float seam = side > 0 ? bar.X + king : bar.Right - king;
            sb.Draw(tex, new Vector2(seam, bar.Center.Y).Floor(), null, Color.White * alpha, 0f, tex.Size() / 2f, 1f, SpriteEffects.None, 0f);
        }

        private static void DrawButton(SpriteBatch sb, Vector2 anchor, CrownClashPlayer clash, float alpha, string key)
        {
            bool down = clash.Ticks / BlinkTicks % 2 == 0;
            if (PlayerInput.UsingGamepad || (!string.IsNullOrEmpty(key) && key != "Mouse1"))
            {
                var font = FontAssets.MouseText.Value;
                Vector2 size = ChatManager.GetStringSize(font, key, Vector2.One);
                ChatManager.DrawColorCodedStringWithShadow(sb, font, key, (anchor + new Vector2(-size.X / 2f, down ? 6f : 2f)).Floor(),
                    (down ? Color.White : Gold) * alpha, 0f, Vector2.Zero, Vector2.One);
                return;
            }

            int width = Mouse[0].Length * IconPixel;
            int left = (int)anchor.X - width / 2, top = (int)anchor.Y + (down ? 2 : 0);
            for (int y = 0; y < Mouse.Length; y++)
            {
                for (int x = 0; x < Mouse[y].Length; x++)
                {
                    char c = Mouse[y][x];
                    if (c == '.')
                        continue;
                    Color color = c == '#' ? MouseDark : c == 'o' ? MouseBody : down ? Gold : Color.Lerp(Gold, MouseBody, 0.65f);
                    Fill(sb, new Rectangle(left + x * IconPixel, top + y * IconPixel, IconPixel, IconPixel), color * alpha);
                }
            }
        }

        private static void Fill(SpriteBatch sb, Rectangle r, Color c)
            => sb.Draw(TextureAssets.MagicPixel.Value, r, new Rectangle(0, 0, 1, 1), c);

        private static void Frame(SpriteBatch sb, Rectangle r, Color c)
        {
            Fill(sb, new Rectangle(r.X, r.Y, r.Width, 2), c);
            Fill(sb, new Rectangle(r.X, r.Bottom - 2, r.Width, 2), c);
            Fill(sb, new Rectangle(r.X, r.Y, 2, r.Height), c);
            Fill(sb, new Rectangle(r.Right - 2, r.Y, 2, r.Height), c);
        }
    }
}
