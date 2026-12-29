using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Utils;

namespace SoADev.Content.Items.Accessories
{
    // Рисунок рулетки Перчатки азарта. Колесо, его осколки и свет из-за него — шейдер GloveRoulette.fx; цифры,
    // значки, фишка и шарик — спрайты поверх: цифры всегда стоят прямо и не мылятся от поворота. Правило игры
    // видно без слов: у сектора под курсором лунки показывают, сколько тузов и какого цвета даст такое расстояние,
    // где пусто и где черепа. Обугленные сектора закрыты. Середина светится, когда тузов можно сбросить.
    // Всё в пространстве мира на экране (InterfaceScaleType.Game) и на сетке арт-пикселя героя; место и размер
    // колеса — GloveView. Внутри колеса координаты от его центра: их сдвигает и ужимает матрица батча
    public class GloveRouletteDraw : ModSystem
    {
        private const int WheelQuad = 456;
        private const int HaloQuad = 960;
        private const int ShardQuad = 184;
        private const int CellWidth = 40;                // клетка атласа GamblingGlove_Wheel
        private const int CellHeight = 36;
        private const float MouseReach = 340f;
        private const float SweepSpeed = 0.32f;          // волна исхода, секторов в тик
        private const int SheenPeriod = 210;             // блик проходит по лаку раз в столько тиков
        private const float WholeWheel = -1f;

        // Вторая строка атласа
        private const int IconCrown = 0;
        private const int IconSkull = 4;
        private const int IconSkullOpen = 5;
        private const int IconChip = 6;
        private const int IconBall = 7;
        private const int IconCoin = 8;
        private const int CoinFrames = 4;

        // GamblingGlove_Hand: строки — красные и чёрные тузы от одного до четырёх, в пятом столбце фишка здоровья
        private const int HandHeartChip = 4;
        private const int ChipStep = 8;                  // стопка фишек, px

        private const int CardWidth = 22;
        private const int CardHeight = 26;

        private static readonly Vector3 GlowGold = new(1f, 0.72f, 0.26f);
        private static readonly Vector3 GlowCrimson = new(0.95f, 0.10f, 0.16f);
        private static readonly Color BurntNumber = new(84, 66, 72);
        private static readonly Vector3 GlowIdle = new(0.80f, 0.24f, 0.26f);

        // Палитра шейдера: 8 ступеней на материал, тень уходит в холод, свет — в тепло
        private static readonly uint[][] Ramps =
        {
            new uint[] { 0x2a1010, 0x5c2814, 0x8f4a16, 0xc4781e, 0xe8a633, 0xf9d35c, 0xfff2a6, 0xfffce6 }, // золото
            new uint[] { 0x12050c, 0x250a12, 0x3d1218, 0x561c1c, 0x702a20, 0x8e3f28, 0xb05c36, 0xd48a54 }, // красное дерево
            new uint[] { 0x1c0310, 0x3e0718, 0x660c20, 0x921428, 0xbd2234, 0xe2443f, 0xf77a5e, 0xffc09a }, // рубин
            new uint[] { 0x07060e, 0x0e0d1a, 0x171628, 0x222138, 0x31304c, 0x464766, 0x666a8a, 0x9aa2bc }, // чёрная эмаль
            new uint[] { 0x3a2a30, 0x6e5a5a, 0xa08c80, 0xc9b898, 0xe4d6bc, 0xf4ecd8, 0xfff6e2, 0xffffff }, // слоновая кость
            new uint[] { 0x1e0a10, 0x4a1a14, 0x86381a, 0xc87024, 0xf4ae3e, 0xffdc80, 0xfff5cc, 0xffffff }, // лампа
        };

        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _atlas;
        private static Asset<Texture2D> _cards;
        private static Asset<Texture2D> _hand;
        private static Texture2D _palette;

        public static Texture2D Cards => _cards.Value;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/GloveRoulette", AssetRequestMode.ImmediateLoad);
            _atlas = Mod.Assets.Request<Texture2D>("Content/Items/Accessories/GamblingGlove/GamblingGlove_Wheel");
            _cards = Mod.Assets.Request<Texture2D>("Content/Items/Accessories/GamblingGlove/GamblingGlove_Cards");
            _hand = Mod.Assets.Request<Texture2D>("Content/Items/Accessories/GamblingGlove/GamblingGlove_Hand");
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

