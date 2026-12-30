using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using SoADev.Common.Players;

namespace SoADev.Common.Systems.Fishing
{
    // Ходы рыбы и рывки удочкой. Считает только владелец поплавка; часы хода (AdvanceClocks)
    // тикают у всех, чтобы тени и прыжок шли плавно между пакетами
    public partial class FishingFight
    {
        // Рывок попал, если отклонился от нужной стороны не больше чем на ~56°, и считается
        // ошибкой, если ушёл в обратную
        private const float HitCos = 0.55f;
        private const float WrongCos = -0.3f;

        // Мышь возвращается после рывка: мах, начатый в первые тики хода, — не ошибка
        private const int ReturnGraceTicks = 16;

        // Время вышло, а рука уже ведёт куда надо — рыба ждёт конца маха
        private const int SwingGraceTicks = 24;
        private const float SwingGraceReach = 0.2f;

        private const int FirstTurnTicks = 45;
        private const int FeintExtraTicks = 14;
        public const int LeapDipTicks = 16;
        private const int LeapJerkFrom = 8;

        // Сколько сил отнимает рывок и на сколько он подтягивает рыбу
        private const int SharpDamage = 2;
        private const int LateDamage = 1;
        private const float SharpPull = 0.03f;
        private const float LatePull = 0.015f;
        private const int MinStamina = 2;

        // Жар лески. Рывок греет чуть-чуть, рывок не туда и на обманку — заметно; подмотка, пока
        // рыба рвётся, раскаляет леску секунды за полторы
        private const float JerkHeat = 0.03f;
        private const float WrongHeat = 0.12f;
        private const float GreedyHeat = 0.012f;
        private const float GreedyGainShare = 0.5f;
        private const float CoolRate = 0.004f;
        private const float CoolTired = 0.007f;
        private const float ReelSpeedWeight = 0.5f;
        private const int ReelClickTicks = 7;

        // Не поймал прыжок — рыба падает и отыгрывает часть лески; второй прыжок ближе
        private const float LeapMissProgress = 0.7f;
        private const float NextLeapProgress = 0.82f;
        private const float LeapMissHeat = 0.08f;

        // Оценка схватки: точный рывок — единица, запоздалый — LateGrade, прозёванный — ноль.
        // Проскальзывание прочной лески снижает всю оценку
        private const float LateGrade = 0.7f;
        private const float SlipGradePenalty = 0.75f;
        private const float CleanGrade = 0.72f;
        private const float MasterGrade = 0.9f;

        public FishMove Move { get; private set; }

        // Куда рвётся рыба: -1 — влево, 1 — вправо, 0 — вглубь. FeintSide — ложный бросок
        // перед настоящим
        public int PullSide { get; private set; }
        public int FeintSide { get; private set; }

        public int MoveTicks { get; private set; }
        public int MoveLength { get; private set; }
        public byte JerkCount { get; private set; }
        public int Stamina { get; private set; }
        public int StaminaMax { get; private set; }
        public bool Reeling { get; private set; }

        // Рыба только что рванулась: ответ сейчас — точный. Мах, начатый вовремя, остаётся точным
        public bool Sharp => Move == FishMove.Pull && (_jerk.Reach >= SwingGraceReach ? SwingStart : MoveTicks) <= SharpLimit;
        private int SharpLimit => (int)(_fish.SharpTicks * _rod.Sensitivity);

        // Доля времени на ответ, которая ещё осталась
        public float TimeLeft
        {
            get
            {
                float gone = PredatorBiting ? (PredatorTicks - PredatorBiteStart) / (float)(PredatorBiteEnd - PredatorBiteStart)
                    : Move == FishMove.Leap ? (MoveTicks - LeapJerkFrom) / (float)Math.Max(1, MoveLength - LeapJerkFrom)
                    : MoveTicks / (float)Math.Max(1, MoveLength);
                return 1f - MathHelper.Clamp(gone, 0f, 1f);
            }
        }

