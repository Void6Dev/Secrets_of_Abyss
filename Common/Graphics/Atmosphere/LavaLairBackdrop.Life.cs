using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria.GameContent;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Что на заднике живёт само: лавопады, жар в щелях, пузыри, капли с сосулек, дальние извержения, прыжок
    // молодого червя, искры. Всё считается от времени и номера, состояния нет: снимок камерой собирается
    // из кусков без швов, а пауза останавливает всё разом. Пара нет нарочно.
    // Что касается лавы, стоит на строке моря (OnSea) и едет с ней. Кадры — из ~/.cache/soa-art/lava_backdrop/anim.py
    public partial class LavaLairBackdrop
    {
        private const float SmokeDrift = 1.2f;                  // арт-пикселей в секунду
        private const int FoamFrames = 8, FoamRows = 14, FoamAbove = 4;     // FoamAbove — строк кадра над подножием
        private const float FoamRate = 7.5f;
        private const int Embers = 54, FallSparks = 9;
        private static readonly Color[] EmberTones = { new(255, 200, 100), new(247, 154, 69), new(216, 96, 42), new(144, 51, 37) };

        // Идёт ли сейчас редкое событие: в каждом отрезке period случается один раз, в случайный миг. turn — его номер
        private static bool Happens(int salt, float period, float length, float time, out int turn, out float age)
        {
            float clock = time / period + Roll(salt, 20);
            turn = (int)MathF.Floor(clock);
            age = (clock - turn) * period - Roll(turn, salt) * (period - length);
            return age >= 0f && age < length;
        }

        // Кадр по длительностям; после последнего — -1
        private static int FrameAt(float age, float[] holds)
        {
            for (int i = 0; i < holds.Length; i++)
                if ((age -= holds[i]) < 0f)
                    return i;
            return -1;
        }

        private static void Dot(SpriteBatch sb, float x, float y, float width, float height, Color color)
            => sb.Draw(TextureAssets.MagicPixel.Value, new Vector2(x, y), new Rectangle(0, 0, 1, 1), color, 0f, Vector2.Zero,
                new Vector2(width, height), SpriteEffects.None, 0f);

        #region Лавопады

        private readonly struct Fall
        {
            public readonly float Closeness;
            public readonly int Foot, Shift, Column, Width;     // Column — где тело струи на листе, сгустки сразу за ним
            public readonly float Speed;

            public Fall(int foot, int shift, int column, int width, float speed)
            {
                Closeness = SeaCloseness(foot);
                Foot = foot;
                Shift = shift;
                Column = column;
                Width = width;
                Speed = speed;
            }
        }

        private static readonly Fall[] FarFalls = { new(1, -438, 0, 10, 24f), new(1, 372, 0, 10, 28f) };
        private static readonly Fall BigFall = new(6, -304, 20, 17, 54f);
        private const float ClotSpeed = 1.75f;                  // сгустки обгоняют тело струи
        private const int BaseWidth = 104, BaseUp = 36, BaseFrames = 8;     // BaseUp — строк кадра над зеркалом
        private const float BaseRate = 12f;

        private static void DrawFall(SpriteBatch sb, Fall fall, View view, float top, float time)
        {
            float x = view.Middle(fall.Closeness) + fall.Shift, bottom = view.Horizon + fall.Foot;
            if (x + BaseWidth / 2 < 0 || x - BaseWidth / 2 > view.Width)
                return;
            DrawStream(sb, fall.Column, fall.Width, x - fall.Width / 2, top, bottom, view, time * fall.Speed);
            DrawStream(sb, fall.Column + fall.Width, fall.Width, x - fall.Width / 2, top, bottom, view, time * fall.Speed * ClotSpeed);
            if (fall.Foot != BigFall.Foot)
                return;

            Texture2D splash = _sheets[FallBase].Value;
            for (int i = 0; i < FallSparks; i++)    // искры над бугром
            {
                float clock = time / MathHelper.Lerp(1.4f, 2.6f, Roll(i, 31)) + Roll(i, 32), age = clock - MathF.Floor(clock);
                int turn = (int)MathF.Floor(clock) * 13 + i;
                float side = MathHelper.Lerp(-1f, 1f, Roll(turn, 33));
                Dot(sb, x + Snap(side * (6f + 22f * age) + MathF.Sin(age * 8f + i) * 2f), bottom - Snap(6f + age * MathHelper.Lerp(30f, 84f, Roll(turn, 34))),
                    1f, 1f, EmberTones[(int)(age * EmberTones.Length)]);
            }
            sb.Draw(splash, new Vector2(x - BaseWidth / 2, bottom - BaseUp),
                new Rectangle((int)(time * BaseRate) % BaseFrames * BaseWidth, 0, BaseWidth, splash.Height), Color.White);
        }

        private static void DrawStream(SpriteBatch sb, int column, int width, float x, float top, float bottom, View view, float run)
        {
            Texture2D sheet = _sheets[Falls].Value;
            run = Snap(run);
            int whole = (int)MathF.Floor(run);
            top += run - whole;
            int last = (int)MathF.Ceiling(Math.Min(bottom, view.Height) - top);
            for (int row = Math.Max(0, (int)MathF.Floor(-top)); row < last;)
            {
                int from = (int)Wrap(row - whole, sheet.Height), rows = Math.Min(sheet.Height - from, last - row);
                sb.Draw(sheet, new Vector2(x, top + row), new Rectangle(column, from, width, rows), Color.White);
                row += rows;
            }
        }

        // У дальних струй подножие мелкое: лопнувший малый пузырь по кругу
        private static void DrawFallBases(SpriteBatch sb, Fall[] falls, View view, float time)
        {
            foreach (Fall fall in falls)
                DrawBubble(sb, 0, BurstFrame + (int)(time * 9f + fall.Speed) % 3, view.Middle(fall.Closeness) + fall.Shift, view.Horizon + fall.Foot);
        }

        #endregion

        #region Жар в щелях

        private const int HeatStrip = 6;

        // Жар ходит по щелям волнами. По панцирю раз в несколько секунд пробегает от ноги до обломанного конца
        private static void DrawHeat(SpriteBatch sb, int index, Vector2 at, View view, float time)
        {
            Texture2D glow = _glows[index].Value;
            int first = Math.Max(0, (int)(-at.X) / HeatStrip * HeatStrip), last = Math.Min(glow.Width, (int)MathF.Ceiling(view.Width - at.X));
            for (int x = first; x < last; x += HeatStrip)
            {
                float along = x / (float)glow.Width, heat;
                if (index == Husk)
                {
                    float clock = time / 6.5f, run = ((clock - MathF.Floor(clock)) * 1.7f - 0.2f - along) / 0.12f;
                    heat = 0.62f + 0.08f * MathF.Sin(time * 0.9f) + 0.38f * MathF.Exp(-run * run);
                }
                else
                {
                    along *= MathHelper.TwoPi;
                    heat = 0.70f + 0.18f * MathF.Sin(along * 4f - time * 0.8f + index) + 0.12f * MathF.Sin(along * 9f + time * 1.3f);
                }
                sb.Draw(glow, at + new Vector2(x, 0f), new Rectangle(x, 0, Math.Min(HeatStrip, glow.Width - x), glow.Height), Cooled(Math.Min(heat, 1f)));
            }
        }

        // Остывая, лава краснеет, а не просто тускнеет: иначе щели уходят в болотный цвет
        private static Color Cooled(float heat) => new Color(1f, heat, heat * heat) * (0.55f + 0.45f * heat);

        #endregion

        #region Пузыри

        // Полоса моря, где вздуваются пузыри: строки от и до, сколько их на поле и какого размера (0–2)
        private readonly record struct BubbleBand(int From, int To, int Count, int Small, int Large);

        private static readonly BubbleBand FarBubbles = new(2, 5, 9, 0, 0), MiddleBubbles = new(8, 13, 8, 0, 1),
            NearBubbles = new(17, 31, 9, 1, 2), FrontBubbles = new(38, 104, 12, 2, 2);
        private const int BubbleField = 1140, BubbleWidth = 44, BubbleHeight = 36, BubbleUp = 24;
        private const int BurstFrame = 5;                       // до него вздувается, с него лопается
        private static readonly float[] BubbleHolds = { 0.24f, 0.18f, 0.18f, 0.24f, 0.30f, 0.06f, 0.08f, 0.09f, 0.11f, 0.14f };
        private const float BubbleLife = 1.62f;                 // сумма BubbleHolds

        private static void DrawBubbles(SpriteBatch sb, BubbleBand band, View view, float time)
        {
            for (int i = 0; i < band.Count; i++)
            {
                int salt = band.From * 100 + i;
                if (!Happens(salt, MathHelper.Lerp(4.5f, 9f, Roll(salt, 41)), BubbleLife, time, out int turn, out float age))
                    continue;
                int row = band.From + (int)(Roll(turn, salt + 1) * (band.To - band.From + 1)), size = Roll(turn, salt + 2) < 0.6f ? band.Small : band.Large;
                float x = Wrap(OnSea(view, row, time) + (int)(Roll(turn, salt + 3) * BubbleField), BubbleField) - BubbleWidth;
                for (; x < view.Width + BubbleWidth; x += BubbleField)
                    DrawBubble(sb, size, FrameAt(age, BubbleHolds), x, view.Horizon + row);
            }
        }

        // x, y — середина пузыря на зеркале
        private static void DrawBubble(SpriteBatch sb, int size, int frame, float x, float y)
        {
            if (frame >= 0)
                sb.Draw(_sheets[Bubbles].Value, new Vector2(x - BubbleWidth / 2, y - BubbleUp),
                    new Rectangle(frame * BubbleWidth, size * BubbleHeight, BubbleWidth, BubbleHeight), Color.White);
        }

        #endregion

        #region Капли

        // Острия сосулек на Ceiling.png и обломанный конец на Husk.png: последняя строка камня. Печатает anim.py tips
        private static readonly Point[] CeilingDrips =
        {
            new(57, 62), new(122, 55), new(204, 53), new(270, 98), new(325, 92), new(387, 97), new(438, 87), new(541, 89), new(605, 55),
            new(696, 117), new(756, 101), new(820, 56), new(851, 95), new(912, 61), new(961, 111), new(1019, 111),
        };
        private static readonly Point[] HuskDrips = { new(256, 86), new(268, 86) };
        private const int DripRow = 5;                          // в эту строку падает с сосулек; свод едет с ней же
        private const float DripSwell = 1.1f, DripGravity = 260f, DripSplash = 0.48f;

        private static void DrawDrips(SpriteBatch sb, int index, Point[] tips, View view, float time)
        {
            Layer layer = Layers[index];
            Texture2D texture = _layers[index].Value;
            float left = LayerLeft(index, view), top = view.Horizon + layer.Foot + layer.Below - texture.Height;
            float lava = view.Horizon + (index == Ceiling ? DripRow : layer.Foot);
            for (int i = 0; i < tips.Length; i++)
            {
                float y = top + tips[i].Y + 1, fall = MathF.Sqrt(2f * (lava - y) / DripGravity);
                int salt = 700 + index * 40 + i;
                if (!Happens(salt, layer.Once ? 5f + i * 2.3f : MathHelper.Lerp(7f, 15f, Roll(salt, 51)), DripSwell + fall + DripSplash, time, out _, out float age))
                    continue;
                float x = left + tips[i].X;
                if (layer.Once)
                    DrawDrip(sb, x, y, lava, age, fall);
                else
                    for (x = Wrap(x, texture.Width) - BubbleWidth; x < view.Width + BubbleWidth; x += texture.Width)
                        DrawDrip(sb, x, y, lava, age, fall);
            }
        }

        // Набухает на острие, срывается, вытягивается на лету и шлёпается
        private static void DrawDrip(SpriteBatch sb, float x, float y, float lava, float age, float fall)
        {
            if (age < DripSwell)
            {
                int stage = (int)(age / DripSwell * 3f);
                Dot(sb, x, y, 1f, stage + 1, EmberTones[2 - stage]);
                if (stage == 2)
                    Dot(sb, x - 0.5f, y + 1f, 2f, 2f, EmberTones[0]);
                return;
            }
            age -= DripSwell;
            if (age < fall)
            {
                float head = y + Snap(DripGravity * age * age / 2f), tail = Math.Min(2f + (int)(DripGravity * age * 0.03f), head - y + 2f);
                Dot(sb, x, head - tail, 1f, tail, EmberTones[2]);
                Dot(sb, x, head - tail / 2f, 1f, tail / 2f, EmberTones[1]);
                Dot(sb, x - 0.5f, head, 2f, 2f, EmberTones[0]);
                return;
            }
            age -= fall;
            for (int frame = BurstFrame; frame < BubbleHolds.Length; frame++)
                if ((age -= BubbleHolds[frame]) < 0f)
                {
                    DrawBubble(sb, 0, frame, x, lava);
                    return;
                }
        }

        #endregion

        #region Дальние извержения и червь

        private const int FountainWidth = 80, FountainUp = 80, FountainFrames = 18, FarField = 1180, LightReach = 130;
        private const float FountainHold = 0.085f, LightLife = 2.8f;

        // Столб лавы встаёт у горизонта, дым над ним светлеет; зарево (light) рисуется за скалами, сам столб — перед ними
        private static void DrawEruptions(SpriteBatch sb, View view, float time, bool light)
        {
            for (int i = 0; i < 2; i++)
            {
                if (!Happens(900 + i, 11f + i * 6f, LightLife, time, out int turn, out float age))
                    continue;
                int frame = (int)(age / FountainHold);
                Texture2D texture = _sheets[light ? FarLight : Fountain].Value;
                if (!light && frame >= FountainFrames)
                    continue;
                // Разгорается рывком, гаснет медленно и подрагивает
                float glow = Math.Min(age / 0.35f, 1f) * MathF.Pow(1f - age / LightLife, 1.3f) * (0.9f + 0.1f * MathF.Sin(age * 31f));
                float x = Wrap(view.Middle(SeaFar) + (int)(Roll(turn, 901 + i) * FarField), FarField) - LightReach;
                for (; x < view.Width + LightReach; x += FarField)
                {
                    if (light)
                        sb.Draw(texture, new Vector2(x - texture.Width / 2, view.Horizon - texture.Height), Color.White * glow);
                    else
                        sb.Draw(texture, new Vector2(x - FountainWidth / 2, view.Horizon + 1 - FountainUp),
                            new Rectangle(frame * FountainWidth, 0, FountainWidth, texture.Height), Color.White);
                }
            }
        }

        private const int LeapWidth = 128, LeapHeight = 72, LeapUp = 56, LeapColumns = 6, LeapFrames = 24, LeapRow = 10;
        private const float LeapHold = 0.062f, LeapPeriod = 21f;

        // Молодой червь выпрыгивает вдали и ныряет обратно, в ту или другую сторону
        private static void DrawLeap(SpriteBatch sb, View view, float time)
        {
            if (!Happens(950, LeapPeriod, LeapFrames * LeapHold, time, out int turn, out float age))
                return;
            int frame = Math.Min((int)(age / LeapHold), LeapFrames - 1);
            var source = new Rectangle(frame % LeapColumns * LeapWidth, frame / LeapColumns * LeapHeight, LeapWidth, LeapHeight);
            SpriteEffects side = Roll(turn, 951) < 0.5f ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
            for (float x = Wrap(view.Middle(SeaCloseness(LeapRow)) + (int)(Roll(turn, 952) * FarField), FarField) - LeapWidth; x < view.Width; x += FarField)
                sb.Draw(_sheets[Leap].Value, new Vector2(x, view.Horizon + LeapRow - LeapUp), source, Color.White, 0f, Vector2.Zero, 1f, side, 0f);
        }

        #endregion

        // Искры над морем: у каждой свой срок, место и глубина. Порыв качает соседние вместе
        private static void DrawEmbers(SpriteBatch sb, View view, float time)
        {
            const int Field = 1100;
            for (int i = 0; i < Embers; i++)
            {
                float depth = Roll(i, 1), life = MathHelper.Lerp(5f, 11f, Roll(i, 2));
                float clock = time / life + Roll(i, 3), age = clock - MathF.Floor(clock);
                int turn = (int)MathF.Floor(clock) * 57 + i;
                // Остывает и под конец мигает
                if (age > 0.75f && MathF.Sin(time * 14f + i * 2.3f) < 0f)
                    continue;
                float foot = MathHelper.Lerp(Layers[Husk].Foot, Layers[Near].Foot, depth), place = Roll(turn, 5) * Field;
                float drift = MathF.Sin(age * 9f + i) * 4f + MathF.Sin(time * 0.7f + place * 0.012f) * 9f * age + age * MathHelper.Lerp(-26f, 26f, Roll(turn, 4));
                float x = Wrap(view.Middle(SeaCloseness(foot)) + Snap(place + drift), Field);
                float y = view.Horizon + Snap(foot - age * MathHelper.Lerp(70f, 190f, Roll(i, 6)));
                int tone = Math.Min((int)(age * EmberTones.Length), EmberTones.Length - 1);
                bool close = depth > 0.7f && age < 0.4f;
                for (; x < view.Width; x += Field)
                {
                    if (close)      // ближние крупнее и тянут короткий след
                        Dot(sb, x, y + 2f, 1f, 2f, EmberTones[Math.Min(tone + 2, EmberTones.Length - 1)]);
                    Dot(sb, x, y, 1f, close ? 2f : 1f, EmberTones[tone]);
                }
            }
        }
    }
}
