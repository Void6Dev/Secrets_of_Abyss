using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using SoADev.Content.Tiles.Lighthouse;

namespace SoADev.Common.Graphics
{
    // Что видно в свете луча, а без него нет:
    //   - пылинки и водяная взвесь — пиксели 2x2, медленно плывут по ветру. Живут в мире, а не в луче:
    //     луч повернули — они остаются на месте и гаснут, а в новом месте загораются другие;
    //   - капли дождя — та же ванильная капля поверх, цветом луча;
    //   - блики на воде — по поверхности, на которую падает луч, бегут вспыхивающие пиксели.
    // Рисуется после воды (On_Main.DrawInfernoRings, ванильный батч уже открыт): иначе передняя
    // вода закрыла бы блики на своей поверхности. Свечение — цветом с A = 0, батч не меняется
    public partial class LighthouseBeamRenderer
    {
        private const int MaxMotes = 160;
        private const int MoteSpawnTries = 6;
        private const int MoteMinLife = 200, MoteMaxLife = 380;
        private const int MoteFadeIn = 40, MoteFadeOut = 50;
        private const float MoteBrightness = 1.7f;
        private const float MoteWind = 0.25f;           // доля ванильного ветра
        private const int MoteSparkleChance = 7;         // каждая седьмая — с крестиком на пике мерцания

        private const float RainBrightness = 1.3f;
        private const float MinVisibleLight = 0.03f;

        private const int SurfaceWalkUpTiles = 30;
        private const float MinSurfaceBrightness = 0.12f;
        private const float GlitterBand = 0.3f;          // ровная светлая полоса по поверхности
        private const float GlitterChance = 0.75f;       // при полном свете столько ячеек вспыхивают
        private const int GlitterStepTicks = 5;          // ячейка меняет состояние раз в столько тиков
        private const float GlitterStarLight = 0.35f;
        private const float GlitterStarChance = 0.05f;

        private struct Mote
        {
            public Vector2 Position;
            public Vector2 Velocity;
            public int Age;
            public int Life;
            public float Phase;
            public bool Sparkle;
        }

        // Поверхность воды под лучом: столбец тайлов, высота воды и сколько на неё падает света
        private struct Glitter
        {
            public int X;
            public float Y;
            public float Light;
        }

        private static readonly List<Mote> _motes = new(MaxMotes);
        private static readonly List<Glitter> _glitter = new();

        private static void ClearAir()
        {
            _motes.Clear();
            _glitter.Clear();
        }

        // Свет всех видимых лучей в точке
        private static float TotalLightAt(Vector2 world)
        {
            float sum = 0f;
            for (int i = 0; i < _visible.Count; i++)
            {
                LighthouseLampEntity lamp = _visible[i];
                if (lamp.Glow <= 0f || float.IsNaN(lamp.DisplayAngle))
                    continue;
                float light = LightAt(lamp, _lengths[i] * Reach(lamp), world);
                if (light > 0f)
                    sum += light * Opacity(lamp);
            }
            return sum;
        }

        private static void UpdateAir()
        {
            if (_visible.Count == 0)
            {
                ClearAir();
                return;
            }

            for (int i = _motes.Count - 1; i >= 0; i--)
            {
                Mote m = _motes[i];
                m.Age++;
                if (m.Age >= m.Life)
                {
                    _motes.RemoveAt(i);
                    continue;
                }
                // Плывёт по ветру и чуть покачивается
                m.Position += m.Velocity + new Vector2(MathF.Sin(m.Age * 0.031f + m.Phase) * 0.12f, MathF.Cos(m.Age * 0.023f + m.Phase) * 0.08f);
                _motes[i] = m;
            }

            for (int i = 0; i < _visible.Count; i++)
                SpawnMotes(_visible[i], _lengths[i] * Reach(_visible[i]));

            ScanWater();
        }

        private static void SpawnMotes(LighthouseLampEntity lamp, float length)
        {
            Vector2 dir = lamp.DisplayAngle.ToRotationVector2();
            Vector2 across = dir.RotatedBy(MathHelper.PiOver2);
            for (int k = 0; k < MoteSpawnTries && _motes.Count < MaxMotes; k++)
            {
                // Корень — чтобы пылинок было поровну на площадь: конус к концу шире
                float along = length * MathF.Sqrt(Main.rand.NextFloat());
                if (along < LampClearancePx)
                    continue;
                float halfWidth = (StartWidthPx + along * WidthPerLengthPx) * 0.5f;
                Vector2 at = lamp.Center + dir * along + across * (Main.rand.NextFloat(-0.9f, 0.9f) * halfWidth);
                if (!OnScreen(at, 16f) || InSolid(at))
                    continue;

                _motes.Add(new Mote
                {
                    Position = at,
                    Velocity = new Vector2(Main.windSpeedCurrent * MoteWind + Main.rand.NextFloat(-0.08f, 0.08f), Main.rand.NextFloat(-0.07f, 0.05f)),
                    Life = Main.rand.Next(MoteMinLife, MoteMaxLife),
                    Phase = Main.rand.NextFloat(MathHelper.TwoPi),
                    Sparkle = Main.rand.NextBool(MoteSparkleChance)
                });
            }
        }