        // Куда сейчас надо дёрнуть; ноль — дёргать не надо
        public Vector2 WantedJerk
        {
            get
            {
                if (PredatorBiting)
                    return -Vector2.UnitY;
                return Move switch
                {
                    FishMove.Pull when PullSide != 0 => new Vector2(-PullSide, 0f),
                    FishMove.Pull or FishMove.Snag => -Vector2.UnitY,
                    FishMove.Leap when MoveTicks >= LeapJerkFrom => -Vector2.UnitY,
                    _ => Vector2.Zero,
                };
            }
        }

        // Куда и насколько рука уже увела мышь: мах ещё не засчитан, а удочка идёт за ним.
        // Знает только владелец
        public Vector2 HandPull => _jerk.Direction * _jerk.Reach;

        private readonly RodJerk _jerk = new();
        private Vector2 _askedJerk;
        private int _nextSide;
        private bool _repeated;
        private int _round;
        private int _leapsCaught;
        private float _gradeSum;
        private int _graded;
        private int _slips;
        private bool _redlined;

        private void StartMoves(Projectile bobber, Player player)
        {
            _jerk.Reset();
            _askedJerk = Vector2.Zero;
            _round = 0;
            _leapsCaught = 0;
            _gradeSum = 0f;
            _graded = 0;
            _slips = 0;
            _redlined = false;
            Reeling = false;
            RodLoad = 0.3f;
            StaminaMax = Stamina = _fish.Stamina;

            // Первый рывок — прочь от берега, перед ним пауза: рука только что подсекала
            StartTurn(bobber);
            PullSide = 0;
            FeintSide = 0;
            _nextSide = bobber.Center.X >= player.Center.X ? 1 : -1;
            MoveLength = FirstTurnTicks;
        }

        private void AdvanceClocks()
        {
            if (MoveTicks < ushort.MaxValue)
                MoveTicks++;
            if (PredatorTicks > 0 && PredatorTicks < PredatorBiteEnd)
                PredatorTicks++;
        }

        private void AdvanceMoves(Projectile bobber, Player player)
        {
            var fisher = player.GetModPlayer<FishingFightPlayer>();
            if (fisher.HandLost)
            {
                fisher.HandLost = false;
                _jerk.Reset();
            }

            // Рыба просит другого рывка — путь руки считается заново: мах, начатый чуть раньше
            // рыбы, засчитается, а хвост прошлого — нет
            Vector2 asked = WantedJerk;
            if (asked != _askedJerk)
                _jerk.Restart();
            _askedJerk = asked;

            bool jerked = _jerk.Read(out Vector2 jerk);
            jerk.Y *= player.gravDir;
            if (jerked)
            {
                JerkCount++;
                bobber.netUpdate = true;
            }
            Reeling = player.controlUseItem;

            switch (Move)
            {
                case FishMove.Turn:
                    WaitForPull(bobber, jerked, jerk);
                    break;
                case FishMove.Pull:
                    AnswerPull(bobber, player, jerked, jerk);
                    break;
                case FishMove.Tired:
                    ReelTired(bobber, player, jerked, jerk);
                    break;
                case FishMove.Snag:
                    LiftSnag(bobber, player, jerked, jerk);
                    break;
                case FishMove.Leap:
                    CatchLeap(bobber, player, jerked, jerk);
                    break;
            }

            RodLoad = Move switch
            {
                FishMove.Pull => 0.8f,
                FishMove.Snag => 1f,
                FishMove.Tired => Reeling ? 0.5f : 0.15f,
                FishMove.Leap => 0.35f,
                _ => 0.35f,
            };
        }

        private float ReelGain => 1f / (_fish.ReelSeconds * 60f) * (1f + (_rod.ReelSpeed - 1f) * ReelSpeedWeight);

        private void Warm(float heat) => Heat += heat / _rod.LineStrength;

        private static bool Hits(Vector2 jerk, Vector2 wanted) => Vector2.Dot(jerk, wanted) >= HitCos;

        // Тик хода, на котором рука пошла: долгий мах судят по началу, а не по концу
        private int SwingStart => Math.Max(0, MoveTicks - _jerk.Duration);