        public static int SectorAtMouse(Player player, GloveRoulette wheel)
        {
            if (wheel.Stage == GloveStage.Opening && wheel.Deal < GloveRoulette.Sectors)
                return -1;
            Vector2 toMouse = (GloveView.Mouse - GloveView.WheelCenter(player)) / GloveView.Fit;
            float distance = toMouse.Length();
            if (distance < GloveRoulette.HubRadius || distance > MouseReach)
                return -1;
            float turn = MathHelper.WrapAngle(toMouse.ToRotation() - wheel.SectorCenter(0f)) / GloveRoulette.SectorAngle;
            int sector = ((int)MathF.Round(turn) + GloveRoulette.Sectors) % GloveRoulette.Sectors;
            return player.GetModPlayer<GamblingGlovePlayer>().Hand.IsBurnt(sector) ? -1 : sector;
        }

        public static bool MouseOverHub(Player player)
            => Vector2.Distance(GloveView.Mouse, GloveView.WheelCenter(player)) < GloveRoulette.HubRadius * GloveView.Fit;

        // ---------- рисунок ----------

        public static bool Needed
        {
            get
            {
                if (GloveParticles.Any)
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
            DrawThreats(sb);

            if (GloveParticles.AnyShards)
            {
                Begin(sb, SpriteSortMode.Immediate, Matrix.Identity);
                GloveParticles.DrawShards(sb);
                Main.graphics.GraphicsDevice.Textures[1] = null;
            }
            Begin(sb, SpriteSortMode.Deferred, Matrix.Identity);
            GloveParticles.Draw(sb);
            sb.End();
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, null, null, null, null, Main.GameViewMatrix.ZoomMatrix);
        }

        // Игра идёт, а колесо закрывает всё вокруг героя: снаряды врагов ещё раз поверх него
        private static void DrawThreats(SpriteBatch sb)
        {
            bool begun = false;
            foreach (Projectile projectile in Main.ActiveProjectiles)
            {
                if (!projectile.hostile || projectile.hide || !GloveSlowField.NearBet(projectile.Center, GloveRoulette.OuterRadius * GloveView.Fit))
                    continue;
                if (!begun)
                {
                    begun = true;
                    sb.End();
                    sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None,
                        Main.Rasterizer, null, Main.Transform);
                    Main.CurrentDrawnEntity = null;
                    Main.CurrentDrawnEntityShader = 0;
                }
                Main.instance.DrawProj(projectile.whoAmI);
            }
            Main.CurrentDrawnEntity = null;
            Main.CurrentDrawnEntityShader = 0;
        }

        // Закрывает открытый батч и начинает свой, точечный
        private static void Begin(SpriteBatch sb, SpriteSortMode mode, Matrix local)
        {
            sb.End();
            sb.Begin(mode, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullNone, null, local * Main.GameViewMatrix.ZoomMatrix);
        }

        private static void DrawWheel(SpriteBatch sb, Player player, GloveRoulette wheel)
        {
            Matrix local = Matrix.CreateScale(GloveView.Fit, GloveView.Fit, 1f)
                * Matrix.CreateTranslation(new Vector3(GloveView.WheelCenter(player) + Shake(wheel), 0f));
            Begin(sb, SpriteSortMode.Immediate, local);
            DrawHalo(sb, player, wheel);
            if (wheel.Broken)
                return;
            var glove = player.GetModPlayer<GamblingGlovePlayer>();
            NPC target = player.whoAmI == Main.myPlayer && wheel.Stage == GloveStage.Choosing ? glove.ThrowTarget : null;
            DrawDisc(sb, wheel, glove.Hand, target != null);
            Main.graphics.GraphicsDevice.Textures[1] = null;

            Begin(sb, SpriteSortMode.Deferred, local);
            DrawPlates(sb, wheel, glove);
            DrawChip(sb, player, wheel, glove.Stake);
            if (wheel.BallVisible)
                DrawBall(sb, wheel);
            Begin(sb, SpriteSortMode.Deferred, Matrix.Identity);
            DrawRuby(sb, player, wheel);
            if (target != null && wheel.HubHovered)
                DrawAim(sb, target, glove.Hand, wheel.Age);
        }

