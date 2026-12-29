using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Systems.Fishing;
using SoADev.Common.Utils;
using SoADev.Common.Weapons;

namespace SoADev.Common.Players
{
    // Как удочка движется в руках. Две величины: Tilt — наклон удочки (радианы, плюс —
    // назад и вверх, к рыбаку) и Bend — изгиб кончика (-1..1, плюс — к рыбе, вниз; минус —
    // кончик отстаёт назад). Обе идут на пружинах, а события дают толчки:
    //  - замах: удочка уходит назад вслед за шкалой силы (FishingCastPlayer);
    //  - бросок: короткий подъём, хлёст вперёд, кончик отстаёт, потом перехлёстывает вперёд
    //    и дрожит, удочка пружиной встаёт в позу держания;
    //  - поплавок в воде: кончик чуть провисает под леской, поклёвка его подёргивает;
    //  - подсечка: рывок удочки назад, кончик гнётся к рыбе;
    //  - схватка: удочку поднимают по нагрузке (выше, когда подматывают уставшую рыбу), кончик
    //    гнётся; рыба рвётся — удочка клонится к ней; удочка идёт за рукой, рывок мышью её вскидывает;
    //  - вытащил — удочку вскидывают; сорвалась — кончик хлещет вверх, как отпущенный.
    // Считается у всех клиентов из синхронизированных данных схватки и поплавка
    public class FishingRodMotion : ModPlayer
    {
        // Длина броска в тиках: хлёст и удержание впереди. Поплавок вылетает в первый же тик
        // броска, поэтому хлёст начинается сразу с замаха и короткий — удочка успевает вперёд
        public const int CastTicks = 16;
        private const int CastWhipTicks = 5;
        private const float CastForward = -0.3f;
        private const float CastLag = 0.75f;
        private const float CastFling = 0.28f;

        private const float RestBend = 0.06f;
        // Изгиб в схватке: от лёгкого до FightBendMax на полной тяге, рывок рыбы гнёт до предела
        private const float FightBendBase = 0.12f;
        private const float FightBendMax = 0.7f;
        private const float LiftBase = 0.22f;
        private const float LiftSide = 0.14f;
        private const float HandLean = 0.32f;
        private const float DashNod = 0.14f;
        private const float DashBend = 0.3f;

        // Пружины: наклон почти без перелёта, кончик — упругий, с дрожью
        private const float TiltOmega = 0.25f;
        private const float TiltDamping = 0.8f;
        private const float BendOmega = 0.35f;
        private const float BendDamping = 0.3f;
        private const float WindUpOmega = 0.4f;

        // Поклёвка: первый клевок сильнее, дальше кончик подёргивается
        private const float BiteKick = 0.22f;
        private const float NibbleKick = 0.08f;
        private const int NibbleTicks = 16;

        public float Tilt { get; private set; }
        public float Bend { get; private set; }

        // Удочка в руках видна: замах, бросок или поплавок в воде
        public bool Active { get; private set; }

        // Хватка в покое относительно position (её запоминает держание, бросок встаёт в неё же)
        // и насколько кисть сдвинула рукоять от этой хватки (FishingRodPose)
        public Vector2? HoldOffset;
        public Vector2 GripShift;

        private float _tiltVelocity;
        private float _bendVelocity;
        private float _castFrom;
        private bool _wasCasting;
        private bool _flung;

        // Поклёвку, схватку и её исход сообщает поплавок (FishingFight)
        private bool _biting;
        private int _biteTicks;
        private bool _fighting;
        private float _load;
        private float _pullToward;
        private bool _dashing;
        private float _hand;

        public void Nibble(int biteTicks)
        {
            _biting = true;
            _biteTicks = biteTicks;
        }

        // hand — куда рука ведёт мышь: плюс — к рыбаку и вверх, минус — к рыбе
        public void Fight(float load, float pullToward, bool dashing, float hand)
        {
            _fighting = true;
            _load = MathF.Max(_load, load);
            _pullToward = pullToward;
            _dashing |= dashing;
            _hand = hand;
        }