        // Сколько тиков ещё можно вести начатый мах, когда время хода уже вышло
        private bool Swinging(Player player, int overtime)
        {
            Vector2 hand = _jerk.Direction;
            hand.Y *= player.gravDir;
            return overtime < SwingGraceTicks && _jerk.Reach >= SwingGraceReach && Hits(hand, WantedJerk);
        }

        private void SetMove(Projectile bobber, FishMove move, int length)
        {
            Move = move;
            MoveTicks = 0;
            MoveLength = Math.Max(1, length);
            bobber.netUpdate = true;
        }

        // Передышка. Куда рыба рванёт дальше, решено уже здесь: обычно в другую сторону
        private void StartTurn(Projectile bobber)
        {
            int side = PullSide != 0 ? -PullSide : Main.rand.NextBool() ? 1 : -1;
            _repeated = PullSide != 0 && Main.rand.NextFloat() < _fish.RepeatChance;
            if (_repeated)
                side = PullSide;
            if (Move == FishMove.Pull && PullSide != 0 && Main.rand.NextFloat() < _fish.DiveChance)
                side = 0;

            _nextSide = side;
            FeintSide = side != 0 && Main.rand.NextFloat() < _fish.FeintChance ? -side : 0;
            SetMove(bobber, FishMove.Turn, _fish.TurnTicks + (FeintSide != 0 ? FeintExtraTicks : 0));
        }

        private void WaitForPull(Projectile bobber, bool jerked, Vector2 jerk)
        {
            Heat -= CoolRate;

            // Купился на обманку: удочка дёргает пустую леску
            if (jerked && FeintSide != 0 && Hits(jerk, new Vector2(-FeintSide, 0f)))
            {
                Warm(WrongHeat);
                Raise(bobber, FightEvent.Wrong);
                SoundEngine.PlaySound(SoundID.Item7 with { Volume = 0.6f, Pitch = -0.3f }, bobber.Center);
            }

            if (MoveTicks < MoveLength)
                return;

            PullSide = _nextSide;
            FeintSide = 0;
            SetMove(bobber, FishMove.Pull, (int)(_fish.PullTicks * _rod.Sensitivity));
            SoundEngine.PlaySound(SoundID.Splash with { Volume = 0.55f, Pitch = PullSide == 0 ? -0.4f : 0.2f }, bobber.Center);
        }

        private void AnswerPull(Projectile bobber, Player player, bool jerked, Vector2 jerk)
        {
            if (Reeling)
            {
                Progress = MathF.Min(0.99f, Progress + ReelGain * GreedyGainShare);
                Warm(GreedyHeat);
                ClickReel(player, tight: true);
            }
            else
                Heat -= CoolRate * 0.5f;

            Vector2 wanted = WantedJerk;
            if (jerked && Hits(jerk, wanted))
            {
                bool sharp = SwingStart <= SharpLimit;
                Stamina -= sharp ? SharpDamage : LateDamage;
                Progress = MathF.Min(0.99f, Progress + (sharp ? SharpPull : LatePull));
                Warm(JerkHeat);
                Judge(sharp ? 1f : LateGrade);
                ShowHit(bobber, player, sharp, sharp ? FightEvent.Sharp : FightEvent.Late);

                if (Stamina > 0)
                    StartTurn(bobber);
                else if (!StartSnag(bobber, player))
                    StartTired(bobber, player);
                return;
            }

            // Нырок и повтор в ту же сторону требуют вернуть руку — это не промах
            bool returning = SwingStart <= ReturnGraceTicks || PullSide == 0;
            if (jerked && !returning && Vector2.Dot(jerk, wanted) <= WrongCos)
            {
                Warm(WrongHeat);
                Raise(bobber, FightEvent.Wrong);
                SoundEngine.PlaySound(SoundID.Item7 with { Volume = 0.6f, Pitch = -0.3f }, bobber.Center);
            }

            if (MoveTicks < MoveLength || Swinging(player, MoveTicks - MoveLength))
                return;

            // Прозевал: рыба ушла с леской
            Progress -= _fish.RunLoss;
            Warm(_fish.MissHeat);
            Judge(0f);
            Raise(bobber, FightEvent.Missed);
            SoundEngine.PlaySound(SoundID.Splash with { Volume = 0.8f, Pitch = -0.2f }, bobber.Center);
            StartTurn(bobber);
        }

