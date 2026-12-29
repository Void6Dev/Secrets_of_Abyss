using System;
using Microsoft.Xna.Framework;

namespace SoADev.Common.Graphics.Animation
{
    // Примитивы вторичного движения для процедурных ригов. Шаг — один игровой тик (60/с), поэтому
    // результат не зависит от частоты кадров: отрисовка только читает готовое состояние.
    // Ни Terraria, ни графика здесь не нужны: всё проверяется вне игры.

    // Пружина: Stiffness тянет к цели, Damping гасит скорость. Полуявный Эйлер устойчив, пока
    // stiffness < 2 * (2 - damping); все числа рига лежат на порядок ниже этой границы.
    public struct Spring1
    {
        public float Value;
        public float Velocity;

        public void Step(float target, float stiffness, float damping)
        {
            Velocity += (target - Value) * stiffness - Velocity * damping;
            Value += Velocity;
        }

        public void Limit(float max)
        {
            if (Value > max)
            {
                Value = max;
                Velocity = Math.Min(Velocity, 0f);
            }
            else if (Value < -max)
            {
                Value = -max;
                Velocity = Math.Max(Velocity, 0f);
            }
        }
    }

    public struct Spring2
    {
        public Vector2 Value;
        public Vector2 Velocity;

        public void Step(Vector2 target, float stiffness, float damping)
        {
            Velocity += (target - Value) * stiffness - Velocity * damping;
            Value += Velocity;
        }

        public void Limit(Vector2 max)
        {
            if (Math.Abs(Value.X) > max.X)
            {
                Value.X = Math.Sign(Value.X) * max.X;
                if (Velocity.X * Value.X > 0f)
                    Velocity.X = 0f;
            }
            if (Math.Abs(Value.Y) > max.Y)
            {
                Value.Y = Math.Sign(Value.Y) * max.Y;
                if (Velocity.Y * Value.Y > 0f)
                    Velocity.Y = 0f;
            }
        }
    }

    // Цепочка Верле: усики, плети водорослей. Узлов мало, память выделяется один раз
    public sealed class VerletChain
    {
        private const int ConstraintPasses = 2;

        private static Vector2 Rotate(Vector2 v, float angle)
        {
            float c = (float)Math.Cos(angle);
            float s = (float)Math.Sin(angle);
            return new Vector2(v.X * c - v.Y * s, v.X * s + v.Y * c);
        }

        private readonly Vector2[] _position;
        private readonly Vector2[] _previous;
        private readonly float _segment;

        public VerletChain(int nodes, float segment)
        {
            _position = new Vector2[nodes];
            _previous = new Vector2[nodes];
            _segment = segment;
        }

        public int Count => _position.Length;
        public Vector2 this[int index] => _position[index];

        public void Reset(Vector2 anchor, Vector2 direction)
        {
            for (int i = 0; i < _position.Length; i++)
                _position[i] = _previous[i] = anchor + direction * _segment * i;
        }

        // restDirection — куда цепочка стремится в покое; curl поворачивает его к кончику (рад на узел).
        // shape — сила этого стремления у корня; к кончику она спадает, и кончик болтается свободнее
        public void Step(Vector2 anchor, Vector2 restDirection, float curl, float shape, Vector2 gravity, float drag)
        {
            _position[0] = anchor;
            _previous[0] = anchor;

            for (int i = 1; i < _position.Length; i++)
            {
                Vector2 velocity = (_position[i] - _previous[i]) * drag;
                _previous[i] = _position[i];
                _position[i] += velocity + gravity;

                float along = i / (float)(_position.Length - 1);
                Vector2 goal = _position[i - 1] + Rotate(restDirection, curl * i) * _segment;
                _position[i] = Vector2.Lerp(_position[i], goal, shape * (1f - along * 0.8f));
            }

            for (int pass = 0; pass < ConstraintPasses; pass++)
            {
                for (int i = 1; i < _position.Length; i++)
                {
                    Vector2 delta = _position[i] - _position[i - 1];
                    float length = delta.Length();
                    if (length > 0.001f)
                        _position[i] = _position[i - 1] + delta * (_segment / length);
                }
            }
        }
    }
}
