using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Utils;

namespace SoADev.Common.Weapons
{
    // Поза рук оружия: какую позу оружие хочет показать в этом тике.
    // Углы — ванильный поворот руки для взгляда вправо: 0 — рука вниз, -π/2 — вперёд, -π — вверх,
    // положительные — назад. Зеркало под направление героя WeaponPose делает сам.
    // Вытяжение 0..1 → ванильные ступени (WeaponPose.StretchOf)
    public struct ArmPose
    {
        public float Front;
        public float Back;
        public float FrontStretch;
        public float BackStretch;
        public bool FrontOn;
        public bool BackOn;

        public static ArmPose Both(float front, float back, float frontStretch = 1f, float backStretch = 1f) => new()
        {
            Front = front, Back = back, FrontStretch = frontStretch, BackStretch = backStretch, FrontOn = true, BackOn = true,
        };

        public static ArmPose FrontOnly(float front, float stretch = 1f) => new()
        {
            Front = front, FrontStretch = stretch, FrontOn = true, Back = WeaponPose.RestArm, BackStretch = 1f,
        };
    }

    // Общая анимация оружия в руках. Всё оружие ставит руки только через Apply, поэтому одинаково:
    //  — вход: руки, которые в прошлый тик были свободны, поднимаются из опущенных за EnterTicks;
    //  — выход: оружие перестало ставить руки — они опускаются сами за ExitTicks (WeaponPoseSystem);
    //  — переход: Blend(ticks) — новая фаза или новый удар перетекает из показанной позы, а не прыгает;
    //  — догон: follow < 1 — показанная поза каждый тик догоняет цель на эту долю (мягкие стойки).
    // Apply возвращает показанную позу: от неё оружие и ставит свой спрайт в кисть, иначе на входе
    // и в переходах спрайт оторвётся от руки.
    // Фазы атаки считаются в тиках с минимумом длины (PhaseTicks/Phase): короткая атака не сжимает
    // подъём или замах до 2–3 тиков, которые читаются рывком. Кривые — SoAEasing
    public static class WeaponPose
    {
        public const float RestArm = 0f;
        public const int EnterTicks = 4;
        public const int ExitTicks = 7;
        // Сменили оружие, а руки ещё подняты прошлым: новая поза перетекает из старой
        public const int SwapBlendTicks = 4;
        // Оружие пропустило тик (снаряд сменился другим) — столько тиков руки держат позу, потом опускаются
        public const int HoldOverTicks = 1;

        // ---------- руки ----------

        // enterTicks — за сколько рука поднимается из опущенной. 1 — сразу: оружие, чья поза
        // сама начинается от опущенной руки (замах дубины), второй подъём поверх своего не нужен
        public static ArmPose Apply(Player player, in ArmPose target, float follow = 1f, int enterTicks = EnterTicks)
        {
            WeaponPosePlayer state = player.GetModPlayer<WeaponPosePlayer>();
            state.BeforeWeaponApply(player.HeldItem.type);
            ArmPose shown = state.Resolve(target, follow, enterTicks);
            Set(player, shown);
            return shown;
        }

        // Следующие ticks тиков поза перетекает из показанной сейчас в цель, по SmoothStep.
        // Звать в тик, когда цель прыгает: начало удара, смена фазы
        public static void Blend(Player player, int ticks) => player.GetModPlayer<WeaponPosePlayer>().StartBlend(ticks);

        internal static void Set(Player player, in ArmPose pose)
        {
            int dir = player.direction;
            if (pose.FrontOn)
                player.SetCompositeArmFront(true, StretchOf(pose.FrontStretch), HeldProjectiles.Mirror(pose.Front, dir));
            if (pose.BackOn)
                player.SetCompositeArmBack(true, StretchOf(pose.BackStretch), HeldProjectiles.Mirror(pose.Back, dir));
        }

        // Поворот руки в мире (как его ждёт GetFrontHandPosition) из угла для взгляда вправо
        public static float World(Player player, float rightFacing) => HeldProjectiles.Mirror(rightFacing, player.direction);

        // Кисть показанной передней руки. При перевёрнутой гравитации руки рисуются зеркально по вертикали
        // (SetCompositeArmFront), а GetFrontHandPosition об этом не знает
        public static Vector2 FrontHand(Player player, in ArmPose shown)
            => OnDrawnArm(player, player.GetFrontHandPosition(StretchOf(shown.FrontStretch), World(player, shown.Front)));

        public static Vector2 OnDrawnArm(Player player, Vector2 hand)
        {
            if (player.gravDir == -1f)
                hand.Y = 2f * player.MountedCenter.Y - hand.Y;
            return hand;
        }

        // Поворот руки, при котором она указывает на угол facing (0 — вперёд, вниз — положительный)
        public static float ArmToward(float facing) => facing - MathHelper.PiOver2;

        // Угол на точку без зеркала: X в сторону взгляда, вниз — положительный
        public static float Facing(Vector2 world, int direction) => MathF.Atan2(world.Y, world.X * direction);

