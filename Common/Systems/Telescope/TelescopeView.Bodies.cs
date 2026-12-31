using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using SoADev.Common.Graphics;

namespace SoADev.Common.Systems.Telescope
{
    // Планеты, Полярная звезда с её небом и комета. Без приближения планета — ровная, не мигающая звезда, в
    // приближении — шар (PlanetPass). Меркурий и Венера держатся у солнца и видны только вечером или утром,
    // остальные от ночи к ночи ползут вокруг своего места между луной и созвездиями.
    // Полярная стоит, и небо рядом с ней кружит вокруг неё, а не вокруг Pole: в круге PolarReach звёзды свои.
    // Комета прилетает на несколько ночей (SkyNights), хвост — от солнца, оно под холмами.
    public partial class TelescopeView
    {
        internal sealed class Planet
        {
            public string Key;
            public int Kind;                            // какая в PlanetPass
            public float Radius, Arc;                   // арт-пиксели без приближения
            public float Angle, Swing, Nights, Phase;   // место среди звёзд, размах и за сколько ночей туда-обратно
            public float FromSun;                       // не 0 — держится у солнца на этом угле
            public float Tilt, Spin;                    // наклон оси и оборотов за сутки
            public Color Tint;

            public float SkyAngle => FromSun > 0f
                ? SunAngleAt(Evening) + (Evening ? -FromSun : FromSun)
                : Angle + Turn + Swing * MathF.Sin(MathHelper.TwoPi * SkyNights.Count / Nights + Phase);

            // Меркурий и Венера меняются: одна вечером, другой утром
            public bool Evening => (SkyNights.Count / 4 + Kind) % 2 == 1;

            public Vector2 At => OnArc(SkyAngle, Arc);
        }

        internal static readonly Planet[] Planets =
        {
            new() { Key = "Mercury", Kind = 0, Radius = 1.5f, Arc = 925f, FromSun = 0.44f, Tilt = 0.05f, Spin = 0.02f, Tint = new Color(214, 196, 180) },
            new() { Key = "Venus", Kind = 1, Radius = 2.5f, Arc = 900f, FromSun = 0.68f, Tilt = 0.12f, Spin = 0.05f, Tint = new Color(255, 240, 200) },
            new() { Key = "Mars", Kind = 2, Radius = 2f, Arc = 868f, Angle = 0.05f, Swing = 0.12f, Nights = 23f, Phase = 0.4f, Tilt = 0.43f, Spin = 1f, Tint = new Color(255, 140, 84) },
            new() { Key = "Jupiter", Kind = 3, Radius = 4f, Arc = 884f, Angle = -0.30f, Swing = 0.09f, Nights = 41f, Phase = 2.1f, Tilt = 0.07f, Spin = 2.4f, Tint = new Color(255, 226, 184) },
            new() { Key = "Saturn", Kind = 4, Radius = 3.3f, Arc = 872f, Angle = -0.62f, Swing = 0.08f, Nights = 59f, Phase = 4.4f, Tilt = 0.40f, Spin = 2.2f, Tint = new Color(250, 214, 146) },
            new() { Key = "Uranus", Kind = 5, Radius = 1.8f, Arc = 890f, Angle = 0.66f, Swing = 0.05f, Nights = 97f, Phase = 1.3f, Tilt = 1.42f, Spin = 1.4f, Tint = new Color(164, 232, 232) },
            new() { Key = "Neptune", Kind = 6, Radius = 1.6f, Arc = 876f, Angle = 0.37f, Swing = 0.05f, Nights = 131f, Phase = 5.2f, Tilt = 0.48f, Spin = 1.5f, Tint = new Color(112, 150, 255) },
        };

        // Луны Юпитера: расстояние в его радиусах и оборотов за сутки
        private static readonly (float Far, float Rate)[] Moons = { (2.1f, 3.4f), (3.0f, 1.9f), (4.3f, 1.1f), (6.4f, 0.55f) };

        private static float SunAngle => SunAngleAt(true);

        // Ночью солнце идёт под холмами вместе со звёздами: вечером считается от заката, утром — к рассвету
        private static float SunAngleAt(bool evening) => Main.dayTime ? ((float)(Main.time / Main.dayLength) - 0.5f) * SunSpan
            : evening ? SunSpan / 2f + Turn + NightSpan / 2f : -SunSpan / 2f + Turn - NightSpan / 2f;

