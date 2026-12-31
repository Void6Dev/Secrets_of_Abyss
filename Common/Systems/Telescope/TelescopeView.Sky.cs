using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.Utilities;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Common.Systems.Telescope
{
    // Что на небе и где. Единица — арт-пиксель, (0, 0) — середина неба, y вниз. Звёзды поворачиваются
    // вокруг Pole под горизонтом: в полночь поворот нулевой, за сутки — полный круг, потому что видны они и
    // в сумерках, и в затмение. Солнце и луна сменяют друг друга за холмами. Созвездия лежат на небе и
    // кренятся вместе с ним, и только Скиталец идёт по своей дуге сам и всегда прямо.
    public partial class TelescopeView
    {
        // Докуда дотягивается труба
        private const float AimWide = 700f, AimTop = -330f, AimLow = 190f;

        private static readonly Vector2 Pole = new(0f, 900f);
        private const float NightSpan = 1.7f;           // рад за ночь
        private const float WandererArc = 1080f, MoonArc = 790f, SunArc = 960f;
        private const float MoonSpan = 1.96f, SunSpan = 2.14f;      // концы пути — ниже холмов
        private const float WandererFades = 900f;       // тиков: проступает с началом ночи и тает перед рассветом
        private const float MoonRadius = 40f, SunRadius = 34f;
        private const int StarTotal = 10300;
        private const float StarNear = 480f, StarFar = 1560f, StarSpread = MathHelper.Pi;

        private struct SkyStar
        {
            public float Angle, Arc, Phase, Rate;
            public Color Tint;
            public byte Size;                           // 0 — точка, 1 — яркая точка, 2 — крестик
        }

        // Созвездие: место в полночь, точки от середины, яркость точки — буквой size, линии парами
        internal sealed class Figure
        {
            public string Key;                          // подпись: Telescope в Localization
            public float Angle, Arc, Near;
            public bool Polar;                          // стоит на Полярной и кружит вокруг неё
            public (float X, float Y, byte Size)[] Stars;
            public (int A, int B)[] Links;

            public Vector2 At => Polar ? Still : OnArc(Angle + Turn, Arc);
        }

        private static SkyStar[] _stars;
        private static float _overcast;
        private static (Vector2 At, Vector2 Way, int Age) _meteor;
        private static int _toMeteor = 200;

        // То, что видят с этого берега: рыба, краб, якорь, маяк, крючок, кто-то длинный и ковш, что висит на Полярной.
        // Новые — в конец: по номеру их берёт ночь боя (WandererNight)
        internal static readonly Figure[] Figures =
        {
            new() { Key = "Fish", Angle = -0.36f, Arc = 1010f,
                Stars = new (float, float, byte)[] { (-38, -2, 1), (-12, -17, 1), (16, -12, 2), (38, 1, 2), (14, 12, 1), (-12, 10, 1), (-58, -18, 1), (-56, 16, 1) },
                Links = new[] { (0, 1), (1, 2), (2, 3), (3, 4), (4, 5), (5, 0), (0, 6), (6, 7), (7, 0) } },
            new() { Key = "Anchor", Angle = 0.40f, Arc = 1000f,
                Stars = new (float, float, byte)[] { (0, -46, 2), (0, -30, 1), (-18, -26, 1), (18, -26, 1), (0, 34, 2), (-30, 12, 1), (30, 12, 1), (-18, 28, 0), (18, 28, 0) },
                Links = new[] { (0, 1), (2, 1), (1, 3), (1, 4), (4, 7), (7, 5), (4, 8), (8, 6) } },
            new() { Key = "Lighthouse", Angle = -0.78f, Arc = 1150f,
                Stars = new (float, float, byte)[] { (-16, 44, 1), (16, 44, 1), (-9, -12, 1), (9, -12, 1), (0, -30, 2), (58, -44, 0), (62, -16, 0) },
                Links = new[] { (0, 2), (1, 3), (0, 1), (2, 3), (2, 4), (3, 4), (4, 5), (4, 6) } },
            new() { Key = "Crab", Angle = 0.84f, Arc = 1130f,
                Stars = new (float, float, byte)[] { (-20, 2, 1), (20, 2, 1), (0, 16, 1), (0, -9, 2), (-38, -20, 1), (-30, -46, 2), (-50, -38, 1), (38, -20, 1), (30, -46, 2), (50, -38, 1), (-36, 24, 0), (36, 24, 0) },
                Links = new[] { (0, 2), (2, 1), (1, 3), (3, 0), (0, 4), (4, 5), (4, 6), (1, 7), (7, 8), (7, 9), (0, 10), (1, 11) } },
            new() { Key = "Hook", Angle = -1.25f, Arc = 1040f,
                Stars = new (float, float, byte)[] { (8, -52, 2), (8, -14, 1), (8, 18, 1), (-4, 36, 1), (-24, 34, 1), (-32, 16, 2), (-20, 14, 0) },
                Links = new[] { (0, 1), (1, 2), (2, 3), (3, 4), (4, 5), (5, 6) } },
            new() { Key = "Eel", Angle = 1.28f, Arc = 1060f,
                Stars = new (float, float, byte)[] { (-92, 22, 0), (-64, 4, 1), (-34, 16, 1), (-4, 0, 1), (28, 8, 1), (58, -12, 1), (80, -2, 2), (98, -20, 1), (100, 6, 1) },
                Links = new[] { (0, 1), (1, 2), (2, 3), (3, 4), (4, 5), (5, 6), (5, 7), (6, 8) } },
            new() { Key = "PoleStar", Angle = 0.70f, Polar = true,
                Stars = new (float, float, byte)[] { (0, 0, 0), (17, -8, 0), (32, -11, 1), (45, -21, 1), (49, -39, 2), (68, -43, 2), (66, -25, 1) },
                Links = new[] { (0, 1), (1, 2), (2, 3), (3, 4), (4, 5), (5, 6), (6, 3) } },
        };

        private static float Ramp(float t, float from, float to) => MathHelper.Clamp((t - from) / (to - from), 0f, 1f);
        private static float Ease(float t) => t * t * (3f - 2f * t);

        // Который час, 0..24
        private static float Hour => (float)((Main.dayTime ? 4.5 + Main.time / 3600.0 : 19.5 + Main.time / 3600.0) % 24.0);

        private static float Turn => Main.dayTime
            ? NightSpan / 2f + (float)(Main.time / Main.dayLength) * (MathHelper.TwoPi - NightSpan)
            : ((float)(Main.time / Main.nightLength) - 0.5f) * NightSpan;

        private static Vector2 MoonAt => OnArc((Main.dayTime ? -0.5f : (float)(Main.time / Main.nightLength) - 0.5f) * MoonSpan, MoonArc);

        private static Vector2 SunAt => OnArc(((float)(Main.time / Main.dayLength) - 0.5f) * SunSpan, SunArc);

        private static Vector2 OnArc(float angle, float arc) => Pole + new Vector2(MathF.Sin(angle), -MathF.Cos(angle)) * arc;

        // 0 — день, 1 — ночь: по цвету неба, как и в ванили
        private static float NightShare => Ramp(150f - _sky.X * 255f, 0f, 95f);

        // Доля пути Скитальца по небу, -0.5..0.5; пока сходит с неба, не двигается
        private static float _way;

        // В полночь он ждёт на верху, если сегодня ему есть кого ждать
        private static float WandererPath
        {
            get
            {
                double t = Main.time, top = TelescopeSummon.Midnight;
                if (!TelescopeSummon.Waits || t <= top)
                    return (float)((t - top) / Main.nightLength);
                double until = TelescopeSummon.WaitsUntil;
                return t < until ? 0f : (float)((t - until) / (Main.nightLength - until) * 0.5);
            }
        }

        private static bool WandererStands => TelescopeSummon.Waits && Main.time >= TelescopeSummon.Midnight && Main.time < TelescopeSummon.WaitsUntil;

        private static Vector2 WandererAt => OnArc(_way * NightSpan, WandererArc);

        private const int NodTicks = 86;
        private static int _nod;

        private static bool Spared => DownedBossSystem.downedVoidWanderer && !DownedBossSystem.slainVoidWanderer;

        // Разлом висит там, где он останавливался; днём его не видно, как и звёзд
        private static Vector2 HoleAt => OnArc(0f, WandererArc);

        private static float WandererShown => Main.dayTime ? 0f
            : _his * Ease(Ramp(MathF.Min((float)Main.time, (float)(Main.nightLength - Main.time)), 0f, WandererFades));

        // Шагает ровно настолько, насколько сдвинулся: ступни не скользят
        private static int WandererFrame
        {
            get
            {
                if (WandererStands)
                    return 0;
                if (_nod is > 0 and < NodTicks)
                    return _nod is < 12 or > 74 ? VoidWanderer.SkyHat : VoidWanderer.SkyBow;
                int step = (int)MathF.Floor(_way * NightSpan * WandererArc / 9f) % VoidWanderer.SkyWalkFrames;
                return step < 0 ? step + VoidWanderer.SkyWalkFrames : step;
            }
        }

        private static float StarsShown => NightShare * MathHelper.Clamp(1f - _overcast * 1.25f, 0f, 1f);

        private static void UpdateSky()
        {
            float overcast = MathHelper.Clamp(Main.cloudAlpha * 1.5f + (Main.raining ? 0.35f : 0f), 0f, 1f);
            _overcast = _age <= 1 ? overcast : MathHelper.Lerp(_overcast, overcast, 0.02f);
            UpdateEvents();
            if (_scene < 0)
                _way = WandererPath;

            foreach (Figure figure in Figures)
            {
                bool near = _scene < 0 && Vector2.Distance(figure.At, _aim) < (figure.Polar ? 70f : 120f);
                figure.Near = MathHelper.Clamp(figure.Near + (near ? 0.025f : -0.04f), 0f, 1f);
            }
            _north = Vector2.Distance(Still, _aim) < 40f ? Math.Min(_north + 1, TrailTo) : Math.Max(_north - 9, 0);
            // Пощажённый узнал: один раз за взгляд снимает шляпу
            if (_age <= 1)
                _nod = 0;
            if (_nod > 0 || Spared && _near >= 1f && StarsShown > 0.5f)
                _nod++;
            bool his = _scene >= 0 || Vector2.Distance(WandererAt, _aim) < 130f;
            _near = MathHelper.Clamp(_near + (his ? 0.025f : -0.04f), 0f, 1f);

            if (_meteor.Age > 0 && ++_meteor.Age > 34)
                _meteor.Age = 0;
            if (_scene < 0 && --_toMeteor <= 0)
            {
                _toMeteor = Main.rand.Next(240, 780);
                float side = Main.rand.NextBool() ? 1f : -1f;
                _meteor = (_aim + new Vector2(-side * Main.rand.NextFloat(20f, 190f), Main.rand.NextFloat(-170f, 20f)), new Vector2(side * 7f, Main.rand.NextFloat(1.6f, 4.2f)), 1);
            }
        }

        private static SkyStar[] Stars
        {
            get
            {
                if (_stars != null)
                    return _stars;
                var rand = new UnifiedRandom(20261215);
                var stars = new SkyStar[StarTotal];
                for (int i = 0; i < StarTotal; i++)
                    stars[i] = RandomStar(rand, StarNear, StarFar);
                return _stars = stars;
            }
        }

        private static SkyStar RandomStar(UnifiedRandom rand, float near, float far)
        {
            float roll = rand.NextFloat(), hue = rand.NextFloat();
            Color tint = hue < 0.55f ? new Color(176, 196, 255) : hue < 0.8f ? new Color(236, 240, 255) : hue < 0.92f ? new Color(255, 222, 170) : new Color(255, 178, 160);
            float light = roll > 0.99f ? 1f : roll > 0.93f ? 0.95f : 0.24f + 0.56f * rand.NextFloat();
            return new SkyStar
            {
                Angle = (rand.NextFloat() * 2f - 1f) * StarSpread,
                // по площади, а не по радиусу: иначе у полюса гуще
                Arc = MathF.Sqrt(MathHelper.Lerp(near * near, far * far, rand.NextFloat())),
                Phase = rand.NextFloat(MathHelper.TwoPi),
                Rate = rand.NextFloat(0.8f, 3.4f),
                Tint = tint * light,
                Size = (byte)(roll > 0.99f ? 2 : roll > 0.93f ? 1 : 0),
            };
        }

        // Цвет луны этого мира: средний по её картинке, чтобы и у модовой был свой
        private static Vector3 _moonTint;
        private static int _moonTintOf = -1;

        private static Vector3 MoonTint
        {
            get
            {
                if (Main.bloodMoon)
                    return new Vector3(0.95f, 0.26f, 0.22f);
                if (Main.pumpkinMoon)
                    return new Vector3(1f, 0.62f, 0.24f);
                if (Main.snowMoon)
                    return new Vector3(0.62f, 0.86f, 1f);
                int type = Math.Clamp(Main.moonType, 0, TextureAssets.Moon.Length - 1);
                if (_moonTintOf == type || !TextureAssets.Moon[type].IsLoaded)
                    return _moonTint == Vector3.Zero ? new Vector3(0.92f, 0.94f, 1f) : _moonTint;
                Texture2D moon = TextureAssets.Moon[type].Value;
                var data = new Color[moon.Width * moon.Height];
                moon.GetData(data);
                Vector3 sum = Vector3.Zero;
                int count = 0;
                for (int i = 0; i < moon.Width * moon.Width && i < data.Length; i++)    // первый кадр — полная
                {
                    if (data[i].A < 250)
                        continue;
                    sum += data[i].ToVector3();
                    count++;
                }
                _moonTintOf = type;
                if (count == 0)
                    return _moonTint = new Vector3(0.92f, 0.94f, 1f);
                sum /= count;
                float top = MathF.Max(sum.X, MathF.Max(sum.Y, sum.Z));
                return _moonTint = Vector3.Lerp(sum / MathF.Max(top, 0.01f), Vector3.One, 0.12f);
            }
        }
    }
}