        // Кого ударят тузы: рука висит над целью и клюёт вниз по одному
        private static void DrawAim(SpriteBatch sb, NPC target, GloveHand hand, int age)
        {
            const int Gap = 24;
            Vector2 at = target.Top - Main.screenPosition - new Vector2((hand.Count - 1) * Gap / 2f, 30f);
            for (int i = 0; i < hand.Count; i++)
            {
                float dip = MathF.Max(0f, MathF.Sin(age * 0.16f - i * 0.8f)) * 8f;
                Rectangle source = CardFrame(hand.Suit(i), 0);
                sb.Draw(_cards.Value, GloveView.Snap(at + new Vector2(i * Gap, dip) - source.Size() / 2f), source, Color.White);
            }
        }

        // Выгоревшие сектора; выпавший чернеет ещё до того, как колесо сложится
        private static int Burnt(GloveRoulette wheel, GloveHand hand)
            => hand.BurntMask | (wheel.ResultBurnt ? 1 << wheel.Result : 0);

        // Удар исхода отдаётся в колесе: проигрыш трясёт дольше и сильнее
        private static Vector2 Shake(GloveRoulette wheel)
        {
            float since = wheel.SinceBurst;
            if (wheel.Stage != GloveStage.Reveal || since <= 0f)
                return Vector2.Zero;
            (float power, float ticks) = wheel.Distance switch { 0 => (8f, 16f), <= 3 => (3f, 8f), 4 => (0f, 1f), _ => (9f, 30f) };
            power *= Math.Max(0f, 1f - since / ticks);
            return GloveView.Snap(new Vector2(MathF.Sin(since * 2.3f), MathF.Cos(since * 3.1f)) * power);
        }

        // 1 в миг исхода, дальше гаснет за ticks
        private static float Burst(GloveRoulette wheel, float ticks)
            => wheel.SinceBurst <= 0f ? 0f : Math.Max(0f, 1f - wheel.SinceBurst / ticks);

        // ---------- шейдер ----------

        private static void DrawHalo(SpriteBatch sb, Player player, GloveRoulette wheel)
        {
            int distance = wheel.Distance;
            float since = wheel.SinceBurst;
            bool decided = since > 0f;
            bool won = decided && distance is >= 0 and <= 3;

            // Спокойный ободок, пока ждём; к развязке свет уходит; исход бьёт лучами
            float rays = wheel.RimOpen * 0.35f * (1f - wheel.Tension);
            float length = 26f;
            if (won)
            {
                float fade = Math.Min(1f, (wheel.RevealTicks - wheel.HoldTicks - since) / 12f + 1f);
                rays = MathHelper.Lerp(1.15f, 0.8f, MathHelper.Clamp(since / 20f, 0f, 1f)) * MathHelper.Clamp(fade, 0f, 1f);
                float full = distance switch { 0 => 128f, 1 => 86f, 2 => 66f, _ => 50f };
                length = full * SoAEasing.CubicOut(MathHelper.Clamp(since / 14f, 0f, 1f)) + 5f * MathF.Sin(since * 0.35f);
            }
            else if (decided && wheel.Lost)
            {
                rays = 0.9f * Burst(wheel, 30f);
                length = 60f;
            }
            else if (decided)
            {
                rays = 0f;
            }
            float fan = won && distance > 0 ? GloveRoulette.SectorAngle * (4f - distance) * 0.5f : 7f;

            // Кольцо: сборка, исход, схлопывание в руку
            Vector3 ring = Vector3.Zero;
            if (wheel.Age <= 16 && wheel.Stage != GloveStage.Closing)
                ring = new Vector3(10f + wheel.Age * 9f, 9f, 1f - wheel.Age / 17f);
            else if (wheel.Stage == GloveStage.Closing && !wheel.Broken)
                ring = new Vector3(GloveRoulette.OuterRadius * 0.5f * wheel.Scale + 5f, 5f, 0.9f);
            else if (decided && distance != 4 && since < 30f)
                ring = new Vector3(SoAEasing.CubicOut(since / 30f) * 226f, 26f * (1f - since / 34f), 1f - since / 30f);

            float dial = wheel.RimOpen * MathHelper.Clamp(wheel.Scale, 0f, 1f);
            float left = player.GetModPlayer<GamblingGlovePlayer>().ChoiceLeft;

            EffectParameterCollection parameters = _effect.Value.Parameters;
            parameters["uSize"]?.SetValue((float)HaloQuad);
            parameters["uScale"]?.SetValue(Math.Max(wheel.Scale, 0.01f));
            parameters["uPop"]?.SetValue(wheel.Stage == GloveStage.Closing ? 0f : wheel.Pop);
            parameters["uGlow"]?.SetValue(won ? GlowGold : decided && wheel.Lost ? GlowCrimson : GlowIdle);
            parameters["uRays"]?.SetValue(new Vector4(rays * wheel.Scale, length, wheel.Age * 0.012f, fan));
            parameters["uFan"]?.SetValue(MathHelper.WrapAngle(wheel.SectorCenter(Math.Max(wheel.Result, 0))));
            parameters["uRing"]?.SetValue(ring);
            parameters["uDial"]?.SetValue(new Vector3(left, wheel.Broken ? 0f : dial, MathHelper.WrapAngle(wheel.Pointer)));
            _effect.Value.CurrentTechnique.Passes["HaloPass"].Apply();
            sb.Draw(SoAVfx.Quad, new Rectangle(-HaloQuad / 2, -HaloQuad / 2, HaloQuad, HaloQuad), Color.White);
        }