        public void HookSet() => Kick(0.1f, 0.35f);
        public void Jerk() => Kick(0.15f, 0.42f);
        public void Landed() => Kick(0.13f, -0.2f);
        public void Lost() => Kick(-0.04f, -0.45f);

        private void Kick(float tilt, float bend)
        {
            _tiltVelocity += tilt;
            _bendVelocity += bend;
        }

        public bool Casting => Player.itemAnimation > 0 && FishingRodStats.IsRod(Player.HeldItem);

        public override void PostUpdate()
        {
            var caster = Player.GetModPlayer<FishingCastPlayer>();
            Active = FishingRodStats.IsRod(Player.HeldItem) && (caster.Charging || Casting || AnyBobber());

            if (!Active)
                Reset();
            else if (caster.Charging)
                FollowWindUp(caster);
            else if (Casting)
                Cast();
            else
                Settle();

            _wasCasting = Active && Casting;
            _biting = false;
            _fighting = false;
            _load = 0f;
            _dashing = false;
            _hand = 0f;
        }

        private void Reset()
        {
            GripShift = Vector2.Zero;
            Tilt = 0f;
            Bend = 0f;
            _tiltVelocity = 0f;
            _bendVelocity = 0f;
        }

        // Удочка догоняет замах, а не прыгает в него; крутящийся поплавок тянет кончик
        private void FollowWindUp(FishingCastPlayer caster)
        {
            Tilt = WeaponPose.Spring(Tilt, ref _tiltVelocity, caster.WindUpTarget, WindUpOmega);
            float tug = 0.12f * caster.Spin * MathF.Sin(caster.SpinAngle);
            Bend = Spring(Bend, ref _bendVelocity, 0.08f + tug, BendOmega, BendDamping);
        }

        // Бросок идёт по своим фазам, а не по пружине: хлёст из замаха, удержание впереди.
        // Скорости пишем, чтобы после броска пружины продолжили движение без рывка
        private void Cast()
        {
            int elapsed = Player.itemAnimationMax - Player.itemAnimation;
            if (!_wasCasting)
                _castFrom = Tilt;

            float whip = WeaponPose.Phase(elapsed + 1, 0, CastWhipTicks);
            _tiltVelocity = 0f;
            Tilt = MathHelper.Lerp(_castFrom, CastForward, SoAEasing.QuadIn(whip));

            // Кончик отстаёт на хлёсте и выстреливает вперёд, когда удочка встала
            if (whip < 1f)
            {
                Bend = -CastLag * MathF.Sin(MathF.PI * whip);
                _bendVelocity = 0f;
                _flung = false;
                return;
            }
            if (!_flung)
            {
                _bendVelocity = CastFling;
                _flung = true;
            }
            Bend = Spring(Bend, ref _bendVelocity, RestBend, BendOmega, BendDamping);
        }

        private void Settle()
        {
            float tiltTarget = 0f;
            float bendTarget = RestBend;

            if (_fighting)
            {
                tiltTarget = _load * (LiftBase + LiftSide * _pullToward) + HandLean * _hand;
                bendTarget = FightBendBase + (FightBendMax - FightBendBase) * _load;
                if (_dashing)
                {
                    tiltTarget -= DashNod;
                    bendTarget += DashBend;
                }
            }
            else if (_biting)
            {
                if (_biteTicks == 1)
                    _bendVelocity += BiteKick;
                else if (_biteTicks % NibbleTicks == 0)
                    _bendVelocity += NibbleKick;
            }

            Tilt = Spring(Tilt, ref _tiltVelocity, tiltTarget, TiltOmega, TiltDamping);
            Bend = MathHelper.Clamp(Spring(Bend, ref _bendVelocity, bendTarget, BendOmega, BendDamping), -1f, 1f);
        }

        // Пружина с затуханием damping (1 — без перелёта, меньше — с дрожью)
        private static float Spring(float value, ref float velocity, float target, float omega, float damping)
        {
            velocity += omega * omega * (target - value) - 2f * damping * omega * velocity;
            return value + velocity;
        }

        private bool AnyBobber()
        {
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (projectile.active && projectile.bobber && projectile.owner == Player.whoAmI)
                    return true;
            }
            return false;
        }
    }
}
