using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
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
        public const float OuterRadius = 224f;
        public const float LampRadius = 215f;
        public const float TrackRadius = 192f;
        public const float BowlRadius = 172f;
        public const float NumberRadius = 137f;
        public const float PocketRadius = 104f;
        public const float HubRadius = 54f;

        private const int OpenTicks = 26;         // дальше можно ставить; сборка колеса идёт ещё немного
        private const int CloseTicks = 16;
        public const int RimClosedAt = 36;        // обод сомкнулся
        private const int HubTicks = 14;
        private const int DealFrom = 5;           // раздача секторов из-под конуса
        private const int DealUntil = 32;
        private const float DealEnd = Sectors + DealSpan;
        private const float DealSpan = 5f;        // те же числа в GloveRoulette.fx
        private const float DealShift = 92f;
        private const int RimFrom = 18;
        private const int BurnLead = 20;          // выпавший сектор выгорает перед самым концом
        private const int PopTicks = 9;           // выбранный сектор выдвигается
        public const int ChipTicks = 14;          // фишка летит из руки на сектор
        private const int RollTicks = 124;        // от броска до первого удара о лунку
        private const int SettleTicks = 14;
        private const int LaunchTicks = 10;
        private const float DropStart = 0.58f;    // доля качения, с которой шарик сходит с дорожки
        private const float RollTurns = 4.2f;
        private const float RollFade = 2.5f;
        private const float RotorSpeed = 0.062f;  // рад/тик
        private const int FastForward = 3;
        private const float LampSpeed = 0.16f;    // бег огней по гирлянде, ламп в тик
        private const float LampSpinSpeed = 0.55f;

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

        private readonly int[] _bouncePattern = new int[3];

        private static int SpinTicks => ChipTicks + RollTicks + HopTicks[0] + HopTicks[1] + SettleTicks;

        private readonly Player _owner;
        private int _lastDiamond;
        private int _lastContact;
        private float _clock;
        private int _popped = -1;
        private int _popClock;
        private float _pointer;

        public GloveRoulette(Player owner) => _owner = owner;

        public GloveStage Stage { get; private set; }
        public float Timer => _clock;
        public int Hovered { get; set; } = -1;
        public int Bet { get; private set; } = -1;
        public int Result { get; private set; } = -1;
        public int Bounce { get; private set; }          // от какой выгоревшей лунки отскочил, считая от выпавшей; 0 — ни от какой
        public bool HubHovered { get; set; }             // курсор на середине: сбросить тузов
        public float Rotor { get; private set; }
        public float BallAngle { get; private set; }
        public float BallRadius { get; private set; }
        public float BallSpeed { get; private set; }     // рад/тик, в мире
        public float BallHop { get; private set; }       // 0..1 — высота прыжка над лунками
        public bool Skipping { get; set; }
        public int Age { get; private set; }             // тиков с начала ставки
        public float LampPhase { get; private set; }
        public bool Burst { get; private set; }          // в этот тик исход вырвался наружу
        public bool JustHopped { get; private set; }     // в этот тик шарик ударился о лунку
        public bool JustDeflected { get; private set; }  // … или о ромб на чаше
        public bool JustBurned { get; private set; }     // выпавшая лунка выгорела
        private int BurnAt => RevealTicks - HoldTicks - BurnLead;
        public bool ResultBurnt => Distance is >= 0 and <= 3 && SinceBurst >= BurnAt;

        public bool Active => Stage != GloveStage.Closed;
        public bool BallVisible => Stage == GloveStage.Spinning && _clock >= ChipTicks || Stage == GloveStage.Reveal;
        public bool Canceled => Result < 0;
        public int Distance => Result < 0 || Bet < 0 ? -1 : CircularDistance(Bet, Result);

        public bool Lost => Distance >= 5;
        // Проигранное колесо разваливается: вместо складывания летят осколки (GloveParticles)
        public bool Broken => Stage == GloveStage.Closing && Lost;

        // Сектор, от которого колесо сейчас показывает цену расстояния
        public int Focus => Bet >= 0 ? Bet : Hovered;

        // После того как шарик замер, всё на миг стихает — и только потом исход
        public int HoldTicks => Distance switch { 0 => 12, 4 => 0, >= 5 => 9, _ => 4 };
        public float SinceBurst => Stage switch
        {
            GloveStage.Reveal => Math.Max(0f, _clock - HoldTicks),
            GloveStage.Closing => Math.Max(0f, _clock + RevealTicks - HoldTicks),
            _ => 0f,
        };

        // Сборка колеса: конус раскрывается, сектора раздаются по одному, обод смыкается сверху вниз
        public float HubOpen => SoAEasing.BackOut(MathHelper.Clamp(Age / (float)HubTicks, 0f, 1f), 1.4f);
        public float Deal => DealEnd * MathHelper.Clamp((Age - DealFrom) / (float)(DealUntil - DealFrom), 0f, 1f);
        public float RimOpen => SoAEasing.QuadIn(MathHelper.Clamp((Age - RimFrom) / (float)(RimClosedAt - RimFrom), 0f, 1f));

        // Насколько сектор ещё не доехал до места, px; больше PocketRadius - HubRadius — его не видно
        public float DealOffset(int sector)
        {
            float x = MathHelper.Clamp((Deal - sector) / DealSpan, 0f, 1f);
            return (1f - SoAEasing.BackOut(x, 1.5f)) * DealShift;
        }

        // 0..1+ — выбранный сектор приподнят наружу; Pointer — мировой угол стрелки, она догоняет его по кругу
        public float Pop => Focus < 0 ? 0f : SoAEasing.BackOut(MathHelper.Clamp(_popClock / (float)PopTicks, 0f, 1f), 2.4f);
        public float Pointer => Rotor + _pointer;

        // 0..1 — шарик вот-вот ляжет
        public float Tension
        {
            get
            {
                if (Stage == GloveStage.Reveal)
                    return _clock < HoldTicks ? 1f : Math.Max(0f, 1f - SinceBurst / 8f);
                if (Stage != GloveStage.Spinning)
                    return 0f;
                float from = ChipTicks + RollTicks * 0.62f;
                return SoAEasing.SmoothStep(MathHelper.Clamp((_clock - from) / (ChipTicks + RollTicks - from), 0f, 1f));
            }
        }

        public static int CircularDistance(int a, int b)
        {
            int raw = Math.Abs(a - b);
            return Math.Min(raw, Sectors - raw);
        }

        // Мировой угол середины сектора при нынешнем повороте ротора
        public float SectorCenter(float sector) => Rotor - MathHelper.PiOver2 + sector * SectorAngle;

        // 0..1 размер: колесо собирается на месте, а складывается рывком в руку
        public float Scale => Stage switch
        {
            GloveStage.Closed => 0f,
            GloveStage.Closing => 1f - SoAEasing.CubicIn(MathHelper.Clamp(_clock / CloseTicks, 0f, 1f)),
            _ => 1f,
        };

        public int RevealTicks => Distance switch
        {
            0 => 104,
            <= 3 => 54,
            4 => 34,
            _ => 62,
        };

        public void Open()
        {
            Stage = GloveStage.Opening;
            _clock = 0f;
            Bet = Result = Hovered = -1;
            Bounce = 0;
            HubHovered = false;
            Skipping = false;
            Rotor = -2.4f;
            Age = 0;
            LampPhase = 0f;
            _popped = -1;
            _pointer = -MathHelper.PiOver2;
            Play(GloveSounds.Open);
            Play(GloveSounds.Deal);
        }

        public void Place(int bet, int result, int bounce = 0)
        {
            if (Stage is not (GloveStage.Opening or GloveStage.Choosing))
                return;
            Stage = GloveStage.Spinning;
            _clock = 0f;
            Rotor = 0f;
            Bet = bet;
            Result = result;
            Bounce = bounce;
            HubHovered = false;
            // Перед последней лункой шарик бьётся о выгоревшую
            _bouncePattern[0] = bounce + 2;
            _bouncePattern[1] = bounce;
            _lastContact = -1;
            UpdateBall();
            _lastDiamond = DiamondAt(BallAngle);
            Play(GloveSounds.Chip);
            StartRolling();
        }

        // Ставка снята: колесо складывается без исхода
        public void Cancel()
        {
            if (Stage is GloveStage.Closed or GloveStage.Closing)
                return;
            Bet = Result = Hovered = -1;
            StartClosing();
            Play(GloveSounds.Fold);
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

            Burst = JustHopped = JustDeflected = JustBurned = false;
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
            Age++;
            TickLook();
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
                    if (_clock == Math.Max(1, HoldTicks))
                    {
                        Burst = true;
                        OutcomeSound();
                    }
                    if (_clock == HoldTicks + BurnAt && ResultBurnt)
                        JustBurned = true;
                    float before = Rotor;
                    Rotor += RotorSpeed * 0.08f * Math.Max(0f, 1f - _clock / RevealTicks);
                    BallAngle += Rotor - before;
                    if (_clock >= RevealTicks)
                        StartClosing();
                    break;

                case GloveStage.Closing:
                    if (!Broken)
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

        // Гирлянда бежит, выбранный сектор выдвигается, стрелка догоняет его по короткой дуге
        private void TickLook()
        {
            if (Age == RimClosedAt)
                Play(GloveSounds.Lock);
            LampPhase += Stage == GloveStage.Spinning ? MathHelper.Lerp(LampSpinSpeed, 0f, Tension) : LampSpeed;

            if (_popped != Focus)
            {
                _popped = Focus;
                _popClock = 0;
            }
            _popClock++;
            if (Focus < 0)
                return;
            float target = SectorCenter(Focus) - Rotor;
            _pointer += MathHelper.WrapAngle(target - _pointer) * 0.34f;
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
            }
        }

        // Положение шарика — функция тика: сколько секторов ему осталось до своей лунки
        private void UpdateBall()
        {
            int[] pattern = Bounce != 0 ? _bouncePattern : HopPatterns[(Bet * 7 + Result * 5) % HopPatterns.Length];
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

        // Качение — одна петля, высота и громкость идут за скоростью шарика; смолкает на первом ударе о лунку
        private void StartRolling()
        {
            if (Main.dedServ)
                return;
            SoundEngine.PlaySound(GloveSounds.Roll, _owner.Center, sound =>
            {
                if (Main.gameMenu || Stage != GloveStage.Spinning || _clock >= ChipTicks + RollTicks)
                    return false;
                float speed = MathHelper.Clamp(Math.Abs(BallSpeed) / 0.4f, 0f, 1f);
                float on = MathHelper.Clamp((_clock - ChipTicks) / 8f, 0f, 1f);
                sound.Volume = on * (0.35f + 0.65f * speed);
                sound.Pitch = MathHelper.Lerp(-0.45f, 0.3f, speed) + (Skipping ? 0.2f : 0f);
                return true;
            });
        }

        private void BallSounds()
        {
            float t = _clock - ChipTicks;
            if (t < 0f)
                return;

            if (t < RollTicks)
            {
                // Щелчок у каждого ромба: частота сама падает вместе со скоростью. Сойдя с дорожки, шарик бьётся о них
                int diamond = DiamondAt(BallAngle);
                if (diamond == _lastDiamond)
                    return;
                _lastDiamond = diamond;
                float speed = MathHelper.Clamp(Math.Abs(BallSpeed) / 0.4f, 0f, 1f);
                bool onBowl = BallRadius < TrackRadius - 6f && t > LaunchTicks;
                if (onBowl)
                {
                    JustDeflected = true;
                    Play(GloveSounds.Deflect with { Pitch = MathHelper.Lerp(-0.1f, 0.35f, speed) });
                }
                else
                {
                    Play(GloveSounds.Tick with { Pitch = MathHelper.Lerp(-0.25f, 0.5f, speed), Volume = 0.3f });
                }
                return;
            }

            int contact = t < RollTicks + HopTicks[0] ? 0 : t < RollTicks + HopTicks[0] + HopTicks[1] ? 1 : 2;
            if (contact == _lastContact)
                return;
            _lastContact = contact;
            JustHopped = true;
            Play(contact < 2 ? GloveSounds.Hop with { Pitch = 0.2f - contact * 0.15f } : GloveSounds.Settle);
        }

        private void OutcomeSound()
        {
            Play(Distance switch
            {
                0 => GloveSounds.Jackpot,
                <= 3 => GloveSounds.Win with { Pitch = 0.12f - Distance * 0.08f, Volume = 0.95f - Distance * 0.12f },
                4 => GloveSounds.Miss,
                _ => GloveSounds.Crack,
            });
        }

        private void Play(SoundStyle style)
        {
            if (!Main.dedServ)
                SoundEngine.PlaySound(style, _owner.Center);
        }
    }
}