        private static void DrawDisc(SpriteBatch sb, GloveRoulette wheel, GloveHand hand, bool canFold)
        {
            int distance = wheel.Distance;
            float since = wheel.SinceBurst;
            // Чем удачнее ставка, тем шире золото расходится по колесу; багрянец проигрыша берёт его всё
            float reach = distance switch { 0 => 7f, 1 => 2.45f, 2 => 1.45f, 3 => 0.5f, 4 => 7f, _ => 7f };
            float mood = since <= 0f || distance == 4 ? 0f : distance <= 3 ? 1f : -1f;
            bool revealing = wheel.Stage == GloveStage.Reveal;
            // Пока всё замерло, горит только выпавшая лунка
            float pulse = !revealing ? 0f : since <= 0f ? 0.8f
                : distance <= 3 ? Math.Abs(MathF.Cos(since * 0.2f)) * (1f - wheel.Timer / wheel.RevealTicks) : 0f;

            float speed = wheel.Stage == GloveStage.Spinning ? Math.Abs(wheel.BallSpeed) : 0f;
            bool tail = wheel.BallVisible && speed > 0.05f && wheel.BallHop <= 0f;
            float lamps = 1f - wheel.Tension;
            float flash = distance == 0 ? Burst(wheel, 14f) : Math.Max(0f, 1f - Math.Abs(wheel.Age - GloveRoulette.RimClosedAt - 2) / 6f);

            SetWheel(wheel.Rotor, WholeWheel, Vector2.Zero, 0f);
            EffectParameterCollection parameters = _effect.Value.Parameters;
            parameters["uSize"]?.SetValue((float)WheelQuad);
            parameters["uScale"]?.SetValue(wheel.Scale);
            parameters["uBet"]?.SetValue((float)wheel.Focus);
            parameters["uHeat"]?.SetValue(wheel.Focus >= 0 ? 1f : 0f);
            parameters["uPop"]?.SetValue(wheel.Pop);
            parameters["uResult"]?.SetValue((float)Math.Max(wheel.Result, 0));
            parameters["uMood"]?.SetValue(mood);
            parameters["uSweep"]?.SetValue(since * SweepSpeed);
            parameters["uReach"]?.SetValue(reach);
            parameters["uPulse"]?.SetValue(pulse);
            parameters["uBuild"]?.SetValue(new Vector3(wheel.HubOpen, wheel.Deal, wheel.RimOpen));
            parameters["uLamp"]?.SetValue(new Vector4(wheel.LampPhase % 48f, lamps, flash, wheel.BallVisible ? 1f : 0f));
            parameters["uSheen"]?.SetValue(wheel.Age % SheenPeriod * 5f - 130f);
            parameters["uCrack"]?.SetValue(wheel.Lost ? MathHelper.Clamp(since / 34f, 0f, 1f) : 0f);
            parameters["uBurnt"]?.SetValue((float)Burnt(wheel, hand));
            // Середина зовёт: дышит, пока есть кого бить, под курсором горит
            parameters["uTake"]?.SetValue(!canFold ? 0f : wheel.HubHovered ? 1f : 0.3f + 0.2f * MathF.Sin(wheel.Age * 0.1f));
            parameters["uBall"]?.SetValue(new Vector4(wheel.BallAngle, wheel.BallRadius / 2f,
                MathHelper.Clamp(speed * 6f, 0.05f, 2.2f) * Math.Sign(wheel.BallSpeed), tail ? MathHelper.Clamp(speed / 0.22f, 0f, 1f) : 0f));
            ApplyWheel();
            sb.Draw(SoAVfx.Quad, new Rectangle(-WheelQuad / 2, -WheelQuad / 2, WheelQuad, WheelQuad), Color.White);
        }

