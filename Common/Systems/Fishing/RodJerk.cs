using System;
using Microsoft.Xna.Framework;
using Terraria.GameInput;

namespace SoADev.Common.Systems.Fishing
{
    // Рывок удочкой — мах мышью в одну сторону. Годится и короткий щелчок кистью, и долгое
    // ведение на полсекунды и дольше: мах идёт, пока рука не остановилась и не повернула, и
    // засчитывается, как только курсор прошёл нужный путь. Быстрому хватает QuickReach высоты
    // экрана, медленному нужно больше (SlowReach), чтобы рывком не стала рука, которая просто
    // ползёт по столу. Меряем по экрану, а не по миру: зум и бег персонажа рывком не считаются.
    // Один мах — один рывок
    public class RodJerk
    {
        private const float QuickReach = 0.06f;
        private const float SlowReach = 0.1f;
        private const int QuickTicks = 6;
        private const int SlowTicks = 30;

        // Скорость руки усредняем: мышь на медленном ведении идёт неровными шагами
        private const int SmoothTicks = 4;
        private const float RestSpeed = 0.0012f;
        private const float StopShare = 0.2f;

        // Поворот: рука ушла назад на BackReach или резко свернула вбок
        private const float BackReach = 0.006f;
        private const float TurnCos = 0.35f;

        private readonly Vector2[] _trail = new Vector2[SmoothTicks + 1];
        private int _count;
        private Vector2 _start;
        private Vector2 _far;
        private int _age;
        private int _farAge;
        private bool _spent;
        private float _peakSpeed;
        private float _need = 1f;

        // Сколько тиков длится нынешний мах: рывок оценивают по его началу, а не по концу
        public int Duration => _age;

        // Мах ещё не засчитан: куда ушла рука и какую долю пути прошла
        public Vector2 Direction => _spent ? Vector2.Zero : Unit(_far - _start);
        public float Reach => _spent ? 0f : MathHelper.Clamp((_far - _start).Length() / _need, 0f, 1f);

        public void Reset()
        {
            _count = 0;
            Begin(Vector2.Zero, 0);
        }

        // Новый ход рыбы: рука может быть уже в пути, её путь считается заново с этого места
        public void Restart()
        {
            if (_count > 0)
                Begin(_trail[_count - 1], 0);
        }

        // Зовётся раз в тик. direction — единичный вектор на экране
        public bool Read(out Vector2 direction)
            => Read(new Vector2(PlayerInput.MouseX, PlayerInput.MouseY), PlayerInput.RealScreenHeight, out direction);

        public bool Read(Vector2 cursor, float screenHeight, out Vector2 direction)
        {
            direction = Vector2.Zero;
            screenHeight = Math.Max(1f, screenHeight);
            if (_count == 0)
                Begin(cursor, 0);
            Push(cursor);
            if (_count < 2)
                return false;

            Vector2 velocity = (cursor - _trail[0]) / (_count - 1);
            float pace = 0f;
            for (int i = 1; i < _count; i++)
                pace += Vector2.Distance(_trail[i], _trail[i - 1]) / (_count - 1);

            _age++;
            _farAge++;
            if (pace < screenHeight * RestSpeed || (_spent && pace < _peakSpeed * StopShare))
            {
                Begin(cursor, 0);
                return false;
            }

            Vector2 heading = Unit(_far - _start);
            float back = Vector2.Dot(_far - cursor, heading);
            if (back > screenHeight * BackReach)
                Begin(_far, _farAge);
            else if (heading != Vector2.Zero && velocity.Length() > pace * 0.6f && Vector2.Dot(Unit(velocity), heading) < TurnCos)
                Begin(_trail[0], _count - 1);

            if (Vector2.DistanceSquared(cursor, _start) > Vector2.DistanceSquared(_far, _start))
            {
                _far = cursor;
                _farAge = 0;
            }

            _need = screenHeight * MathHelper.Lerp(QuickReach, SlowReach,
                MathHelper.Clamp((_age - QuickTicks) / (float)(SlowTicks - QuickTicks), 0f, 1f));
            if (_spent)
            {
                _peakSpeed = Math.Max(_peakSpeed, pace);
                return false;
            }

            Vector2 moved = cursor - _start;
            if (moved.Length() < _need)
                return false;

            direction = Unit(moved);
            _spent = true;
            _peakSpeed = pace;
            return true;
        }

        private void Begin(Vector2 at, int age)
        {
            _start = _far = at;
            _age = _farAge = age;
            _spent = false;
            _peakSpeed = 0f;
        }

        private void Push(Vector2 cursor)
        {
            if (_count == _trail.Length)
            {
                Array.Copy(_trail, 1, _trail, 0, _trail.Length - 1);
                _count--;
            }
            _trail[_count++] = cursor;
        }

        private static Vector2 Unit(Vector2 v) => v.LengthSquared() < 0.01f ? Vector2.Zero : Vector2.Normalize(v);
    }
}