        public static Player.CompositeArmStretchAmount StretchOf(float amount) => amount switch
        {
            > 0.875f => Player.CompositeArmStretchAmount.Full,
            > 0.625f => Player.CompositeArmStretchAmount.ThreeQuarters,
            > 0.375f => Player.CompositeArmStretchAmount.Quarter,
            _ => Player.CompositeArmStretchAmount.None,
        };

        // Угол руки к ближнему виду: вперёд-вверх — отрицательные, назад — не дальше π/2.
        // Так поднятие из опущенной руки идёт через перед, а не за спиной
        public static float Natural(float angle)
        {
            while (angle > MathHelper.PiOver2)
                angle -= MathHelper.TwoPi;
            while (angle <= -MathHelper.Pi * 1.5f)
                angle += MathHelper.TwoPi;
            return angle;
        }

        internal static float LerpAngle(float from, float to, float t) => from + MathHelper.WrapAngle(to - from) * t;

        // ---------- догон ----------

        // Пружина с критическим затуханием: значение догоняет цель без перелёта, а скорость меняется
        // плавно и тогда, когда цель прыгает (стойка сменилась бегом). Lerp-догон в такой момент дёргает.
        // omega — жёсткость за тик: 0.2 — мягко, 0.5 — быстро; больше 0.8 не ставить
        public static float Spring(float value, ref float velocity, float target, float omega)
        {
            velocity += omega * omega * (target - value) - 2f * omega * velocity;
            return value + velocity;
        }

        // ---------- фазы ----------

        // Длина фазы: доля использования, но не короче min тиков
        public static int PhaseTicks(int total, float share, int min) => Math.Max(min, (int)MathF.Round(total * share));

        // Прогресс фазы 0..1: elapsed — тиков с начала использования
        public static float Phase(float elapsed, float start, float length)
            => length <= 0f ? (elapsed >= start ? 1f : 0f) : MathHelper.Clamp((elapsed - start) / length, 0f, 1f);
    }

    // Состояние позы на каждом герое. Тик фиксируется при первом Apply в новом тике: повторные
    // вызовы в том же тике (подшаги extraUpdates, стойка и поверх неё удар) считаются от прошлого тика.
    // Goal — поза без входа и выхода (её догоняют и из неё перетекают), Current — показанная
    public class WeaponPosePlayer : ModPlayer
    {
        public ArmPose Current;
        private ArmPose _goal;
        private ArmPose _previousGoal;
        private ArmPose _blendFrom;
        private float _frontWeight;
        private float _backWeight;
        private float _previousFrontWeight;
        private float _previousBackWeight;
        private uint _tick = uint.MaxValue;
        private uint _appliedTick = uint.MaxValue;
        private uint _blendStart;
        private int _blendTicks;
        private ArmPose _lastTarget;
        private float _lastFollow = 1f;
        private int _lastEnterTicks = WeaponPose.EnterTicks;
        private int _heldType;
        private int _missedTicks;

        // Руки поставлены в этом тике (Apply или опускание), а не просто начат переход
        internal bool AppliedThisTick => _appliedTick == WeaponPoseSystem.Tick;
        internal bool Active => _frontWeight > 0f || _backWeight > 0f;

        private void Advance()
        {
            uint now = WeaponPoseSystem.Tick;
            if (_tick == now)
                return;
            // Пропущенный тик (сменили предмет, умер, руки отдали ванилле): руки уже опущены
            bool continuous = _tick != uint.MaxValue && now - _tick == 1;
            _previousGoal = _goal;
            _previousFrontWeight = continuous ? _frontWeight : 0f;
            _previousBackWeight = continuous ? _backWeight : 0f;
            _tick = now;
        }

        internal void StartBlend(int ticks)
        {
            bool applied = AppliedThisTick;
            Advance();
            _blendFrom = _previousGoal;
            _blendStart = WeaponPoseSystem.Tick;
            _blendTicks = Math.Max(0, ticks);
            // В этом тике руки уже поставлены (стойка раньше удара) — пересчитываем их с переходом,
            // чтобы порядок вызовов в тике не давал кадр без перехода
            if (applied)
                WeaponPose.Set(Player, Resolve(_lastTarget, _lastFollow, _lastEnterTicks));
        }