        // Верх воды в каждом столбце экрана, куда достаёт луч
        private static void ScanWater()
        {
            _glitter.Clear();

            // Рамка вокруг всех конусов, обрезанная экраном
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < _visible.Count; i++)
            {
                LighthouseLampEntity lamp = _visible[i];
                float length = _lengths[i] * Reach(lamp);
                Vector2 dir = lamp.DisplayAngle.ToRotationVector2();
                Vector2 across = dir.RotatedBy(MathHelper.PiOver2) * ((StartWidthPx + length * WidthPerLengthPx) * 0.5f);
                Vector2 end = lamp.Center + dir * length;
                foreach (Vector2 p in stackalloc[] { lamp.Center, end + across, end - across })
                {
                    minX = Math.Min(minX, p.X);
                    minY = Math.Min(minY, p.Y);
                    maxX = Math.Max(maxX, p.X);
                    maxY = Math.Max(maxY, p.Y);
                }
            }

            int x0 = Math.Max((int)(Math.Max(minX, Main.screenPosition.X) / 16f) - 1, 2);
            int x1 = Math.Min((int)(Math.Min(maxX, Main.screenPosition.X + Main.screenWidth) / 16f) + 1, Main.maxTilesX - 3);
            int y0 = Math.Max((int)(Math.Max(minY, Main.screenPosition.Y) / 16f) - 1, 2);
            int y1 = Math.Min((int)(Math.Min(maxY, Main.screenPosition.Y + Main.screenHeight) / 16f) + 1, Main.maxTilesY - 3);

