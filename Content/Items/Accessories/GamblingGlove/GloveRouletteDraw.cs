using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoA.Common.Config;
using SoA.Common.Graphics;
using SoA.Common.Utils;

namespace SoA.Content.Items.Accessories
{
    // Рисунок рулетки Перчатки азарта. Колесо — шейдер GloveRoulette.fx; цифры, значки, фишка и шарик — спрайты
    // поверх него: цифры всегда стоят прямо и не мылятся от поворота. Правило игры видно без слов: у сектора
    // под курсором лунки показывают, что выпадет на каком расстоянии, — корона, монеты, пусто, черепа.
    // Всё в пространстве мира на экране (InterfaceScaleType.Game) и на сетке арт-пикселя героя
    public class GloveRouletteDraw : ModSystem
    {
        private const int QuadSize = 480;                // с запасом на перелёт раскрытия
        private const int CellWidth = 40;                // клетка атласа GamblingGlove_Wheel
        private const int CellHeight = 36;
        private const float MouseReach = 320f;
        private const int LossShakeTicks = 18;
        private const float SweepSpeed = 0.32f;          // волна исхода, секторов в тик

        // Вторая строка атласа
        private const int IconCrown = 0;
        private const int IconSkull = 4;
        private const int IconSkullOpen = 5;
        private const int IconChip = 6;
        private const int IconBall = 7;
        private const int IconCoin = 8;
        private const int CoinFrames = 4;

        private const int CardWidth = 22;
        private const int CardHeight = 26;
        private static readonly int[] CardFlip = { 0, 1, 2, 3, 4, 3, 2, 1 };

        private const float CoinGravity = 0.26f;
        private const int CoinLife = 110;
        private const int MaxCoins = 160;

        // Палитра шейдера: 8 ступеней на материал, тень уходит в холод, свет — в тепло
        private static readonly uint[][] Ramps =
        {
            new uint[] { 0x2a1010, 0x5c2814, 0x8f4a16, 0xc4781e, 0xe8a633, 0xf9d35c, 0xfff2a6, 0xfffce6 }, // золото
            new uint[] { 0x12050c, 0x250a12, 0x3d1218, 0x561c1c, 0x702a20, 0x8e3f28, 0xb05c36, 0xd48a54 }, // красное дерево
            new uint[] { 0x1c0310, 0x3e0718, 0x660c20, 0x921428, 0xbd2234, 0xe2443f, 0xf77a5e, 0xffc09a }, // рубин
            new uint[] { 0x07060e, 0x0e0d1a, 0x171628, 0x222138, 0x31304c, 0x464766, 0x666a8a, 0x9aa2bc }, // чёрная эмаль
            new uint[] { 0x3a2a30, 0x6e5a5a, 0xa08c80, 0xc9b898, 0xe4d6bc, 0xf4ecd8, 0xfff6e2, 0xffffff }, // слоновая кость
        };

        private struct Coin
        {
            public Vector2 Position;
            public Vector2 Velocity;
            public int Age;
            public int Spin;
            public int Suit;      // -1 — монета, иначе карта этой масти
        }

        private static readonly List<Coin> Coins = new();
        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _atlas;
        private static Asset<Texture2D> _cards;
        private static Texture2D _palette;

        public static Texture2D Cards => _cards.Value;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/GloveRoulette", AssetRequestMode.ImmediateLoad);
            _atlas = Mod.Assets.Request<Texture2D>("Content/Items/Accessories/GamblingGlove/GamblingGlove_Wheel");
            _cards = Mod.Assets.Request<Texture2D>("Content/Items/Accessories/GamblingGlove/GamblingGlove_Cards");
        }

        public override void Unload()
        {
            Texture2D palette = _palette;
            _palette = null;
            if (palette != null)
                Main.QueueMainThreadAction(palette.Dispose);
        }