        internal ArmPose Resolve(in ArmPose target, float follow, int enterTicks = WeaponPose.EnterTicks)
        {
            Advance();
            _appliedTick = WeaponPoseSystem.Tick;
            _lastTarget = target;
            _lastFollow = follow;
            _lastEnterTicks = enterTicks;
            ArmPose goal = target;
            goal.Front = WeaponPose.Natural(goal.Front);
            goal.Back = WeaponPose.Natural(goal.Back);

            // Переход из позы, которая была в момент Blend
            if (_blendTicks > 0)
            {
                int age = (int)(WeaponPoseSystem.Tick - _blendStart) + 1;
                if (age <= _blendTicks)
                {
                    // Рука, которая ещё не была поднята, перетекать неоткуда: она поднимается из опущенной
                    ArmPose from = _blendFrom;
                    if (_previousFrontWeight <= 0f)
                    {
                        from.Front = goal.Front;
                        from.FrontStretch = goal.FrontStretch;
                    }
                    if (_previousBackWeight <= 0f)
                    {
                        from.Back = goal.Back;
                        from.BackStretch = goal.BackStretch;
                    }
                    goal = Mix(from, goal, SoAEasing.SmoothStep(age / (float)(_blendTicks + 1)));
                }
                else
                    _blendTicks = 0;
            }

            // Догон: каждая поднятая рука идёт от прошлой позы на долю follow
            if (follow < 1f)
            {
                ArmPose chased = Mix(_previousGoal, goal, follow);
                if (_previousFrontWeight > 0f)
                {
                    goal.Front = chased.Front;
                    goal.FrontStretch = chased.FrontStretch;
                }
                if (_previousBackWeight > 0f)
                {
                    goal.Back = chased.Back;
                    goal.BackStretch = chased.BackStretch;
                }
            }

            // Опускающаяся рука держит свой последний угол
            if (!target.FrontOn)
            {
                goal.Front = _previousGoal.Front;
                goal.FrontStretch = _previousGoal.FrontStretch;
            }
            if (!target.BackOn)
            {
                goal.Back = _previousGoal.Back;
                goal.BackStretch = _previousGoal.BackStretch;
            }

            _frontWeight = Step(_previousFrontWeight, target.FrontOn, enterTicks);
            _backWeight = Step(_previousBackWeight, target.BackOn, enterTicks);
            _goal = goal;

            float front = SoAEasing.SmoothStep(_frontWeight);
            float back = SoAEasing.SmoothStep(_backWeight);
            Current = new ArmPose
            {
                Front = MathHelper.Lerp(WeaponPose.RestArm, goal.Front, front),
                Back = MathHelper.Lerp(WeaponPose.RestArm, goal.Back, back),
                FrontStretch = MathHelper.Lerp(1f, goal.FrontStretch, front),
                BackStretch = MathHelper.Lerp(1f, goal.BackStretch, back),
                FrontOn = _frontWeight > 0f,
                BackOn = _backWeight > 0f,
            };
            return Current;
        }

        // Оружие ставит руки в этом тике
        internal void BeforeWeaponApply(int heldType)
        {
            if (_heldType != heldType && (_frontWeight > 0f || _backWeight > 0f) && _appliedTick != WeaponPoseSystem.Tick)
                StartBlend(WeaponPose.SwapBlendTicks);
            _heldType = heldType;
            _missedTicks = 0;
        }

        // Никто не поставил руки в этом тике: тик-другой держим позу (снаряд передаёт руки другому),
        // затем опускаем то, что ещё поднято
        internal void Release(Player player)
        {
            ArmPose target = ++_missedTicks <= WeaponPose.HoldOverTicks ? _lastTarget : default;
            WeaponPose.Set(player, Resolve(target, 1f));
        }

        private static float Step(float weight, bool on, int enterTicks)
            => on ? Math.Min(1f, weight + 1f / Math.Max(1, enterTicks)) : Math.Max(0f, weight - 1f / WeaponPose.ExitTicks);

        private static ArmPose Mix(in ArmPose a, in ArmPose b, float t) => new()
        {
            Front = WeaponPose.LerpAngle(a.Front, b.Front, t),
            Back = WeaponPose.LerpAngle(a.Back, b.Back, t),
            FrontStretch = MathHelper.Lerp(a.FrontStretch, b.FrontStretch, t),
            BackStretch = MathHelper.Lerp(a.BackStretch, b.BackStretch, t),
            FrontOn = b.FrontOn,
            BackOn = b.BackOn,
        };

        internal void Reset()
        {
            _frontWeight = _backWeight = 0f;
            _blendTicks = 0;
        }

        public override void OnRespawn() => Reset();
    }

    // Конец тика, все ИИ отработали: у кого оружие отпустило руки — опускаем их плавно.
    // Если руки уже поставил кто-то другой (ванильный предмет, другой мод) — не мешаем
    public class WeaponPoseSystem : ModSystem
    {
        // Свой счётчик тиков: Main.GameUpdateCount растёт посреди тика (после игроков, до конца
        // обновления), и руки, поставленные в HoldItem, выглядели бы поставленными в прошлом тике
        public static uint Tick { get; private set; }

        public override void PreUpdatePlayers() => Tick++;

        public override void PostUpdateEverything()
        {
            foreach (Player player in Main.ActivePlayers)
            {
                WeaponPosePlayer state = player.GetModPlayer<WeaponPosePlayer>();
                if (state.AppliedThisTick || !state.Active)
                    continue;
                if (player.dead || player.compositeFrontArm.enabled || player.compositeBackArm.enabled
                    || (player.itemAnimation > 0 && !player.HeldItem.noUseGraphic))
                {
                    state.Reset();
                    continue;
                }
                state.Release(player);
            }
        }
    }
}