        // Осколок развалившегося колеса. origin — где его середина была в колесе, арт-px. Батч — Immediate
        internal static void DrawShard(SpriteBatch sb, Vector2 at, int piece, Vector2 origin, float turn, float rotor)
        {
            SetWheel(rotor, piece, origin, turn);
            EffectParameterCollection parameters = _effect.Value.Parameters;
            parameters["uSize"]?.SetValue((float)ShardQuad);
            parameters["uScale"]?.SetValue(1f);
            parameters["uBet"]?.SetValue(-1f);
            parameters["uPop"]?.SetValue(0f);
            parameters["uMood"]?.SetValue(-1f);
            parameters["uSweep"]?.SetValue(9f);
            parameters["uReach"]?.SetValue(7f);
            parameters["uPulse"]?.SetValue(0f);
            parameters["uBuild"]?.SetValue(new Vector3(1f, 40f, 1f));
            parameters["uLamp"]?.SetValue(Vector4.Zero);
            parameters["uSheen"]?.SetValue(999f);
            parameters["uCrack"]?.SetValue(0f);
            parameters["uBurnt"]?.SetValue(0f);
            parameters["uTake"]?.SetValue(0f);
            parameters["uBall"]?.SetValue(Vector4.Zero);
            ApplyWheel();
            Vector2 corner = GloveView.Snap(at) - new Vector2(ShardQuad / 2);
            sb.Draw(SoAVfx.Quad, new Rectangle((int)corner.X, (int)corner.Y, ShardQuad, ShardQuad), Color.White);
        }

        private static void SetWheel(float rotor, float piece, Vector2 origin, float turn)
        {
            EffectParameterCollection parameters = _effect.Value.Parameters;
            parameters["uRot"]?.SetValue(MathHelper.WrapAngle(rotor));
            parameters["uOnly"]?.SetValue(piece);
            parameters["uShard"]?.SetValue(new Vector4(origin, MathF.Cos(turn), MathF.Sin(turn)));
        }

        private static void ApplyWheel()
        {
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            _effect.Value.CurrentTechnique.Passes["WheelPass"].Apply();
            device.Textures[1] = Palette;
            device.SamplerStates[1] = SamplerState.PointClamp;
        }

        // ---------- спрайты ----------

        // Цифры и то, чего стоит каждая лунка
        private static void DrawPlates(SpriteBatch sb, GloveRoulette wheel, GamblingGlovePlayer glove)
        {
            if (wheel.Stage == GloveStage.Closing)
                return;
            float since = wheel.SinceBurst;
            int burnt = Burnt(wheel, glove.Hand);
            int color = GloveHand.IsRedSector(Math.Max(wheel.Focus, 0)) ? 0 : 1;
            bool jaws = (int)(wheel.Timer / 6f) % 2 == 0;
            for (int i = 0; i < GloveRoulette.Sectors; i++)
            {
                // Цифра едет вместе со своим сектором и появляется, когда выбралась из-под конуса
                float offset = wheel.DealOffset(i) - (i == wheel.Focus ? wheel.Pop * 5f : 0f);
                if (GloveRoulette.NumberRadius - offset < GloveRoulette.PocketRadius)
                    continue;
                Vector2 outward = wheel.SectorCenter(i).ToRotationVector2();
                DrawCell(sb, i, 0, GloveView.Snap(outward * (GloveRoulette.NumberRadius - offset)),
                    (burnt >> i & 1) != 0 ? BurntNumber : Color.White);

                if (wheel.Focus < 0 || wheel.Stage == GloveStage.Opening || wheel.Stage == GloveStage.Reveal && i == wheel.Result)
                    continue;   // в выпавшей лунке лежит шарик
                bool reached = since > 0f && GloveRoulette.CircularDistance(i, wheel.Result) < since * SweepSpeed;
                if ((burnt >> i & 1) != 0 && !(reached && wheel.Lost))
                    continue;   // сюда шарик не ляжет
                int away = GloveRoulette.CircularDistance(i, wheel.Focus);
                Vector2 pocket = GloveView.Snap(outward * (GloveRoulette.PocketRadius - offset));
                int aces = GloveHand.Worth(away, glove.Stake);
                if (reached && wheel.Distance == 0)
                    DrawCell(sb, IconCrown, 1, pocket, Color.White);
                else if (reached && wheel.Lost || away >= 5)
                    DrawCell(sb, jaws && reached ? IconSkullOpen : IconSkull, 1, pocket, Color.White);
                else if (aces > 0)
                    DrawCell(sb, aces - 1, color, pocket, Color.White, _hand.Value);
            }
        }

