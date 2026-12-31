using System;
using Microsoft.Xna.Framework;

namespace SoADev.Common.Graphics.Kelp
{
    // Кто живёт в Большой воде и кто в ней умер: косяки рыб, медузы, скаты и рёбра кита вдоль просеки.
    // Всё считается от времени и номера: ни памяти, ни сети
    public sealed partial class KelpForestRenderer
    {
        private const int Schools = 6, SchoolLeast = 7, SchoolMost = 15;
        private const int Jellies = 16;
        private const int Mantas = 3;
        private const float LifeMargin = 620f;             // точек плоскости мира за кадром: там живность и появляется

        private static readonly int[] SchoolSizes = { 0, 0, 1, 2, 2, 3 };       // номер глубины в GreatFishDepths
        private static readonly float[] MantaDepths = { 0.11f, 0.22f, 0.11f };
        private static readonly Vector3[] JellyLights = { new(0.24f, 0.09f, 0.24f), new(0.06f, 0.32f, 0.38f) };

        // Всё, что стоит и плавает между двумя рядами рощи
        private static void AddGreatLife(float from, float to)
        {
            bool Between(float p) => p >= from && p < to;

            for (int i = 0; i < GreatArchDepths.Length; i++)
            {
                float p = GreatArchDepths[i];
                if (Between(p))
                    AddMark(MarkArch + i, GreatFoot(p) + new Vector2(MathF.Round(GladeAt(p) * p), 0f), false, Color.White);
            }

            for (int i = 0; i < Mantas; i++)
                if (Between(MantaDepths[i]))
                    AddManta(i, MantaDepths[i]);
            for (int i = 0; i < Schools; i++)
                if (Between(GreatFishDepths[SchoolSizes[i]]))
                    AddSchool(i, SchoolSizes[i]);
            for (int i = 0; i < Jellies; i++)
                if (Between(GreatJellyDepths[i % GreatJellyDepths.Length]))
                    AddJelly(i, i % GreatJellyDepths.Length);
        }

        // Место того, кто плывёт со скоростью speed и заходит на новый круг далеко за кадром. В пикселях цели
        private static float Drift(int index, int salt, float p, float speed)
        {
            float range = TargetWidth / p + LifeMargin * 2f, at = KelpLayout.Hash01(index, GreatSeed + salt) * range * 3f + speed * _time - _greatX;
            return _greatMiddle + (Wrapped(at, range) - range / 2f) * p;
        }

        private static void AddMark(int mark, Vector2 at, bool mirrored, Color color)
        {
            Rectangle rect = MarkRect(mark);
            float left = mirrored ? GreatMarks[mark * 6 + 4] - rect.Width : -GreatMarks[mark * 6 + 4], top = -GreatMarks[mark * 6 + 5];
            Vector2 corner = new(SnapX(at.X + left), SnapY(at.Y + top)), size = new(rect.Width, rect.Height);
            if (corner.X > TargetWidth || corner.Y > TargetHeight || corner.X + size.X < 0f || corner.Y + size.Y < 0f)
                return;
            var texture = mirrored ? new Rectangle(rect.Right, rect.Y, -rect.Width, rect.Height) : rect;
            AddSprite(corner, corner + new Vector2(size.X, 0f), corner + size, corner + new Vector2(0f, size.Y), texture, color);
        }

        // Косяк: чечевица из рыб, каждая чуть гуляет на своём месте; весь косяк дышит и плавно ходит вверх-вниз
        private static void AddSchool(int index, int size)
        {
            float p = GreatFishDepths[size], hash = KelpLayout.Hash01(index, GreatSeed + 71), pace = 46f + 34f * hash;
            int way = KelpLayout.Hash01(index, GreatSeed + 72) < 0.5f ? -1 : 1, coat = (index + 1 & 1) * GreatFishDepths.Length;
            var middle = new Vector2(Drift(index, 70, p, pace * way), _horizon + _eye * p - (300f + 620f * hash + 130f * MathF.Sin(_time * 0.13f + index * 2f)) * p);
            float breath = 1f + 0.18f * MathF.Sin(_time * 0.3f + index);
            int count = (int)MathHelper.Lerp(SchoolLeast, SchoolMost, KelpLayout.Hash01(index, GreatSeed + 74));
            for (int i = 0; i < count; i++)
            {
                float angle = i * 2.39996f, reach = MathF.Sqrt((i + 0.5f) / count) * breath, own = KelpLayout.Hash01(i, GreatSeed + 73 + index);
                var place = new Vector2(MathF.Cos(angle) * 520f * reach + 26f * MathF.Sin(_time * 0.7f + own * 30f), MathF.Sin(angle) * 210f * reach + 16f * MathF.Sin(_time * 0.9f + own * 50f));
                place.Y += 0.10f * place.X * MathF.Sin(_time * 0.2f + index);
                int frame = (int)(_time * (8f + 3f * own) + own * LifeFrames) % LifeFrames;
                AddMark(MarkFish + (coat + size) * LifeFrames + frame, middle + place * p, way < 0, GreatColor(1f - 0.3f * own));
            }
        }

        // Медуза толчками идёт вверх и сносится течением; у дна и под сводом тает
        private static void AddJelly(int index, int size)
        {
            float p = GreatJellyDepths[size], hash = KelpLayout.Hash01(index, GreatSeed + 80), beat = _time * (0.42f + 0.16f * hash) + hash * 9f;
            float rise = beat * 26f + 9f * MathF.Sin(beat * MathF.Tau - 1.2f), up = Wrapped(rise + hash * 5000f, 1500f);
            float shown = Math.Clamp(Math.Min(up, 1500f - up) / 220f, 0f, 1f);
            var at = new Vector2(Drift(index, 81, p, 7f) + 22f * p * MathF.Sin(_time * 0.21f + index * 1.9f), _horizon + _eye * p - (120f + up) * p);
            int kind = index / GreatJellyDepths.Length & 1, frame = (int)(Wrapped(beat, 1f) * LifeFrames) % LifeFrames;
            AddHalo(at - new Vector2(0f, GreatJellySizes[size]), GreatJellySizes[size] * 1.3f, GreatLight(JellyLights[kind], 0.5f * shown));
            AddMark(MarkJelly + (kind * GreatJellyDepths.Length + size) * LifeFrames + frame, at, false, Color.White * shown);
        }

        private static void AddManta(int index, float p)
        {
            float hash = KelpLayout.Hash01(index, GreatSeed + 90);
            int size = p > 0.15f ? 1 : 0, frame = (int)(_time * 3.2f + hash * LifeFrames) % LifeFrames;
            var at = new Vector2(Drift(index, 91, p, (index & 1) == 0 ? 38f : -38f), _horizon + _eye * p - (760f + 420f * hash + 90f * MathF.Sin(_time * 0.17f + index)) * p);
            AddMark(MarkManta + size * LifeFrames + frame, at, (index & 1) == 1, Color.White);
        }
    }
}
