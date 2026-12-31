using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.GameInput;
using Terraria.ID;

namespace SoADev.Common.Systems.Telescope
{
    // Куда смотрит труба и насколько приближает. Без приближения край экрана — край неба. Ближе мышь ходит по
    // куску неба вокруг _base тем точнее, чем сильнее приближено, а у края экрана тащит этот кусок дальше;
    // сам он плывёт вместе со звёздами, иначе планета уходит из стекла за секунды.
    public partial class TelescopeView
    {
        // Кратно половине: пиксели фонариков и разлома остаются ровными
        private static readonly float[] Powers = { 1f, 1.5f, 2f, 3f, 4f, 6f, 8f, 12f };
        private const float ZoomEase = 0.17f;
        private const float EdgeFrom = 0.84f, EdgePush = 6f;    // с какой доли экрана тащит и сколько арт-пикселей стекла за тик
        private const float CatchBy = 60f;              // что ближе этого к середине, при приближении само встаёт в середину
        private const int Notch = 120, KeyEvery = 9;

        private static readonly Vector2 SkyMiddle = new(0f, (AimTop + AimLow) / 2f);
        private static readonly Vector2 SkyReach = new(AimWide, (AimLow - AimTop) / 2f);

        private static int _power, _wheel, _keyWait;
        private static float _zoom = 1f;
        private static Vector2 _base;                   // сдвиг куска неба от середины
        private static float _carried;                  // поворот неба в прошлый тик
        private static bool _carriedDay;

        // Мышь от середины экрана, -1..1
        private static Vector2 MouseOff
        {
            get
            {
                Vector2 half = new(PlayerInput.RealScreenWidth / 2f, PlayerInput.RealScreenHeight / 2f);
                return Vector2.Clamp((new Vector2(PlayerInput.MouseX, PlayerInput.MouseY) - half) / half, -Vector2.One, Vector2.One);
            }
        }

        private static Vector2 MouseAim
            => Vector2.Clamp(SkyMiddle + _base + MouseOff * SkyReach / _zoom, SkyMiddle - SkyReach, SkyMiddle + SkyReach);

        private static void ResetAim()
        {
            _power = _wheel = _keyWait = 0;
            _zoom = 1f;
            _base = Vector2.Zero;
            _aim = MouseAim;
        }

        private static void Magnify(int by)
        {
            int power = Math.Clamp(_power + by, 0, Powers.Length - 1);
            if (power == _power)
                return;
            if (power > _power && Nearest(CatchBy / _zoom, small: true) is { } sight)
                _base += (sight.At - MouseAim) * 0.6f;
            _power = power;
            SoundEngine.PlaySound(SoundID.MenuTick with { Pitch = -0.45f + power * 0.09f, Volume = 0.8f });
        }

        private static void ReadWheel()
        {
            PlayerInput.LockVanillaMouseScroll("SoADev/Telescope");
            _wheel += PlayerInput.ScrollWheelDelta;
            int notches = _wheel / Notch;
            _wheel -= notches * Notch;
            if (_open && notches != 0)
                Magnify(notches);
        }

        // Клавиши приближения мира у окуляра крутят трубу, а не мир
        public override void PostUpdateInput()
        {
            if (Main.dedServ || !Busy)
                return;
            TriggersSet keys = PlayerInput.Triggers.Current;
            int by = (keys.ViewZoomIn ? 1 : 0) - (keys.ViewZoomOut ? 1 : 0);
            keys.ViewZoomIn = keys.ViewZoomOut = false;
            if (by == 0)
                _keyWait = 0;
            else if (--_keyWait <= 0 && !SceneHush)
            {
                _keyWait = KeyEvery;
                Magnify(by);
            }
        }

        private static void EaseZoom()
        {
            float goal = Powers[_power], left = goal / _zoom;
            _zoom = MathF.Abs(left - 1f) < 0.004f ? goal : _zoom * MathF.Pow(left, ZoomEase);
        }

        private static float Edge(float off) => MathF.Sign(off) * Ramp(MathF.Abs(off), EdgeFrom, 1f);

        private static Vector2 Carry(Vector2 sky, float angle) => Pole + (sky - Pole).RotatedBy(angle);

        private static void UpdateAim()
        {
            ReadWheel();
            float was = _zoom, turn = Main.dayTime ? SunAngle : Turn;
            EaseZoom();
            Vector2 off = MouseOff;
            _base += off * SkyReach * (1f / was - 1f / _zoom);      // середина стекла при этом на месте

            float carried = turn - _carried;
            if (_power > 0)
            {
                // Перевели часы — небо прыгнуло, догонять его незачем
                if (_carriedDay == Main.dayTime && MathF.Abs(carried) < 0.02f)
                {
                    Vector2 at = MouseAim;
                    _base += Carry(at, carried) - at;
                    _aim = Carry(_aim, carried);
                }
                _base += new Vector2(Edge(off.X), Edge(off.Y)) * (EdgePush / _zoom);
            }
            _carried = turn;
            _carriedDay = Main.dayTime;

            Vector2 spare = SkyReach * (1f - 1f / MathF.Max(_zoom, Powers[_power]));
            _base = Vector2.Clamp(_base, -spare, spare);
            _aim = Vector2.Lerp(_aim, MouseAim, AimPull);
        }
    }
}
