using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoA.Common.Utils;

namespace SoA.Content.Items.Accessories
{
    public enum GloveStage : byte
    {
        Closed,
        Opening,    // колесо раскрывается из перчатки
        Choosing,   // игрок водит рукой по секторам
        Spinning,   // фишка легла, шарик катится и скачет по лункам
        Reveal,     // шарик лёг: волна исхода
        Closing,    // колесо складывается, сразу после — время идёт
    }

    // Одна ставка: стадии, поворот ротора и путь шарика. Исход известен заранее (его выбирает владелец),
    // движение считается от него и только по тикам, поэтому у всех клиентов шарик катится одинаково.
    // Рисунок — GloveRouletteDraw, последствия — GamblingGlovePlayer
    public class GloveRoulette
    {
        public const int Sectors = 12;
        public const float SectorAngle = MathHelper.TwoPi / Sectors;

        // Радиусы колеса в мировых px (в GloveRoulette.fx те же числа вдвое меньше — в арт-пикселях)
        public const float OuterRadius = 208f;
        public const float TrackRadius = 192f;
        public const float BowlRadius = 172f;
        public const float NumberRadius = 137f;
        public const float PocketRadius = 104f;
        public const float HubRadius = 54f;

        private const int OpenTicks = 26;
        private const int CloseTicks = 15;
        public const int ChipTicks = 14;          // фишка летит из руки на сектор
        private const int RollTicks = 124;        // от броска до первого удара о лунку
        private const int SettleTicks = 14;
        private const int LaunchTicks = 10;
        private const float DropStart = 0.58f;    // доля качения, с которой шарик сходит с дорожки
        private const float RollTurns = 4.2f;
        private const float RollFade = 2.5f;
        private const float RotorSpeed = 0.062f;  // рад/тик
        private const int FastForward = 3;

        private static readonly int[] HopTicks = { 17, 13 };
        private static readonly float[] HopHeights = { 30f, 17f };

        // Где шарик касается лунок перед последней, в секторах до неё: почти попал, проскочил, вернулся
        private static readonly int[][] HopPatterns =
        {
            new[] { 3, 1, 0 },
            new[] { 2, 1, 0 },
            new[] { 4, 2, 0 },
            new[] { 2, -1, 0 },
        };

        private static int SpinTicks => ChipTicks + RollTicks + HopTicks[0] + HopTicks[1] + SettleTicks;

        private readonly Player _owner;
        private int _lastDiamond;
        private int _lastContact;
        private float _clock;

        public GloveRoulette(Player owner) => _owner = owner;

        public GloveStage Stage { get; private set; }
        public float Timer => _clock;
        public int Hovered { get; set; } = -1;
        public int Bet { get; private set; } = -1;
        public int Result { get; private set; } = -1;
        public float Rotor { get; private set; }
        public float BallAngle { get; private set; }
        public float BallRadius { get; private set; }
        public float BallSpeed { get; private set; }     // рад/тик, в мире
        public float BallHop { get; private set; }       // 0..1 — высота прыжка над лунками
        public bool Skipping { get; set; }

        public bool Active => Stage != GloveStage.Closed;
        public bool BallVisible => Stage == GloveStage.Spinning && _clock >= ChipTicks || Stage == GloveStage.Reveal;
        public bool Canceled => Result < 0;
        public int Distance => Result < 0 || Bet < 0 ? -1 : CircularDistance(Bet, Result);

        // Сектор, от которого колесо сейчас показывает цену расстояния
        public int Focus => Bet >= 0 ? Bet : Hovered;

        public static int CircularDistance(int a, int b)
        {
            int raw = Math.Abs(a - b);
            return Math.Min(raw, Sectors - raw);
        }

        // Мировой угол середины сектора при нынешнем повороте ротора
        public float SectorCenter(float sector) => Rotor - MathHelper.PiOver2 + sector * SectorAngle;