        private static Texture2D Palette
        {
            get
            {
                if (_palette is { IsDisposed: false })
                    return _palette;
                var pixels = new Color[Ramps.Length * 8];
                for (int i = 0; i < pixels.Length; i++)
                {
                    uint hex = Ramps[i / 8][i % 8];
                    pixels[i] = new Color((int)(hex >> 16), (int)(hex >> 8 & 255), (int)(hex & 255));
                }
                _palette = new Texture2D(Main.graphics.GraphicsDevice, 8, Ramps.Length);
                _palette.SetData(pixels);
                return _palette;
            }
        }

        // ---------- место на экране ----------

        // Колесо вокруг героя, но целиком на экране. Чётный сдвиг от угла спрайта — сетка арт-пикселей героя
        public static Vector2 WheelCenter(Player player)
        {
            Vector2 corner = (player.position - Main.screenPosition).Floor();
            Vector2 center = corner + new Vector2(10f, 20f);
            if (player.gravDir < 0f)
                center.Y = Main.screenHeight - center.Y;

            Vector2 half = new Vector2(Main.screenWidth, Main.screenHeight) * 0.5f;
            Vector2 view = half / Main.GameViewMatrix.Zoom;
            Vector2 room = Vector2.Max(view - new Vector2(GloveRoulette.OuterRadius + 8f), Vector2.Zero);
            Vector2 wanted = Vector2.Clamp(center, half - room, half + room);
            return player.whoAmI == Main.myPlayer ? center + Snap(wanted - center) : center;
        }

        private static Vector2 Snap(Vector2 offset) => new(MathF.Round(offset.X / 2f) * 2f, MathF.Round(offset.Y / 2f) * 2f);

        public static int SectorAtMouse(Player player, GloveRoulette wheel)
        {
            if (wheel.Scale < 0.6f)
                return -1;
            Vector2 toMouse = Main.MouseScreen - WheelCenter(player);
            float distance = toMouse.Length();
            if (distance < GloveRoulette.HubRadius || distance > MouseReach)
                return -1;
            float turn = MathHelper.WrapAngle(toMouse.ToRotation() - wheel.SectorCenter(0f)) / GloveRoulette.SectorAngle;
            return ((int)MathF.Round(turn) + GloveRoulette.Sectors) % GloveRoulette.Sectors;
        }

        // ---------- монеты ----------

        // Выигрыш сыплется из выпавшей лунки: чем ближе к ставке, тем больше
        public static void Payout(Player player, GloveRoulette wheel)
        {
            int count = wheel.Distance switch { 0 => 34, 1 => 18, 2 => 10, 3 => 5, _ => 0 };
            Vector2 from = WheelCenter(player) + wheel.SectorCenter(wheel.Result).ToRotationVector2() * GloveRoulette.PocketRadius;
            for (int i = 0; i < count; i++)
                Throw(from, new Vector2(Main.rand.NextFloat(-4.5f, 4.5f), Main.rand.NextFloat(-8f, -2.5f)), -1);
        }

        private static void Throw(Vector2 screen, Vector2 velocity, int suit)
        {
            if (Coins.Count < MaxCoins)
                Coins.Add(new Coin { Position = screen + Main.screenPosition, Velocity = velocity, Spin = Main.rand.Next(64), Suit = suit });
        }

        internal static void UpdateCoins()
        {
            if (Main.dedServ || Main.gameMenu)
                return;

            // Джекпот: бьёт фонтан со всего колеса, летят карты
            foreach (Player player in Main.ActivePlayers)
            {
                GloveRoulette wheel = player.GetModPlayer<GamblingGlovePlayer>().Roulette;
                if (wheel.Stage != GloveStage.Reveal || wheel.Distance != 0 || wheel.Timer > wheel.RevealTicks - 24f)
                    continue;
                Vector2 outward = Main.rand.NextFloat(MathHelper.TwoPi).ToRotationVector2();
                Vector2 from = WheelCenter(player) + outward * GloveRoulette.PocketRadius;
                int suit = Main.rand.NextBool(3) ? Main.rand.Next(4) : -1;
                Throw(from, outward * Main.rand.NextFloat(2f, 5f) - Vector2.UnitY * Main.rand.NextFloat(2f, 5f), suit);
            }

            for (int i = Coins.Count - 1; i >= 0; i--)
            {
                Coin coin = Coins[i];
                if (++coin.Age > CoinLife)
                {
                    Coins.RemoveAt(i);
                    continue;
                }
                bool card = coin.Suit >= 0;
                coin.Velocity.Y += card ? CoinGravity * 0.45f : CoinGravity;
                if (card)
                    coin.Velocity *= 0.975f;
                coin.Position += coin.Velocity;
                Coins[i] = coin;
            }
        }

