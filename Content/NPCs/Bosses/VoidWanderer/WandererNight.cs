using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.CloakArena;
using SoADev.Common.Systems.Telescope;

namespace SoADev.Content.NPCs.Bosses
{
    // Ночь первого акта (Assets/Effects/WandererNight.fx): сойдя вниз, он приносит своё небо с собой. Оно встаёт вместо задника
    // этого места, до стен и блоков: Млечный Путь аркой, под ним до горизонта вода, в ней небо отражается. Картинки
    // (Common/Backgrounds/WandererNight) рисует генератор ~/.cache/soa-art/wanderer_night: sky.py, bank.py.
    // На небе те же созвездия, что и в телескопе; от сильных ударов по нему бегут волны (Pulse), и созвездия вспыхивают.
    // Небо — одно целое: картинка, звёзды шейдера и созвездия сдвигаются на один и тот же SkyDrift. От земли в кадре зависит только
    // горизонт: взлетишь — вода уйдёт вниз, а небо останется на месте.
    // Землю освещает звёздный свет: до этого бой шёл в полной темноте. Тем же шейдером рисуются росчерк кометы (DrawComet), струны
    // созвездия и то, что внутри него (DrawCord, DrawFigure).
    // Держит босс каждый тик (Show); нет вызова — ночь отходит сама. В финале неба нет, только туман и его свет в нём:
    // там темно нарочно, и дыра в настоящем небе должна быть видна. У каждого клиента своя.
    public class WandererNight : ModSystem
    {
        private const int LostTicks = 2;
        private const float FadeIn = 1f / 90f, FadeOut = 1f / 70f;
        private const float WaveSpeed = 21f, WaveReach = 1900f;             // px/тик, px
        private const int GroundEvery = 12;                                 // как часто искать землю, тики
        private const int MoteCount = 54, MeteorTicks = 30, MeteorLeast = 70, MeteorMost = 230;
        private static readonly Color GroundLight = new(98, 106, 172), BackLight = new(54, 64, 108);

        internal struct View
        {
            public Vector2 Lamp;        // где он сам
            public float Light;         // насколько от него светится туман, 0..1
            public float Sky;           // 1 — своё небо, 0 — только туман
            public float Deep;          // 0..1: чем меньше у него здоровья, тем ярче ночь
        }

        private struct Wave
        {
            public Vector2 At;
            public float Radius, Power;
        }

        private static Asset<Effect> _effect;
        private static Asset<Texture2D> _noise, _skyArt, _bankArt;
        private static View _now;
        private static float _fade, _sky, _light;
        private static Vector2 _lamp;                                       // идёт за ним плавно: в комете он пропадает и выходит с другого края
        private static int _since = 999, _toGround, _toMeteor = 90;
        private static float _ground, _groundWant;                          // высота земли, px мира
        private static Vector2 _origin;                                     // камера, когда ночь пришла: от неё считается ход неба
        private static readonly Wave[] _waves = new Wave[2];
        private const int FigureStars = 6;
        private static readonly Vector4[] _corners = new Vector4[FigureStars / 2];
        private static (Vector2 At, Vector2 Way, int Age, float Hue) _meteor;     // доли экрана, px/тик

        private const float DriftX = 0.020f, DriftY = 0.005f;               // арт-пикселей неба на точку пути камеры: небо почти стоит
        private const float SkySpan = 2800f;                                // через столько px небо повторяется вбок (Sky.png)
        private const float SeaAbove = 100f, SeaFollow = 0.10f, SeaLowest = 0.82f;      // горизонт над землёй, px; доля, на которую он уходит вниз при взлёте; ниже этой доли кадра не опускается