        private void StartTired(Projectile bobber, Player player)
        {
            Stamina = 0;
            SetMove(bobber, FishMove.Tired, (int)(_fish.TiredSeconds * 60f));
            SoundEngine.PlaySound(SoundID.SplashWeak with { Pitch = -0.3f }, bobber.Center);
            CallPredator(bobber, player);
        }

        private void ReelTired(Projectile bobber, Player player, bool jerked, Vector2 jerk)
        {
            Heat -= CoolTired;
            if (Reeling)
            {
                Progress += ReelGain;
                ClickReel(player, tight: false);
            }

            if (PredatorNear && UpdatePredator(bobber, player, jerked, jerk))
                return;

            if (Progress >= 1f)
            {
                StartLeap(bobber);
                return;
            }

            if (MoveTicks < MoveLength || PredatorNear)
                return;

            // Отдышалась, но сил уже меньше
            _round++;
            StaminaMax = Stamina = Math.Max(MinStamina, _fish.Stamina - _round);
            StartTurn(bobber);
        }

        private void StartLeap(Projectile bobber)
        {
            Progress = 1f;
            PredatorTicks = 0;
            SetMove(bobber, FishMove.Leap, LeapDipTicks + (int)(_fish.LeapTicks * _rod.Sensitivity));
        }

        private void CatchLeap(Projectile bobber, Player player, bool jerked, Vector2 jerk)
        {
            Heat -= CoolRate;
            if (MoveTicks == LeapDipTicks)
                SoundEngine.PlaySound(SoundID.Splash, bobber.Center);

            if (jerked && MoveTicks >= LeapJerkFrom && Hits(jerk, -Vector2.UnitY))
            {
                Judge(1f);
                ShowHit(bobber, player, sharp: true, FightEvent.LeapCaught);
                if (++_leapsCaught >= _fish.Leaps)
                {
                    End(bobber, player, landed: true, null);
                    return;
                }

                // Крупная рыба срывается с первого прыжка и уходит на второй
                FallBack(bobber, NextLeapProgress);
                return;
            }

            if (MoveTicks < MoveLength || Swinging(player, MoveTicks - MoveLength))
                return;

            Judge(0f);
            Raise(bobber, FightEvent.LeapMissed);
            Warm(LeapMissHeat);
            FallBack(bobber, LeapMissProgress);
        }

        private void FallBack(Projectile bobber, float progress)
        {
            Progress = progress;
            _round++;
            StaminaMax = Stamina = MinStamina;
            PullSide = 0;
            SoundEngine.PlaySound(SoundID.Splash with { Pitch = -0.2f }, bobber.Center);
            StartTurn(bobber);
        }

        private void ClickReel(Player player, bool tight)
        {
            if (_ticks % ReelClickTicks == 0)
                SoundEngine.PlaySound(SoundID.MenuTick with { Volume = tight ? 0.25f : 0.4f, Pitch = tight ? 0.5f : 0f }, player.Center);
        }

        // Точный рывок звенит; воду, искры и вспышку прибора рисуют по событию
        private void ShowHit(Projectile bobber, Player player, bool sharp, FightEvent what)
        {
            Raise(bobber, what);
            if (sharp)
                SoundEngine.PlaySound(SoundID.Item35 with { Volume = 0.35f, Pitch = 0.5f }, player.Center);
        }

        private void Judge(float grade)
        {
            _gradeSum += grade;
            _graded++;
        }

        private float Grade()
            => _gradeSum / Math.Max(1, _graded) * MathF.Pow(SlipGradePenalty, _slips);
    }
}
