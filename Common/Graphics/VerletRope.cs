using System;
using Microsoft.Xna.Framework;
using Terraria;
using SoADev.Common.Utils;

namespace SoADev.Common.Graphics
{
    // Верлет-верёвка с двумя закреплёнными концами для косметики: гарпун на верёвке, лассо, леска.
    // В отличие от Animation.VerletChain (висюльки с одним корнем — усы, водоросли) здесь оба
    // конца держит владелец, длина звена меняется на ходу (верёвка вытравливается и сматывается),
    // а у каждой точки своя среда: наполовину ушедшая под воду верёвка провисает в воздухе
    // и плавает под водой одновременно. Ложится на блоки, а не проходит сквозь них.
    // Только клиент; к игре не относится
    public sealed class VerletRope
    {
        public readonly Vector2[] Points;
        private readonly Vector2[] _previous;
        private readonly bool[] _wet;

        public int Count => Points.Length;
        public float SegmentLength;
        public bool CollideWithTiles;
        public bool Initialized { get; private set; }

        public VerletRope(int points, float segmentLength)
        {
            Points = new Vector2[Math.Max(2, points)];
            _previous = new Vector2[Points.Length];
            _wet = new bool[Points.Length];
            SegmentLength = segmentLength;
        }

        // Точка под водой (на прошлом шаге)
        public bool IsWet(int index) => _wet[index];

        // Прямая от from к to, без скорости
        public void Reset(Vector2 from, Vector2 to)
        {
            for (int i = 0; i < Points.Length; i++)
            {
                Points[i] = Vector2.Lerp(from, to, i / (float)(Points.Length - 1));
                _previous[i] = Points[i];
            }
            Initialized = true;
        }

        // Толчок точке: скорость в px за тик
        public void Push(int index, Vector2 velocity)
        {
            if (index > 0 && index < Points.Length - 1)
                _previous[index] -= velocity;
        }

        public void Step(Vector2 gravityAir, Vector2 gravityWater, float dampingAir, float dampingWater, int iterations,
            Vector2 first, Vector2 last)
        {
            int end = Points.Length - 1;
            for (int i = 1; i < end; i++)
            {
                _wet[i] = SoACombat.IsUnderLiquidSurface(Points[i]);
                Vector2 velocity = (Points[i] - _previous[i]) * (_wet[i] ? dampingWater : dampingAir);
                _previous[i] = Points[i];
                Points[i] += velocity + (_wet[i] ? gravityWater : gravityAir);
                if (CollideWithTiles)
                    KeepOutOfTiles(i);
            }

            for (int pass = 0; pass < iterations; pass++)
            {
                Points[0] = first;
                Points[end] = last;
                for (int i = 0; i < end; i++)
                {
                    Vector2 delta = Points[i + 1] - Points[i];
                    float length = delta.Length();
                    if (length < 0.0001f)
                        continue;
                    Vector2 correction = delta * ((length - SegmentLength) / length);
                    if (i == 0)
                        Points[1] -= correction;
                    else if (i + 1 == end)
                        Points[i] += correction;
                    else
                    {
                        Points[i] += correction * 0.5f;
                        Points[i + 1] -= correction * 0.5f;
                    }
                }
            }
            Points[0] = first;
            Points[end] = last;
            _previous[0] = first;
            _previous[end] = last;
            Initialized = true;
        }

        // Натянутая верёвка — струна: каждую точку тянет к прямой между концами. Скорость точек
        // остаётся, поэтому толчок поперёк звенит и затухает, а провисшая верёвка натягивается рывком.
        // Звать после Step
        public void PullTowardLine(float strength)
        {
            int end = Points.Length - 1;
            for (int i = 1; i < end; i++)
            {
                Vector2 target = Vector2.Lerp(Points[0], Points[end], i / (float)end);
                Points[i] += (target - Points[i]) * strength;
            }
        }

        // Точка в твёрдом блоке — откат сначала по Y (ложится на пол и скользит по нему), не помогло — целиком
        private void KeepOutOfTiles(int i)
        {
            if (!Solid(Points[i]))
                return;
            Vector2 slid = new(Points[i].X, _previous[i].Y);
            if (!Solid(slid))
            {
                Points[i] = slid;
                _previous[i].X = MathHelper.Lerp(_previous[i].X, Points[i].X, 0.4f); // трение о пол
                return;
            }
            Points[i] = _previous[i];
        }

        private static bool Solid(Vector2 p)
        {
            Point tile = p.ToTileCoordinates();
            return WorldGen.InWorld(tile.X, tile.Y, 2) && WorldGen.SolidTile(tile.X, tile.Y);
        }
    }
}