        internal static void ClearCoins() => Coins.Clear();

        // ---------- рисунок ----------

        public static bool Needed
        {
            get
            {
                if (Coins.Count > 0)
                    return true;
                foreach (Player player in Main.ActivePlayers)
                {
                    if (player.GetModPlayer<GamblingGlovePlayer>().Betting)
                        return true;
                }
                return false;
            }
        }

        public static void Draw(SpriteBatch sb)
        {
            foreach (Player player in Main.ActivePlayers)
            {
                GamblingGlovePlayer glove = player.GetModPlayer<GamblingGlovePlayer>();
                if (glove.Betting)
                    DrawWheel(sb, player, glove.Roulette);
            }

            Begin(sb, SpriteSortMode.Deferred);
            foreach (Coin coin in Coins)
                DrawCoin(sb, coin);
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, null, null, null, null, Main.GameViewMatrix.ZoomMatrix);
        }

        // Закрывает открытый батч и начинает свой, точечный
        private static void Begin(SpriteBatch sb, SpriteSortMode mode)
        {
            sb.End();
            sb.Begin(mode, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullNone, null, Main.GameViewMatrix.ZoomMatrix);
        }

        private static void DrawWheel(SpriteBatch sb, Player player, GloveRoulette wheel)
        {
            Vector2 center = WheelCenter(player);
            int distance = wheel.Distance;
            bool decided = wheel.Stage == GloveStage.Reveal || wheel.Stage == GloveStage.Closing && distance >= 0;
            if (wheel.Stage == GloveStage.Reveal && distance >= 5 && wheel.Timer < LossShakeTicks)
            {
                float power = 8f * (1f - wheel.Timer / LossShakeTicks);
                center += Snap(new Vector2(MathF.Sin(wheel.Timer * 2.3f), MathF.Cos(wheel.Timer * 3.1f)) * power);
            }

            if (player.whoAmI == Main.myPlayer && !SoAClientConfig.ScreenFx)
            {
                Begin(sb, SpriteSortMode.Deferred);
                sb.Draw(SoAVfx.Quad, new Rectangle(0, 0, Main.screenWidth, Main.screenHeight),
                    Color.Black * (0.5f * MathHelper.Clamp(wheel.Scale, 0f, 1f)));
            }

            DrawDisc(sb, center, wheel, decided);

            Begin(sb, SpriteSortMode.Deferred);
            DrawPlates(sb, center, wheel, decided);
            DrawChip(sb, center, wheel);
            if (wheel.BallVisible)
                DrawBall(sb, center, wheel);
            DrawRuby(sb, player, wheel);
        }

        private static void DrawDisc(SpriteBatch sb, Vector2 center, GloveRoulette wheel, bool decided)
        {
            int distance = wheel.Distance;
            float time = wheel.Stage == GloveStage.Reveal ? wheel.Timer : wheel.RevealTicks;
            // Чем удачнее ставка, тем шире золото расходится по колесу; багрянец проигрыша берёт его всё
            float reach = distance switch { 0 => 7f, 1 => 2.45f, 2 => 1.45f, 3 => 0.5f, 4 => 0f, _ => 7f };
            float mood = !decided || distance == 4 ? 0f : distance <= 3 ? 1f : -1f;
            float pulse = wheel.Stage == GloveStage.Reveal && distance <= 3
                ? Math.Abs(MathF.Cos(wheel.Timer * 0.2f)) * (1f - wheel.Timer / wheel.RevealTicks) : 0f;

            float speed = wheel.Stage == GloveStage.Spinning ? Math.Abs(wheel.BallSpeed) : 0f;
            bool tail = wheel.BallVisible && speed > 0.05f && wheel.BallHop <= 0f;

            Begin(sb, SpriteSortMode.Immediate);
            EffectParameterCollection parameters = _effect.Value.Parameters;
            parameters["uSize"]?.SetValue((float)QuadSize);
            parameters["uScale"]?.SetValue(wheel.Scale);
            parameters["uRot"]?.SetValue(MathHelper.WrapAngle(wheel.Rotor));
            parameters["uBet"]?.SetValue((float)wheel.Focus);
            parameters["uHeat"]?.SetValue(wheel.Focus >= 0 ? 1f : 0f);
            parameters["uLift"]?.SetValue(1f);
            parameters["uResult"]?.SetValue((float)Math.Max(wheel.Result, 0));
            parameters["uMood"]?.SetValue(mood);
            parameters["uSweep"]?.SetValue(decided ? time * SweepSpeed : 0f);
            parameters["uReach"]?.SetValue(reach);
            parameters["uPulse"]?.SetValue(pulse);
            parameters["uBall"]?.SetValue(new Vector4(wheel.BallAngle, wheel.BallRadius / 2f,
                MathHelper.Clamp(speed * 6f, 0.05f, 2.2f) * Math.Sign(wheel.BallSpeed), tail ? MathHelper.Clamp(speed / 0.22f, 0f, 1f) : 0f));

            GraphicsDevice device = Main.graphics.GraphicsDevice;
            _effect.Value.CurrentTechnique.Passes["WheelPass"].Apply();
            device.Textures[1] = Palette;
            device.SamplerStates[1] = SamplerState.PointClamp;
            sb.Draw(SoAVfx.Quad, new Rectangle((int)center.X - QuadSize / 2, (int)center.Y - QuadSize / 2, QuadSize, QuadSize), Color.White);
            device.Textures[1] = null;
        }

        // Цифры и то, чего стоит каждая лунка
        private static void DrawPlates(SpriteBatch sb, Vector2 center, GloveRoulette wheel, bool decided)
        {
            if (wheel.Stage == GloveStage.Closing)
                return;
            bool jaws = (int)(wheel.Timer / 6f) % 2 == 0;
            for (int i = 0; i < GloveRoulette.Sectors; i++)
            {
                // Цифры вспыхивают по кругу, пока колесо раскрывается
                if (wheel.Stage == GloveStage.Opening && wheel.Timer < 12f + i)
                    continue;
                Vector2 outward = wheel.SectorCenter(i).ToRotationVector2();
                DrawCell(sb, i, 0, center + Snap(outward * GloveRoulette.NumberRadius), Color.White);

                if (wheel.Focus < 0 || wheel.Stage == GloveStage.Opening)
                    continue;
                int away = GloveRoulette.CircularDistance(i, wheel.Focus);
                if (decided && i == wheel.Result)
                    continue;   // здесь лежит шарик
                bool taken = decided && wheel.Distance >= 5 && GloveRoulette.CircularDistance(i, wheel.Result) < wheel.Timer * SweepSpeed;
                bool crowned = decided && wheel.Distance == 0 && GloveRoulette.CircularDistance(i, wheel.Result) < wheel.Timer * SweepSpeed;
                int icon = crowned ? IconCrown
                    : taken || away >= 5 ? (jaws && decided ? IconSkullOpen : IconSkull)
                    : away < 4 ? IconCrown + away : -1;
                if (icon >= 0)
                    DrawCell(sb, icon, 1, center + Snap(outward * GloveRoulette.PocketRadius), Color.White);
            }
        }

        // Фишка летит из руки по дуге и ложится на цифру, дальше едет вместе с ротором
        private static void DrawChip(SpriteBatch sb, Vector2 center, GloveRoulette wheel)
        {
            if (wheel.Bet < 0 || wheel.Stage == GloveStage.Closing)
                return;
            float flight = wheel.Stage == GloveStage.Spinning ? MathHelper.Clamp(wheel.Timer / GloveRoulette.ChipTicks, 0f, 1f) : 1f;
            Vector2 target = wheel.SectorCenter(wheel.Bet).ToRotationVector2() * GloveRoulette.NumberRadius;
            Vector2 at = target * MathHelper.Lerp(0.15f, 1f, SoAEasing.CubicOut(flight));
            float height = MathF.Sin(flight * MathHelper.Pi) * 34f;
            DrawCell(sb, IconChip, 1, center + Snap(at) + new Vector2(0f, 4f + Snap(new Vector2(height * 0.2f)).X), Color.Black * 0.45f);
            DrawCell(sb, IconChip, 1, center + Snap(at - new Vector2(0f, height)), Color.White);
        }

        private static void DrawBall(SpriteBatch sb, Vector2 center, GloveRoulette wheel)
        {
            Vector2 at = wheel.BallAngle.ToRotationVector2() * wheel.BallRadius;
            float height = wheel.BallHop * 14f;
            DrawCell(sb, IconBall, 1, center + Snap(at + new Vector2(2f, 4f + height * 0.4f)), Color.Black * 0.5f);
            DrawCell(sb, IconBall, 1, center + Snap(at - new Vector2(0f, height)), Color.White);
        }

        // Рубин на руке горит, пока держит время: крест из пикселей, дышит
        private static void DrawRuby(SpriteBatch sb, Player player, GloveRoulette wheel)
        {
            if (!player.compositeFrontArm.enabled)
                return;
            Vector2 hand = player.GetFrontHandPosition(player.compositeFrontArm.stretch, player.compositeFrontArm.rotation) - Main.screenPosition;
            if (player.gravDir < 0f)
                hand.Y = Main.screenHeight - hand.Y;
            Vector2 corner = (player.position - Main.screenPosition).Floor();
            hand = corner + Snap(hand - corner);

            int reach = 1 + (int)(1.5f + 1.5f * MathF.Sin(wheel.Timer * 0.16f));
            Color ruby = SoAVfx.Additive(new Color(255, 60, 90));
            for (int i = -reach; i <= reach; i++)
            {
                Color fade = ruby * (1f - Math.Abs(i) / (reach + 1f));
                sb.Draw(SoAVfx.Quad, new Rectangle((int)hand.X + i * 2, (int)hand.Y, 2, 2), fade);
                if (i != 0)
                    sb.Draw(SoAVfx.Quad, new Rectangle((int)hand.X, (int)hand.Y + i * 2, 2, 2), fade);
            }
            sb.Draw(SoAVfx.Quad, new Rectangle((int)hand.X, (int)hand.Y, 2, 2), Color.White);
        }

        private static void DrawCoin(SpriteBatch sb, Coin coin)
        {
            Vector2 at = Snap(coin.Position - Main.screenPosition);
            // Под конец мигает, а не тает
            if (coin.Age > CoinLife - 24 && coin.Age / 3 % 2 == 0)
                return;
            if (coin.Suit < 0)
            {
                DrawCell(sb, IconCoin + (coin.Age + coin.Spin) / 4 % CoinFrames, 1, at, Color.White);
                return;
            }
            Rectangle frame = CardFrame(coin.Suit, CardFlip[(coin.Age + coin.Spin) / 5 % CardFlip.Length]);
            sb.Draw(Cards, at - frame.Size() / 2f, frame, Color.White);
        }

        // Ширина карты по кадрам: лицом, в пол-оборота, ребром, рубашка в пол-оборота, рубашка
        public static Rectangle CardFrame(int suit, int frame) => new(frame * CardWidth, suit * CardHeight, CardWidth, CardHeight);

        private static void DrawCell(SpriteBatch sb, int column, int row, Vector2 at, Color color)
            => sb.Draw(_atlas.Value, at - new Vector2(CellWidth, CellHeight) / 2f,
                new Rectangle(column * CellWidth, row * CellHeight, CellWidth, CellHeight), color);
    }
}