        // Созвездие телескопа на этом небе: какое, где (px от середины экрана: над рукавом, чтобы линии не спорили с ним), насколько наклонено
        private static readonly (int Figure, float X, float Y, float Lean)[] Beasts =
        {
            (5, -410f, -424f, -0.16f), (1, 770f, -428f, 0.22f), (0, 150f, -478f, -0.12f), (4, -800f, -372f, 0.16f), (3, 1130f, -310f, -0.20f), (2, -1190f, -300f, 0.10f),
        };
        private static readonly float[] _stirred = new float[6];            // вспышка созвездия от волны, 0..1

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _effect = Mod.Assets.Request<Effect>("Assets/Effects/WandererNight");
            _noise = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Vfx/SwampNoise");
            _skyArt = ModContent.Request<Texture2D>("SoADev/Common/Backgrounds/WandererNight/Sky");
            _bankArt = ModContent.Request<Texture2D>("SoADev/Common/Backgrounds/WandererNight/Bank");
            On_Main.DoDraw_WallsAndBlacks += DrawBehindWalls;
        }

        public override void Unload()
        {
            _effect = null;
            _noise = _skyArt = _bankArt = null;
        }

        public override void ClearWorld()
        {
            _now = default;
            _fade = _sky = _light = _ground = 0f;
            _since = 999;
            Array.Clear(_waves);
            Array.Clear(_stirred);
        }

        internal static void Show(in View view)
        {
            if (_fade <= 0f)
            {
                _sky = view.Sky;
                _light = view.Light;
                _lamp = view.Lamp;
                _origin = Main.screenPosition;
            }
            _now = view;
            _since = 0;
        }

        // Сильный удар: по небу бежит волна света. power 0..1
        internal static void Pulse(Vector2 at, float power)
        {
            if (Main.dedServ)
                return;
            int oldest = _waves[0].Power <= 0f || _waves[0].Radius > _waves[1].Radius ? 0 : 1;
            _waves[oldest] = new Wave { At = at, Radius = 20f, Power = power };
        }

        private static bool Ready => _effect is { IsLoaded: true } && _noise is { IsLoaded: true } && _skyArt is { IsLoaded: true } && _bankArt is { IsLoaded: true };