        // Стопка: снизу обычная фишка, сверху поставленное здоровье. Пока выбираешь — висит у курсора; потом летит из руки
        // по дуге, ложится на цифру и дальше едет вместе с ротором
        private static void DrawChip(SpriteBatch sb, Player player, GloveRoulette wheel, int stake)
        {
            if (wheel.Stage == GloveStage.Choosing && !wheel.HubHovered && player.whoAmI == Main.myPlayer)
            {
                Vector2 mouse = (GloveView.Mouse - GloveView.WheelCenter(player)) / GloveView.Fit;
                DrawStack(sb, GloveView.Snap(mouse + new Vector2(30f, 34f)), stake, Color.White);
                return;
            }
            if (wheel.Bet < 0 || wheel.Stage == GloveStage.Closing)
                return;
            float flight = wheel.Stage == GloveStage.Spinning ? MathHelper.Clamp(wheel.Timer / GloveRoulette.ChipTicks, 0f, 1f) : 1f;
            Vector2 target = wheel.SectorCenter(wheel.Bet).ToRotationVector2() * GloveRoulette.NumberRadius;
            Vector2 at = target * MathHelper.Lerp(0.15f, 1f, SoAEasing.CubicOut(flight));
            float height = MathF.Sin(flight * MathHelper.Pi) * 34f;
            DrawCell(sb, IconChip, 1, GloveView.Snap(at + new Vector2(0f, 4f + height * 0.2f)), Color.Black * 0.45f);
            DrawStack(sb, GloveView.Snap(at - new Vector2(0f, height)), stake, Color.White);
        }

        private static void DrawStack(SpriteBatch sb, Vector2 at, int stake, Color color)
        {
            DrawCell(sb, IconChip, 1, at, color);
            for (int i = 1; i <= stake; i++)
                DrawCell(sb, HandHeartChip, 0, at - new Vector2(0f, i * ChipStep), color, _hand.Value);
        }

        private static void DrawBall(SpriteBatch sb, GloveRoulette wheel)
        {
            Vector2 at = wheel.BallAngle.ToRotationVector2() * wheel.BallRadius;
            float height = wheel.BallHop * 14f;
            DrawCell(sb, IconBall, 1, GloveView.Snap(at + new Vector2(2f, 4f + height * 0.4f)), Color.Black * 0.5f);
            DrawCell(sb, IconBall, 1, GloveView.Snap(at - new Vector2(0f, height)), Color.White);
        }

        // Рубин на руке горит, пока раскрыто колесо: крест из пикселей, дышит. На раскрытии и в конце — вспышка
        private static void DrawRuby(SpriteBatch sb, Player player, GloveRoulette wheel)
        {
            if (!player.compositeFrontArm.enabled)
                return;
            Vector2 hand = player.GetFrontHandPosition(player.compositeFrontArm.stretch, player.compositeFrontArm.rotation) - Main.screenPosition;
            if (player.gravDir < 0f)
                hand.Y = GloveView.Half.Y * 2f - hand.Y;
            Vector2 corner = (player.position - Main.screenPosition).Floor();
            hand = corner + GloveView.Snap(hand - corner);

            int reach = 1 + (int)(1.5f + 1.5f * MathF.Sin(wheel.Age * 0.16f));
            if (wheel.Stage == GloveStage.Opening)
                reach += Math.Max(0, 12 - wheel.Age);
            else if (wheel.Stage == GloveStage.Closing)
                reach += (int)(wheel.Timer * 0.7f);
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

        internal static void DrawCoin(SpriteBatch sb, Vector2 at, int frame) => DrawCell(sb, IconCoin + frame % CoinFrames, 1, at, Color.White);

        // Ширина карты по кадрам: лицом, в пол-оборота, ребром, рубашка в пол-оборота, рубашка
        public static Rectangle CardFrame(int suit, int frame) => new(frame * CardWidth, suit * CardHeight, CardWidth, CardHeight);

        private static void DrawCell(SpriteBatch sb, int column, int row, Vector2 at, Color color, Texture2D sheet = null)
            => sb.Draw(sheet ?? _atlas.Value, at - new Vector2(CellWidth, CellHeight) / 2f,
                new Rectangle(column * CellWidth, row * CellHeight, CellWidth, CellHeight), color);
    }
}