        // 0..1 раскрытие: на входе чуть проскакивает, на выходе уходит в руку рывком
        public float Scale => Stage switch
        {
            GloveStage.Closed => 0f,
            GloveStage.Opening => SoAEasing.BackOut(MathHelper.Clamp(_clock / OpenTicks, 0f, 1f), 1.3f),
            GloveStage.Closing => 1f - SoAEasing.CubicIn(MathHelper.Clamp(_clock / CloseTicks, 0f, 1f)),
            _ => 1f,
        };

        public int RevealTicks => Distance switch
        {
            0 => 88,
            <= 3 => 50,
            4 => 34,
            _ => 64,
        };

        public void Open()
        {
            Stage = GloveStage.Opening;
            _clock = 0f;
            Bet = Result = Hovered = -1;
            Skipping = false;
            Rotor = -2.4f;
            Play(SoundID.Item30 with { Pitch = -0.55f, Volume = 0.8f });
            Play(SoundID.MenuOpen);
        }

        public void Place(int bet, int result)
        {
            if (Stage is not (GloveStage.Opening or GloveStage.Choosing))
                return;
            Stage = GloveStage.Spinning;
            _clock = 0f;
            Rotor = 0f;
            Bet = bet;
            Result = result;
            _lastContact = -1;
            UpdateBall();
            _lastDiamond = DiamondAt(BallAngle);
            Play(SoundID.Item37 with { Volume = 0.55f, Pitch = 0.2f });
        }

        // Ставка снята: колесо складывается без исхода
        public void Cancel()
        {
            if (Stage is GloveStage.Closed or GloveStage.Closing)
                return;
            Bet = Result = Hovered = -1;
            StartClosing();
            Play(SoundID.MenuClose);
        }

        public void Abort()
        {
            Stage = GloveStage.Closed;
            Bet = Result = Hovered = -1;
        }

        // Тик ставки. true — колесо только что сложилось, время снова идёт
        public bool Tick()
        {
            if (!Active)
                return false;

            int steps = Skipping && Stage is (GloveStage.Spinning or GloveStage.Reveal) ? FastForward : 1;
            for (int i = 0; i < steps; i++)
            {
                if (TickOnce())
                    return true;
            }
            return false;
        }

        private bool TickOnce()
        {
            _clock++;
            switch (Stage)
            {
                case GloveStage.Opening:
                    Rotor = -2.4f * (1f - SoAEasing.CubicOut(MathHelper.Clamp(_clock / OpenTicks, 0f, 1f)));
                    if (_clock >= OpenTicks)
                    {
                        Rotor = 0f;
                        Stage = GloveStage.Choosing;
                        _clock = 0f;
                    }
                    break;

                case GloveStage.Spinning:
                    TickSpin();
                    break;

                case GloveStage.Reveal:
                    float before = Rotor;
                    Rotor += RotorSpeed * 0.08f * Math.Max(0f, 1f - _clock / RevealTicks);
                    BallAngle += Rotor - before;
                    if (_clock >= RevealTicks)
                        StartClosing();
                    break;

                case GloveStage.Closing:
                    Rotor += 0.03f + _clock * 0.012f;
                    if (_clock >= CloseTicks)
                    {
                        Stage = GloveStage.Closed;
                        return true;
                    }
                    break;
            }
            return false;
        }

        private void StartClosing()
        {
            Stage = GloveStage.Closing;
            _clock = 0f;
        }

        private void TickSpin()
        {
            float done = MathHelper.Clamp(_clock / SpinTicks, 0f, 1f);
            float ramp = MathHelper.Clamp(_clock / 20f, 0f, 1f);
            Rotor += RotorSpeed * ramp * (0.08f + 0.92f * (1f - done));

            float before = BallAngle;
            UpdateBall();
            BallSpeed = MathHelper.WrapAngle(BallAngle - before);
            BallSounds();

            if (_clock >= SpinTicks)
            {
                Stage = GloveStage.Reveal;
                _clock = 0f;
                BallHop = 0f;
                RevealSound();
            }
        }