        // Под землёй неба не видно
        private static bool Above => Main.LocalPlayer.Center.Y < Main.worldSurface * 16.0;

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;
            bool held = ++_since <= LostTicks && Above;
            _fade = MathHelper.Clamp(_fade + (held ? FadeIn : -FadeOut), 0f, 1f);
            if (_fade <= 0f)
            {
                _ground = 0f;
                return;
            }
            _sky = MathHelper.Lerp(_sky, _now.Sky, 0.05f);
            _light = MathHelper.Lerp(_light, held ? _now.Light : 0f, 0.08f);
            _lamp = Vector2.Lerp(_lamp, _now.Lamp, 0.14f);
            FindGround();
            for (int i = 0; i < _waves.Length; i++)
            {
                if (_waves[i].Power <= 0f)
                    continue;
                _waves[i].Radius += WaveSpeed;
                _waves[i].Power -= 1f / (WaveReach / WaveSpeed);
            }
            for (int i = 0; i < Beasts.Length; i++)
            {
                Vector2 at = Main.screenPosition + BeastAt(i);
                float hit = 0f;
                foreach (Wave wave in _waves)
                {
                    if (wave.Power > 0f && MathF.Abs(Vector2.Distance(wave.At, at) - wave.Radius) < 60f)
                        hit = 1f;
                }
                _stirred[i] = MathF.Max(hit, _stirred[i] - 0.016f);
            }
            if (_meteor.Age > 0 && ++_meteor.Age > MeteorTicks)
                _meteor.Age = 0;
            if (--_toMeteor <= 0)
            {
                _toMeteor = Main.rand.Next(MeteorLeast, MeteorMost);
                float side = Main.rand.NextBool() ? 1f : -1f;
                _meteor = (new Vector2(0.5f - side * Main.rand.NextFloat(0.05f, 0.42f), Main.rand.NextFloat(0.02f, 0.30f)),
                    new Vector2(side * Main.rand.NextFloat(13f, 19f), Main.rand.NextFloat(4f, 9f)), 1, Main.rand.NextFloat());
            }
        }

        // Средняя высота земли под кадром. Вода и лава — тоже земля; деревья и платформы — нет
        private static void FindGround()
        {
            if (_ground > 0f && --_toGround > 0)
            {
                _ground = MathHelper.Lerp(_ground, _groundWant, 0.04f);
                return;
            }
            _toGround = GroundEvery;
            Point me = Main.LocalPlayer.Center.ToTileCoordinates();
            float sum = 0f;
            int count = 0;
            for (int x = me.X - 42; x <= me.X + 42; x += 12)
            {
                int y = SurfaceAt(x, me.Y - 26, 80);
                if (y < 0)
                    continue;
                sum += y * 16f;
                count++;
            }
            _groundWant = count > 0 ? sum / count : _ground > 0f ? _ground : Main.LocalPlayer.Bottom.Y;
            if (_ground <= 0f)
                _ground = _groundWant;
        }

        // Первая от y вниз клетка, на которую можно встать; -1 — за deep клеток её нет или y уже внутри
        internal static int SurfaceAt(int x, int y, int deep)
        {
            for (int k = 0; k < deep; k++)
            {
                if (!WorldGen.InWorld(x, y + k, 2))
                    return -1;
                Tile tile = Main.tile[x, y + k];
                if (tile.LiquidAmount > 64 || tile.HasUnactuatedTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType])
                    return k == 0 ? -1 : y + k;
            }
            return -1;
        }

        private static float Share => Main.gameMenu ? 0f : _fade * _fade * (3f - 2f * _fade);

        public override void ModifySunLightColor(ref Color tileColor, ref Color backgroundColor)
        {
            float share = Share * _sky;
            if (share <= 0f || CloakArenaView.Watching)
                return;
            tileColor = Color.Lerp(tileColor, GroundLight, share);
            backgroundColor = Color.Lerp(backgroundColor, BackLight, share);
        }

        // ---------- РИСУНОК ----------

        private static void DrawBehindWalls(On_Main.orig_DoDraw_WallsAndBlacks orig, Main self)
        {
            if (_fade > 0f && Ready && !Main.gameMenu && !CloakArenaView.Watching && Main.BackgroundEnabled)
            {
                SpriteBatch sb = Main.spriteBatch;
                sb.End();
                DrawNight(sb);
                if (_sky > 0.02f)
                {
                    SoAVfx.BeginPixelDeferred(BeginWorld(sb));
                    VoidWanderer.OnScreen(() =>
                    {
                        DrawBeasts(sb);
                        DrawMeteor(sb);
                    });
                    sb.End();
                }
                SoAVfx.BeginPixelDeferred(BeginWorld(sb));
                DrawMotes(sb);
                sb.End();
                BeginWorld(sb);
            }
            orig(self);
        }

        private static SpriteBatch BeginWorld(SpriteBatch sb)
        {
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
            return sb;
        }

        private static EffectParameterCollection Begin(SpriteBatch sb)
        {
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, Main.Rasterizer, null, Main.Transform);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[1] = _noise.Value;
            device.SamplerStates[1] = SamplerState.LinearWrap;
            EffectParameterCollection p = _effect.Value.Parameters;
            p["uTime"]?.SetValue(Main.GlobalTimeWrappedHourly);
            return p;
        }

        // На сколько ушло небо, арт-пиксели. Целые: картинка, звёзды и созвездия стоят на одной сетке и не дрожат друг о друга
        private static Vector2 SkyDrift
        {
            get
            {
                Vector2 path = Main.screenPosition - _origin;
                return new Vector2(MathF.Floor(path.X * DriftX), MathF.Floor(path.Y * DriftY));
            }
        }

        // Линия горизонта, px от верха кадра
        private static float Sea
        {
            get
            {
                float stand = Main.screenHeight / 2f + Player.defaultHeight / 2f, rise = _ground - Main.screenPosition.Y - stand;     // rise — насколько земля ниже, чем когда на ней стоишь
                return MathF.Min(stand - SeaAbove + rise * SeaFollow, Main.screenHeight * SeaLowest);
            }
        }

        // Земля в кадре, px от его верха: по ней стелется туман. Глубже середины неба не опускается
        private static float Horizon => MathHelper.Max(_ground - Main.screenPosition.Y, Main.screenHeight * 0.36f);

        private static void DrawNight(SpriteBatch sb)
        {
            EffectParameterCollection p = Begin(sb);
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.Textures[2] = _skyArt.Value;
            device.Textures[3] = _bankArt.Value;
            device.SamplerStates[2] = device.SamplerStates[3] = SamplerState.PointWrap;
            Vector2 size = new(Main.screenWidth, Main.screenHeight);
            p["uSize"]?.SetValue(size);
            p["uShift"]?.SetValue(Main.screenPosition - _origin);
            p["uDrift"]?.SetValue(SkyDrift);
            p["uSea"]?.SetValue(Sea);
            p["uFloor"]?.SetValue((float)Main.worldSurface * 16f - Main.screenPosition.Y);
            p["uFade"]?.SetValue(Share);
            p["uSky"]?.SetValue(_sky);
            p["uGround"]?.SetValue(Horizon);
            p["uDeep"]?.SetValue(_now.Deep);
            p["uLamp"]?.SetValue(new Vector4(_lamp - Main.screenPosition, _light, 620f));
            p["uWaveA"]?.SetValue(WaveIn(_waves[0]));
            p["uWaveB"]?.SetValue(WaveIn(_waves[1]));
            _effect.Value.CurrentTechnique.Passes["NightPass"].Apply();
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, Vector2.Zero, null, Color.White, 0f, Vector2.Zero, size / quad.Size(), SpriteEffects.None, 0f);
            sb.End();
        }

        private static Vector4 WaveIn(in Wave wave) => new(wave.At - Main.screenPosition, wave.Radius, MathF.Max(0f, wave.Power));

        // Середина созвездия, точки экрана: прибита к небу, от земли и высоты полёта не зависит
        private static Vector2 BeastAt(int i)
        {
            (_, float x, float y, _) = Beasts[i];
            Vector2 drift = SkyDrift * 2f;
            float across = Wrap(x - drift.X + SkySpan / 2f, SkySpan) - SkySpan / 2f;     // ушло за край — выйдет с другого вместе с картинкой
            return VoidWanderer.Snap(new Vector2(Main.screenWidth, Main.screenHeight) / 2f) + new Vector2(across, y - drift.Y);
        }

        // Рисовать внутри VoidWanderer.OnScreen
        private static void DrawBeasts(SpriteBatch sb)
        {
            float time = Main.GlobalTimeWrappedHourly;
            for (int i = 0; i < Beasts.Length; i++)
            {
                Vector2 middle = BeastAt(i);
                (int figure, _, _, float lean) = Beasts[i];
                TelescopeView.Figure shape = TelescopeView.Figures[figure];
                (float sin, float cos) = MathF.SinCos(lean + 0.02f * MathF.Sin(time * 0.2f + i));
                Vector2 Point(int k)
                {
                    (float x, float y, _) = shape.Stars[k];
                    return VoidWanderer.Snap(middle + new Vector2(x * cos - y * sin, x * sin + y * cos) * 2.1f);
                }
                float show = Share * _sky, stir = _stirred[i] * _stirred[i];
                Color line = VoidWanderer.LineColor * (show * (0.24f + 0.05f * MathF.Sin(time * 0.6f + i * 1.9f) + 0.62f * stir));
                foreach ((int a, int b) in shape.Links)
                    VoidWanderer.DrawLink(sb, Point(a), Point(b), 1f, line, 0);
                for (int k = 0; k < shape.Stars.Length; k++)
                {
                    int size = shape.Stars[k].Size;
                    float twinkle = 0.5f + 0.5f * MathF.Sin(time * (1.3f + k % 4 * 0.5f) + k * 2.1f + i);
                    VoidWanderer.DrawStar(sb, Point(k), size + 1, warm: false, twinkle, stir * 0.8f, show * (0.42f + 0.18f * size + 0.4f * stir));
                }
            }
        }

        private static void DrawMeteor(SpriteBatch sb)
        {
            if (_meteor.Age <= 0)
                return;
            const int tail = 30;
            float t = _meteor.Age / (float)MeteorTicks, light = MathF.Sin(MathF.Min(1f, t * 1.15f) * MathHelper.Pi) * Share * _sky;
            Vector2 head = _meteor.At * new Vector2(Main.screenWidth, Main.screenHeight) + _meteor.Way * _meteor.Age;
            Vector2 back = -Vector2.Normalize(_meteor.Way) * 4f;
            for (int k = tail; k >= 0; k--)
            {
                float left = 1f - k / (tail + 1f);
                Color color = k < 3 ? Color.White : Color.Lerp(VoidWanderer.RayTip, VoidWanderer.RayColor, left);
                VoidWanderer.Pixels(sb, VoidWanderer.Snap(head + back * k), k < 5 ? 4 : 2, 2, color * (light * left));
            }
        }

        // Звёздная пыль в воздухе: медленно всплывает, ближняя быстрее уходит за камерой. Место считается от камеры, памяти не нужно
        private static void DrawMotes(SpriteBatch sb)
        {
            float time = Main.GlobalTimeWrappedHourly, wide = Main.screenWidth + 80f, tall = Main.screenHeight + 80f;
            for (int i = 0; i < MoteCount; i++)
            {
                float a = Hash(i), b = Hash(i + 57), c = Hash(i + 113), depth = 0.35f + 0.65f * c;
                float x = a * wide + MathF.Sin(time * (0.2f + 0.3f * b) + i) * 26f - Main.screenPosition.X * depth, y = b * tall - time * (7f + 15f * c) - Main.screenPosition.Y * depth;
                Vector2 at = new(Wrap(x, wide) - 40f, Wrap(y, tall) - 40f);
                float low = MathHelper.Clamp(1.15f - (Horizon - at.Y) / (Main.screenHeight * 0.62f), 0f, 1f);
                float blink = 0.5f + 0.5f * MathF.Sin(time * (1.1f + 1.7f * a) + i * 2.3f);
                float near = MathHelper.Clamp(1f - Vector2.Distance(at + Main.screenPosition, _lamp) / 560f, 0f, 1f) * _light;
                float light = Share * low * blink * (0.20f + 0.45f * c + 0.5f * near) * MathHelper.Lerp(0.55f, 1f, _sky);
                if (light < 0.04f)
                    continue;
                Color color = Color.Lerp(VoidWanderer.RayColor, VoidWanderer.IrisColor(a + time * 0.03f), 0.55f) * light;
                Vector2 spot = VoidWanderer.Snap(at + Main.screenPosition);
                if (c > 0.86f)
                    VoidWanderer.Cross(sb, spot, 1, color);
                else
                    VoidWanderer.Pixels(sb, spot, 2, 2, color);
            }
        }

        private static float Wrap(float v, float span) => (v % span + span) % span;

        private static float Hash(int i) => MathF.Abs(MathF.Sin(i * 12.9898f + 4.1f) * 43758.547f) % 1f;

        // ---------- РОСЧЕРК ----------

        // Летящая комета и её след от from до to: head — где голова, в долях пути, age — возраст следа 0..1, wide — полуширина, px. Батч — пиксельный, таким и останется. false — нечем рисовать
        internal static bool DrawComet(SpriteBatch sb, Vector2 from, Vector2 to, float head, float age, float wide, float seed)
        {
            if (!Ready)
                return false;
            Vector2 way = to - from;
            float length = way.Length();
            if (length < 1f || age >= 1f)
                return true;
            way /= length;
            Vector2 corner = VoidWanderer.Snap(Main.screenPosition) - new Vector2(2f), size = new(Main.screenWidth + 6f, Main.screenHeight + 6f);
            VoidWanderer.Shaded(sb, () =>
            {
                EffectParameterCollection p = Begin(sb);
                p["uSize"]?.SetValue(size);
                p["uShift"]?.SetValue(corner);
                p["uComet"]?.SetValue(new Vector4(from - corner, way.X, way.Y));
                p["uTrail"]?.SetValue(new Vector4(length, head * length, wide, age));
                p["uSeed"]?.SetValue(seed);
                Stamp(sb, "CometPass", corner, size);
            });
            return true;
        }

        // ---------- СОЗВЕЗДИЕ ----------

        // Струна от a до b, выгнутая посередине на bend: heat — жар 0..1, flash — вспышка перед ударом, age — распад 0..1. Батч — пиксельный
        internal static bool DrawCord(SpriteBatch sb, Vector2 a, Vector2 b, float bend, float wide, float heat, float flash, float age, float seed)
        {
            if (!Ready)
                return false;
            Vector2 way = b - a;
            float length = way.Length();
            if (length < 12f || age >= 1f)
                return true;
            way /= length;
            float spare = wide * 4f + MathF.Abs(bend) + 8f;
            Vector2 corner = VoidWanderer.Snap(Vector2.Min(a, b) - new Vector2(spare)), size = VoidWanderer.Snap(Vector2.Max(a, b) + new Vector2(spare)) - corner;
            VoidWanderer.Shaded(sb, () =>
            {
                EffectParameterCollection p = Begin(sb);
                p["uSize"]?.SetValue(size);
                p["uComet"]?.SetValue(new Vector4(a - corner, way.X, way.Y));
                p["uTrail"]?.SetValue(new Vector4(length, 0f, wide, 0f));
                p["uCord"]?.SetValue(new Vector4(bend, heat, flash, age));
                p["uSeed"]?.SetValue(seed);
                Stamp(sb, "CordPass", corner, size);
            });
            return true;
        }

        // Внутренность фигуры из шести звёзд: charge — насколько раскрылась 0..1, hit — удар, от 1 к 0
        internal static bool DrawFigure(SpriteBatch sb, Vector2[] stars, float charge, float hit, float seed)
        {
            if (!Ready || stars.Length != FigureStars)
                return false;
            Vector2 low = stars[0], high = stars[0];
            foreach (Vector2 star in stars)
            {
                low = Vector2.Min(low, star);
                high = Vector2.Max(high, star);
            }
            Vector2 corner = VoidWanderer.Snap(low - new Vector2(4f)), size = VoidWanderer.Snap(high + new Vector2(4f)) - corner;
            for (int i = 0; i < _corners.Length; i++)
                _corners[i] = new Vector4(stars[i * 2] - corner, stars[i * 2 + 1].X - corner.X, stars[i * 2 + 1].Y - corner.Y);
            VoidWanderer.Shaded(sb, () =>
            {
                EffectParameterCollection p = Begin(sb);
                p["uSize"]?.SetValue(size);
                p["uShift"]?.SetValue(corner - _origin);
                p["uCorners"]?.SetValue(_corners);
                p["uCord"]?.SetValue(new Vector4(charge, hit, 0f, 0f));
                p["uSeed"]?.SetValue(seed);
                Stamp(sb, "FigurePass", corner, size);
            });
            return true;
        }

        private static void Stamp(SpriteBatch sb, string pass, Vector2 corner, Vector2 size)
        {
            _effect.Value.CurrentTechnique.Passes[pass].Apply();
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, corner - Main.screenPosition, null, Color.White, 0f, Vector2.Zero, size / quad.Size(), SpriteEffects.None, 0f);
            sb.End();
        }
    }
}