            for (int x = x0; x <= x1; x++)
            {
                for (int y = y0; y <= y1; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.LiquidAmount == 0 || tile.LiquidType != LiquidID.Water)
                        continue;

                    // Рамка могла начаться под водой: поднимаемся к настоящей поверхности
                    int top = y;
                    for (int k = 0; k < SurfaceWalkUpTiles && top > 2; k++)
                    {
                        Tile above = Main.tile[x, top - 1];
                        if (above.LiquidAmount == 0 || above.LiquidType != LiquidID.Water)
                            break;
                        top--;
                    }
                    Tile over = Main.tile[x, top - 1];
                    bool roofed = over.HasUnactuatedTile && Main.tileSolid[over.TileType] && !Main.tileSolidTop[over.TileType];
                    // Конус считается геометрией, сквозь скалу: тёмная вода в пещере под ним не бликует
                    if (!roofed && Lighting.Brightness(x, top) > MinSurfaceBrightness)
                    {
                        float surface = (top + 1f - Main.tile[x, top].LiquidAmount / 255f) * 16f;
                        float light = TotalLightAt(new Vector2(x * 16f + 8f, surface - 2f));
                        if (light > MinVisibleLight)
                            _glitter.Add(new Glitter { X = x, Y = surface, Light = light });
                    }
                    break; // в столбце только верхняя вода
                }
            }
        }

        private static void DrawAfterWater(On_Main.orig_DrawInfernoRings orig, Main self)
        {
            orig(self);
            if (_visible.Count == 0 || Main.gameMenu)
                return;

            SpriteBatch sb = Main.spriteBatch;
            Texture2D px = TextureAssets.MagicPixel.Value;
            DrawGlitter(sb, px);
            DrawMotes(sb, px);
            DrawRainInBeam(sb);
        }

        private static void DrawMotes(SpriteBatch sb, Texture2D px)
        {
            var dot = new Rectangle(0, 0, 2, 2);
            foreach (Mote m in _motes)
            {
                float light = TotalLightAt(m.Position);
                if (light < MinVisibleLight)
                    continue;

                float life = Math.Min(1f, Math.Min(m.Age / (float)MoteFadeIn, (m.Life - m.Age) / (float)MoteFadeOut));
                float twinkle = 0.55f + 0.45f * MathF.Sin(m.Age * 0.09f + m.Phase);
                float alpha = Math.Min(1f, light * life * twinkle * MoteBrightness);
                if (alpha < 0.02f)
                    continue;

                Vector2 at = Snap(m.Position - Main.screenPosition);
                sb.Draw(px, at, dot, Glow(BeamColor, alpha));

                // Пик мерцания — крестик из четырёх пикселей вокруг
                if (m.Sparkle && twinkle > 0.85f)
                {
                    Color arm = Glow(BeamColor, alpha * 0.45f);
                    sb.Draw(px, at + new Vector2(-2f, 0f), dot, arm);
                    sb.Draw(px, at + new Vector2(2f, 0f), dot, arm);
                    sb.Draw(px, at + new Vector2(0f, -2f), dot, arm);
                    sb.Draw(px, at + new Vector2(0f, 2f), dot, arm);
                }
            }
        }

        // Ванильная капля уже нарисована (DrawRain) и сдвинута на шаг: рисуем ту же поверх, цветом луча
        private static void DrawRainInBeam(SpriteBatch sb)
        {
            Texture2D tex = TextureAssets.Rain.Value;
            var frame = new Rectangle(0, 0, 2, 40);
            // Ваниль двигает каплю сразу после отрисовки, но только в активном окне или в сети (Main.DrawRain)
            bool moved = (Main.instance.IsActive || Main.netMode == NetmodeID.MultiplayerClient) && !Main.gamePaused;
            for (int i = 0; i < Main.maxRain; i++)
            {
                Rain rain = Main.rain[i];
                if (rain == null || !rain.active)
                    continue;

                Vector2 at = moved ? rain.position - rain.velocity : rain.position;
                Vector2 middle = at + new Vector2(1f, 20f * rain.scale).RotatedBy(rain.rotation);
                float light = TotalLightAt(middle);
                if (light < MinVisibleLight)
                    continue;

                frame.X = rain.type * 4;
                sb.Draw(tex, at - Main.screenPosition, frame, Glow(BeamColor, Math.Min(1f, light * RainBrightness)),
                    rain.rotation, Vector2.Zero, rain.scale, SpriteEffects.None, 0f);
            }
        }

        // Поверхность воды в луче: светлая полоса и вспыхивающие ячейки по 4 px
        private static void DrawGlitter(SpriteBatch sb, Texture2D px)
        {
            if (_glitter.Count == 0)
                return;

            var cell = new Rectangle(0, 0, 4, 2);
            var dot = new Rectangle(0, 0, 2, 2);
            uint now = Main.GameUpdateCount;
            foreach (Glitter g in _glitter)
            {
                float y = MathF.Round((g.Y - Main.screenPosition.Y) / 2f) * 2f;
                for (int k = 0; k < 4; k++)
                {
                    int cellX = g.X * 4 + k;
                    float x = MathF.Round((g.X * 16f + k * 4f - Main.screenPosition.X) / 2f) * 2f;
                    sb.Draw(px, new Vector2(x, y), cell, Glow(BeamColor, Math.Min(1f, g.Light * GlitterBand)));

                    // У каждой ячейки свой такт, чтобы поверхность не мигала разом
                    int step = (int)((now + (uint)(Hash01(cellX, 7) * GlitterStepTicks * 3)) / GlitterStepTicks);
                    float roll = Hash01(cellX, step);
                    if (roll > g.Light * GlitterChance)
                        continue;

                    float bright = Math.Min(1f, 0.5f + g.Light);
                    float offset = Hash01(cellX, step + 911) < 0.5f ? 0f : 2f;
                    sb.Draw(px, new Vector2(x + offset, y), dot, Glow(Color.White, bright));
                    sb.Draw(px, new Vector2(x + offset, y + 2f), dot, Glow(BeamColor, bright * 0.5f));

                    if (g.Light > GlitterStarLight && roll < g.Light * GlitterStarChance)
                        DrawSmallStar(sb, new Vector2(x + offset + 1f, y + 1f), Glow(BeamColor, bright * 0.8f));
                }
            }
        }

        private static void DrawSmallStar(SpriteBatch sb, Vector2 screen, Color color)
        {
            Texture2D tex = TextureAssets.Extra[ExtrasID.SharpTears].Value;
            Vector2 origin = tex.Size() / 2f;
            sb.Draw(tex, screen, null, color, MathHelper.PiOver2, origin, new Vector2(0.5f, 0.45f), SpriteEffects.None, 0f);
            sb.Draw(tex, screen, null, color, 0f, origin, new Vector2(0.5f, 0.25f), SpriteEffects.None, 0f);
        }

        // Свечение в обычном батче: цвет с A = 0 складывается с кадром
        private static Color Glow(Color color, float alpha)
        {
            Color c = color * alpha;
            c.A = 0;
            return c;
        }

        private static float Hash01(int a, int b)
        {
            uint h = (uint)(a * 374761393 + b * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216f;
        }

        private static Vector2 Snap(Vector2 v) => new(MathF.Round(v.X / 2f) * 2f, MathF.Round(v.Y / 2f) * 2f);

        private static bool OnScreen(Vector2 world, float margin) =>
            world.X > Main.screenPosition.X - margin && world.X < Main.screenPosition.X + Main.screenWidth + margin
            && world.Y > Main.screenPosition.Y - margin && world.Y < Main.screenPosition.Y + Main.screenHeight + margin;

        private static bool InSolid(Vector2 world)
        {
            int x = (int)(world.X / 16f), y = (int)(world.Y / 16f);
            if (!WorldGen.InWorld(x, y))
                return true;
            Tile t = Main.tile[x, y];
            return t.HasUnactuatedTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType];
        }
    }
}