        // Положение шарика — функция тика: сколько секторов ему осталось до своей лунки
        private void UpdateBall()
        {
            int[] pattern = HopPatterns[(Bet * 7 + Result * 5) % HopPatterns.Length];
            float t = _clock - ChipTicks;
            float ahead;
            BallHop = 0f;

            if (t < RollTicks)
            {
                t = Math.Max(t, 0f);
                float x = t / RollTicks;
                float hopSpeed = Math.Abs(pattern[0] - pattern[1]) / (float)HopTicks[0];
                ahead = pattern[0] + hopSpeed * (RollTicks - t)
                    + RollTurns * Sectors * MathF.Pow(1f - x, RollFade);

                float fall = MathHelper.Clamp((x - DropStart) / (1f - DropStart), 0f, 1f);
                // Сходит с дорожки по спирали, у ромбов вздрагивает, в лунку падает
                BallRadius = fall < 0.6f
                    ? MathHelper.Lerp(TrackRadius, BowlRadius, SoAEasing.SmoothStep(fall / 0.6f))
                    : MathHelper.Lerp(BowlRadius, PocketRadius, SoAEasing.CubicIn((fall - 0.6f) / 0.4f));
                if (t < LaunchTicks)
                    BallRadius = MathHelper.Lerp(HubRadius, TrackRadius, SoAEasing.CubicOut(t / LaunchTicks));
            }
            else
            {
                t -= RollTicks;
                int hop = 0;
                while (hop < HopTicks.Length && t >= HopTicks[hop])
                    t -= HopTicks[hop++];

                if (hop < HopTicks.Length)
                {
                    float u = t / HopTicks[hop];
                    ahead = MathHelper.Lerp(pattern[hop], pattern[hop + 1], u);
                    BallHop = MathF.Sin(u * MathHelper.Pi) * HopHeights[hop] / HopHeights[0];
                    BallRadius = PocketRadius + MathF.Sin(u * MathHelper.Pi) * HopHeights[hop];
                }
                else
                {
                    // Последняя лунка: перекатывается от лопатки к лопатке и замирает
                    float calm = 1f - MathHelper.Clamp(t / SettleTicks, 0f, 1f);
                    ahead = MathF.Sin(t * 0.9f) * 0.22f * calm * calm;
                    BallRadius = PocketRadius;
                }
            }
            BallAngle = SectorCenter(Result + ahead);
        }

        // ---------- звук ----------

        private static int DiamondAt(float angle) => (int)MathF.Floor(angle / MathHelper.PiOver4);

        private void BallSounds()
        {
            float t = _clock - ChipTicks;
            if (_clock == ChipTicks)
                Play(SoundID.Tink with { Pitch = 0.5f, Volume = 0.6f });
            if (t < 0f)
                return;

            if (t < RollTicks)
            {
                // Щелчок у каждого ромба: частота сама падает вместе со скоростью
                int diamond = DiamondAt(BallAngle);
                if (diamond != _lastDiamond)
                {
                    _lastDiamond = diamond;
                    float speed = MathHelper.Clamp(Math.Abs(BallSpeed) / 0.4f, 0f, 1f);
                    Play(SoundID.MenuTick with { Pitch = MathHelper.Lerp(-0.25f, 0.7f, speed), Volume = 0.55f, MaxInstances = 4 });
                }
                return;
            }

            int contact = t < RollTicks + HopTicks[0] ? 0 : t < RollTicks + HopTicks[0] + HopTicks[1] ? 1 : 2;
            if (contact == _lastContact)
                return;
            _lastContact = contact;
            Play(SoundID.Tink with { Pitch = 0.75f - contact * 0.25f, Volume = 0.8f });
        }

        private void RevealSound()
        {
            switch (Distance)
            {
                case 0:
                    Play(SoundID.Item4);
                    Play(SoundID.Coins with { Volume = 1f });
                    break;
                case <= 3:
                    Play(SoundID.Coins with { Pitch = 0.1f });
                    break;
                case 4:
                    Play(SoundID.MenuClose);
                    break;
                default:
                    Play(SoundID.Shatter with { Pitch = -0.5f });
                    break;
            }
        }

        private void Play(SoundStyle style)
        {
            if (!Main.dedServ)
                SoundEngine.PlaySound(style, _owner.Center);
        }
    }
}