        // Сутки этого мира с долями
        private static double Days => SkyNights.Count + (Main.dayTime ? (Main.time + Main.nightLength) : Main.time) / (Main.dayLength + Main.nightLength);

        private static float OverHills(Vector2 sky) => Ramp(HillsFrom + 15f - sky.Y, 0f, 40f);

        // ---------- рисунок ----------

        // Батч закрыт; закрытым и останется
        private static void DrawBodies(SpriteBatch sb, float alpha, Matrix arts)
        {
            if (alpha <= 0.01f)
                return;
            DrawComet(sb, alpha);
            foreach (Planet planet in Planets)
            {
                Vector2 sky = planet.At, at = ToScreen(sky);
                float radius = planet.Radius * _zoom, shown = alpha * OverHills(sky) * Alive(sky, planet.Kind);
                if (shown <= 0f || Vector2.Distance(at, _middle) > _lens + radius * 7f)
                    continue;

                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                    RasterizerState.CullCounterClockwise, null, arts);
                // Пока шара не разглядеть, это звезда
                float star = 1f - Ramp(radius, 3.5f, 11f);
                if (star > 0f)
                {
                    int arm = (int)MathF.Ceiling(radius) + (planet.Radius > 2.2f ? 3 : 1);
                    Cross(sb, at, arm, planet.Tint * (0.30f * star * shown));
                    Cross(sb, at, arm - 1, planet.Tint * (0.38f * star * shown));
                }
                if (planet.Kind == 3)
                    DrawMoons(sb, at, radius, shown, front: false);
                sb.End();

                DrawPlanet(sb, planet, sky, at, radius, shown);

                if (planet.Kind != 3)
                    continue;
                sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                    RasterizerState.CullCounterClockwise, null, arts);
                DrawMoons(sb, at, radius, shown, front: true);
                sb.End();
            }
        }

        private static void DrawPlanet(SpriteBatch sb, Planet planet, Vector2 sky, Vector2 at, float radius, float shown)
        {
            // Дальние повёрнуты к нам светлой стороной, у ближних бывает серп: солнце сбоку и снизу
            Vector3 light = new(0.34f, 0.22f, 0.9f);
            if (planet.FromSun > 0f)
            {
                float night = (SkyNights.Count % 4 + 0.5f) / 4f;    // за свои четыре ночи тает от половины до серпа
                light = new Vector3(planet.Evening ? 0.8f : -0.8f, 0.42f, MathHelper.Lerp(0.55f, -0.45f, planet.Evening ? night : 1f - night));
            }
            light.Normalize();
            EffectParameterCollection p = _effect.Value.Parameters;
            p["uBody"]?.SetValue(new Vector4(at, radius, planet.Kind));
            p["uBodyLight"]?.SetValue(light);
            // Экватор лежит вдоль пути по небу
            float lean = planet.SkyAngle * 0.5f + planet.Tilt;
            p["uBodyLean"]?.SetValue(new Vector3(MathF.Cos(lean), MathF.Sin(lean), (float)(Days * planet.Spin % 1.0)));
            float half = MathF.Ceiling(radius * (planet.Kind is 4 or 5 ? 2.5f : 1.1f)) + 2f;
            DrawBody(sb, "PlanetPass", at - new Vector2(half), new Vector2(half * 2f + 1f), shown);
        }

        // Квад вокруг тела, обрезанный экраном
        private static void DrawBody(SpriteBatch sb, string pass, Vector2 from, Vector2 size, float shown)
        {
            Vector2 to = Vector2.Min(from + size, _grid);
            from = Vector2.Max(from, Vector2.Zero);
            size = to - from;
            if (size.X < 1f || size.Y < 1f)
                return;
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullCounterClockwise, null, Matrix.Identity);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[2] = _noise.Value;
            device.SamplerStates[2] = SamplerState.LinearWrap;
            _effect.Value.Parameters["uBodyBox"]?.SetValue(new Vector4(from, size.X, size.Y));
            _effect.Value.CurrentTechnique.Passes[pass].Apply();
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, from * _px, null, Color.White * shown, 0f, Vector2.Zero, size * _px / quad.Size(), SpriteEffects.None, 0f);
            sb.End();
        }

        private static void DrawMoons(SpriteBatch sb, Vector2 at, float radius, float shown, bool front)
        {
            float seen = shown * Ramp(_zoom, 1.4f, 2.6f);
            if (seen <= 0f)
                return;
            int size = radius < 14f ? 1 : radius < 30f ? 2 : 3;
            for (int i = 0; i < Moons.Length; i++)
            {
                (float far, float rate) = Moons[i];
                double angle = Days * rate * MathHelper.TwoPi + i * 1.9;
                if (Math.Cos(angle) > 0.0 != front)
                    continue;
                float x = (float)Math.Sin(angle) * far * radius;
                Vector2 moon = Snapped(at + new Vector2(x, x * 0.07f));
                if (Vector2.Distance(moon, _middle) > _lens)
                    continue;
                Color tint = i == 0 ? new Color(255, 232, 160) : i == 3 ? new Color(190, 184, 186) : new Color(236, 232, 224);
                if (size == 3)
                {
                    Pixel(sb, moon - new Vector2(1f, 0f), 3, 1, tint * seen);
                    Pixel(sb, moon - new Vector2(0f, 1f), 1, 3, tint * seen);
                }
                else
                    Pixel(sb, moon, size, size, tint * seen);
            }
        }

        // ---------- Полярная ----------

        private static readonly Vector2 Still = new(-560f, -290f);
        private const float PolarReach = 112f, PolarEdge = 26f;
        private const int PolarStars = 64;
        private const int TrailFrom = 70, TrailTo = 420;    // тиков смотреть на неё, чтобы звёзды потянулись дугами
        private const float TrailSpan = 0.55f;              // рад

        private static int _north;                          // сколько уже смотрят на Полярную
        private static SkyStar[] _polarStars;

        // Звёзды этого круга ходят вокруг Полярной: 1 — её небо, 0 — общее
        private static float PolarShare(Vector2 sky) => Ramp(PolarReach - Vector2.Distance(sky, Still), 0f, PolarEdge);

        private static SkyStar[] StarsOfPole
        {
            get
            {
                if (_polarStars != null)
                    return _polarStars;
                var rand = new Terraria.Utilities.UnifiedRandom(20261231);
                var stars = new SkyStar[PolarStars];
                for (int i = 0; i < stars.Length; i++)
                    stars[i] = RandomStar(rand, 7f, PolarReach);
                return _polarStars = stars;
            }
        }

        private static void DrawPolar(SpriteBatch sb, float alpha, float turn)
        {
            if (Vector2.Distance(Still, _aim) > PolarReach + _lens / _zoom)
                return;
            float trail = Ease(Ramp(_north, TrailFrom, TrailTo)) * TrailSpan;
            foreach (SkyStar star in StarsOfPole)
            {
                Vector2 sky = Still + new Vector2(MathF.Sin(star.Angle + turn), -MathF.Cos(star.Angle + turn)) * star.Arc;
                float shown = alpha * PolarShare(sky) * Alive(sky, star.Phase);
                if (shown <= 0f)
                    continue;
                if (trail > 0f)
                {
                    float length = star.Arc * _zoom * trail;
                    int steps = (int)MathF.Min(length, 420f);
                    for (int k = 1; k < steps; k++)
                    {
                        float left = 1f - k / (float)steps, angle = star.Angle + turn - trail * (1f - left);
                        Vector2 at = ToScreen(Still + new Vector2(MathF.Sin(angle), -MathF.Cos(angle)) * star.Arc);
                        if (Vector2.DistanceSquared(at, _middle) < _lens * _lens)
                            Pixel(sb, at, 1, 1, star.Tint * (shown * left * 0.42f));
                    }
                }
                DrawStar(sb, star, sky, shown);
            }
        }

        // Самая яркая точка неба: ровный крест с лучами, почти не мигает
        private static void DrawStill(SpriteBatch sb, float alpha)
        {
            Vector2 at = ToScreen(Still);
            float shown = alpha * Alive(Still, 0f), breath = 0.5f + 0.5f * MathF.Sin(Main.GlobalTimeWrappedHourly * 0.9f);
            if (shown <= 0f || Vector2.Distance(at, _middle) > _lens + 12f)
                return;
            int grown = _zoom > 5f ? 3 : _zoom > 1.8f ? 1 : 0;
            Cross(sb, at, 5 + grown * 2 + (breath > 0.6f ? 1 : 0), LinkColor * (0.42f * shown));
            Cross(sb, at, 3 + grown, MarkColor * (0.55f * shown));
            int core = 1 + grown / 2;
            Pixel(sb, at - new Vector2(core), core * 2 + 1, core * 2 + 1, MarkColor * (0.55f * shown));
            Cross(sb, at, core, Color.White * shown);
        }

        // ---------- слабые звёзды ----------

        // Чем сильнее приближено, тем больше их видно. Место каждой — из номера клетки, памяти не нужно
        private static readonly (float Cell, float From, float To)[] Faint = { (16f, 1.1f, 2f), (9f, 2.4f, 4f), (4.8f, 4.6f, 8f) };

        private static void DrawFaint(SpriteBatch sb, float alpha, float turn, bool polar)
        {
            Vector2 origin = polar ? Still : Pole;
            float reach = _lens / _zoom + 1f;
            if (_zoom <= 1.1f || polar && Vector2.Distance(Still, _aim) > PolarReach + reach)
                return;
            Vector2 disc = Main.dayTime ? SunAt : MoonAt;
            float hides = (Main.dayTime ? SunRadius : MoonRadius) + 1f;
            Vector2 middle = (_aim - origin).RotatedBy(-turn);
            (float sin, float cos) = MathF.SinCos(turn);
            for (int layer = 0; layer < Faint.Length; layer++)
            {
                (float cell, float from, float to) = Faint[layer];
                float seen = alpha * Ramp(_zoom, from, to);
                if (seen <= 0f)
                    break;
                int x0 = (int)MathF.Floor((middle.X - reach) / cell), x1 = (int)MathF.Floor((middle.X + reach) / cell);
                int y0 = (int)MathF.Floor((middle.Y - reach) / cell), y1 = (int)MathF.Floor((middle.Y + reach) / cell);
                for (int x = x0; x <= x1; x++)
                {
                    for (int y = y0; y <= y1; y++)
                    {
                        int hash = SkyNights.Hash(x * 3 + layer, y);
                        Vector2 v = (new Vector2(x, y) + new Vector2(hash & 255, hash >> 8 & 255) / 256f) * cell;
                        Vector2 sky = origin + new Vector2(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos), at = ToScreen(sky);
                        if (Vector2.DistanceSquared(at, _middle) > _lens * _lens || sky.Y > 330f || Vector2.DistanceSquared(sky, disc) < hides * hides)
                            continue;
                        float share = PolarShare(sky), light = (hash >> 16 & 127) / 127f;
                        Color tint = (hash >> 23 & 7) switch { 0 => new Color(255, 214, 170), 1 => new Color(236, 240, 255), _ => new Color(168, 188, 250) };
                        Pixel(sb, at, 1, 1, tint * (seen * (polar ? share : 1f - share) * (0.16f + 0.50f * light * light) * Alive(sky, light * 6f)));
                    }
                }
            }
        }

        // ---------- комета ----------

        private const float CometArc = 936f, CometTail = 118f;

        private static float CometShown => SkyNights.Comet(out int night, out _) ? night == 1 ? 1f : 0.78f : 0f;

        // От ночи к ночи и за саму ночь смещается среди звёзд
        private static float CometAngle
        {
            get
            {
                SkyNights.Comet(out int night, out int seed);
                float side = seed / 64 % 2 == 0 ? 1f : -1f, through = Main.dayTime ? 0f : (float)(Main.time / Main.nightLength);
                return Turn + side * (-0.12f - seed / 128 % 100 / 100f * 0.35f + (night + through) * 0.09f);
            }
        }

        private static Vector2 CometAt => OnArc(CometAngle, CometArc);

        private static void DrawComet(SpriteBatch sb, float alpha)
        {
            if (CometShown <= 0f)
                return;
            SkyNights.Comet(out _, out int seed);
            Vector2 sky = CometAt, at = ToScreen(sky);
            float reach = (CometTail + 12f) * _zoom, shown = alpha * CometShown * OverHills(sky) * Alive(sky, 1f);
            if (shown <= 0f || Vector2.Distance(at, _middle) > _lens + reach)
                return;
            float lean = CometAngle + (seed / 64 % 2 == 0 ? -0.5f : 0.5f);
            EffectParameterCollection p = _effect.Value.Parameters;
            p["uBody"]?.SetValue(new Vector4(at, _zoom, CometTail));
            p["uBodyLean"]?.SetValue(new Vector3(MathF.Sin(lean), -MathF.Cos(lean), seed / 64 % 2 == 0 ? 1f : -1f));
            Vector2 from = Vector2.Max(at - new Vector2(reach), _middle - new Vector2(_lens + 1f));
            Vector2 to = Vector2.Min(at + new Vector2(reach), _middle + new Vector2(_lens + 1f));
            DrawBody(sb, "CometPass", Snapped(from), Snapped(to) - Snapped(from), shown);
        }
    }
}
