using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics.Particles
{
    // Крупные формы удара (шейдер CrabImpact.fx): кадр удара, вал пыли по грунту, ударное кольцо,
    // столб грунта, штрихи скорости, звуковой серп рога. Частицы дают массу и разлёт, а эти формы — силуэт удара,
    // который читается с первого взгляда. Всё на сетке 2 px.
    //
    // Слои (рисует SoAParticles): король всегда впереди своих эффектов, иначе туша тонет в них.
    //   ПОД NPC: пыль, столбы, кольца, штрихи, крупные звёзды → клубы пыли → NPC;
    //   ПОСЛЕ ванильной пыли: частицы → мелкие звёзды (искры попаданий, выстрел) → телеграфы.
    // Чистая косметика на клиенте: живёт сама, владельца не помнит.
    public class SoAImpactFx : ModSystem
    {
        public enum Kind : byte { Burst, Dust, Arc, Pillar, Smear, Horn, Crown, Shock, Plume }

        private struct Fx
        {
            public Kind Kind;
            public Vector2 Position;  // центр формы; при Half — точка на грунте (низ квада)
            public Vector2 Size;
            public Color Main;
            public Color Second;
            public float Seed;
            public float Dir;
            public bool Half;
            public bool Lit;          // освещать миром (пыль, грунт)
            public int Delay;
            public int Life;
            public int MaxLife;
            public Vector2 Velocity;
            public bool Reverse;      // играть от конца к началу: кольцо стягивается к точке
            public Vector2 Axis;      // Horn: ось звука в мире (y вниз)
            public bool Clear;        // Crown: чистая вода
            public float Spread;      // Horn: полуугол конуса, рад
            public float Floor;       // Shock: px от центра до грунта под ним
            public Vector2 Walls;     // Dust: px от точки удара до стены слева и справа
            public Func<Vector2> Anchor; // Burst, Shock: едет за этой точкой; null — стоит в мире
        }

        private const int MaxFx = 96;
        private static readonly Fx[] _fx = new Fx[MaxFx];
        private static int _count;

        public override void Unload() => _count = 0;
        public override void OnWorldUnload() => _count = 0;

        private static ref Fx Allocate(out bool ok)
        {
            ok = !Main.dedServ && _count < MaxFx;
            if (!ok)
                return ref _fx[0];
            _fx[_count] = default;
            _fx[_count].Seed = Main.rand.NextFloat(100f);
            return ref _fx[_count++];
        }

        private static Vector2 Snap(Vector2 v) => new(MathF.Floor(v.X / 2f) * 2f, MathF.Floor(v.Y / 2f) * 2f);

        // Кадр удара. half — удар о грунт: точка at лежит на поверхности, звезда раскрывается вверх.
        // size — полный размах в px. hot — основной тон, rim — кромка. anchor — точка, за которой вспышка едет
        public static void Burst(Vector2 at, float size, Color hot, Color rim, int life = 10, bool half = false, int delay = 0, Func<Vector2> anchor = null)
        {
            ref Fx f = ref Allocate(out bool ok);
            if (!ok)
                return;
            f.Kind = Kind.Burst;
            f.Position = at;
            f.Size = half ? new Vector2(size, size * 0.5f) : new Vector2(size);
            f.Main = hot;
            f.Second = rim;
            f.Half = half;
            f.Delay = delay;
            f.Anchor = anchor;
            f.Life = f.MaxLife = life;
        }

        // Вал пыли: ground — точка удара на поверхности, width — полный размах к концу жизни
        public static void Dust(Vector2 ground, float width, float height, Color dust, Color shade, int life = 54, int delay = 0)
        {
            ref Fx f = ref Allocate(out bool ok);
            if (!ok)
                return;
            f.Kind = Kind.Dust;
            f.Position = SnapToSurface(ground);
            f.Size = new Vector2(width, height);
            f.Main = dust;
            f.Second = shade;
            f.Half = true;
            f.Lit = true;
            f.Delay = delay;
            f.Life = f.MaxLife = life;
            f.Walls = new Vector2(ToWall(f.Position, -1, width * 0.5f), ToWall(f.Position, 1, width * 0.5f));
        }

        // Сколько вал пройдёт в сторону dir: стена в три тайла его останавливает, ступенька и бугор — нет
        private const int WallTiles = 3;

        private static float ToWall(Vector2 ground, int dir, float reach)
        {
            int row = (int)MathF.Round(ground.Y / 16f) - 1;
            for (int x = (int)(ground.X / 16f); ; x += dir)
            {
                float edge = dir > 0 ? x * 16f - ground.X : ground.X - (x + 1) * 16f;
                if (edge >= reach)
                    return reach;
                int solid = 0;
                while (solid < WallTiles && WorldGen.InWorld(x, row - solid, 2) && WorldGen.SolidTile(x, row - solid))
                    solid++;
                if (solid == WallTiles)
                    return Math.Max(edge, 0f);
            }
        }

        // Ударное кольцо. half — полукольцо над грунтом
        public static void Arc(Vector2 at, float size, Color core, Color rim, int life = 18, bool half = false, int delay = 0, Vector2 velocity = default, bool reverse = false)
        {
            ref Fx f = ref Allocate(out bool ok);
            if (!ok)
                return;
            f.Kind = Kind.Arc;
            f.Position = at;
            f.Size = half ? new Vector2(size, size * 0.5f) : new Vector2(size);
            f.Main = core;
            f.Second = rim;
            f.Half = half;
            f.Delay = delay;
            f.Velocity = velocity;
            f.Reverse = reverse;
            f.Life = f.MaxLife = life;
        }

        // Рваный ударный фронт короля (CrabSurge.fx): те же параметры, что у Arc. В воздухе фронт полный,
        // но под грунт не заходит: ниже поверхности под центром он не рисуется
        public static void Shock(Vector2 at, float size, Color core, Color rim, int life = 18, bool half = false, int delay = 0, Vector2 velocity = default, bool reverse = false, Func<Vector2> anchor = null)
        {
            ref Fx f = ref Allocate(out bool ok);
            if (!ok)
                return;
            f.Kind = Kind.Shock;
            f.Position = at;
            f.Size = half ? new Vector2(size, size * 0.5f) : new Vector2(size);
            f.Main = core;
            f.Second = rim;
            f.Half = half;
            f.Delay = delay;
            f.Velocity = velocity;
            f.Reverse = reverse;
            f.Anchor = anchor;
            f.Floor = half ? 0f : FloorBelow(at, size * 0.5f);
            f.Life = f.MaxLife = life;
        }

        // Звук пасти: тот же рваный фронт, но серпом в конусе. axis и spread — как у Horn
        public static void Roar(Vector2 at, float size, Vector2 axis, float spread, Color core, Color rim, int life = 20, int delay = 0)
        {
            int index = _count;
            Shock(at, size, core, rim, life, delay: delay);
            if (_count == index)
                return;
            _fx[index].Axis = axis;
            _fx[index].Spread = spread;
        }

        // Выброс грунта круглыми комьями, а без освещения (lit: false) — всплеск воды языками
        // (CrabSurge.fx). Параметры — как у Pillar
        public static void Plume(Vector2 ground, float width, float height, Color body, Color shade, int life = 46, bool lit = true, int delay = 0)
        {
            ref Fx f = ref Allocate(out bool ok);
            if (!ok)
                return;
            f.Kind = Kind.Plume;
            f.Position = lit ? SnapToSurface(ground) : SplashSurface(ground);
            f.Size = new Vector2(width * PlumeWidth, height * PlumeHeight);
            f.Main = body;
            f.Second = shade;
            f.Half = true;
            f.Lit = lit;
            f.Delay = delay;
            f.Life = f.MaxLife = life;
        }

        // Вода бьёт с поверхности воды, её не ищем. На суше основание ставим на грунт, если он совсем
        // рядом: иначе пена висит полоской над песком
        private static Vector2 SplashSurface(Vector2 at)
        {
            Point tile = at.ToTileCoordinates();
            if (!WorldGen.InWorld(tile.X, tile.Y, 4) || Main.tile[tile.X, tile.Y].LiquidAmount > 0)
                return at;
            float drop = FloorBelow(at, SplashSnapRange);
            return Math.Abs(drop) <= SplashSnapRange ? at + new Vector2(0f, drop) : at;
        }

        private const float SplashSnapRange = 24f;
        private const float PlumeWidth = 1.25f;  // у выброса есть шапка и юбка: ему нужен запас по краям
        private const float PlumeHeight = 1.1f;
        private const float NoFloor = 100000f;

        private static float FloorBelow(Vector2 at, float radius)
        {
            int x = (int)(at.X / 16f);
            int start = (int)(at.Y / 16f);
            // Центр ушёл в грунт (туша наполовину под землёй): поверхность выше него
            for (int y = start; y > start - 8 && WorldGen.InWorld(x, y, 2) && IsGround(x, y); y--)
            {
                if (!IsGround(x, y - 1))
                    return y * 16f - at.Y;
            }
            for (int y = Math.Max(start, 1); y <= start + (int)(radius / 16f) + 1; y++)
            {
                if (WorldGen.InWorld(x, y, 2) && IsGround(x, y) && !IsGround(x, y - 1))
                    return y * 16f - at.Y;
            }
            return NoFloor;
        }

        // Столб грунта или воды из точки на поверхности. lit — освещать миром (грунт), вода светится сама
        public static void Pillar(Vector2 ground, float width, float height, Color body, Color shade, int life = 46, bool lit = true, int delay = 0)
        {
            ref Fx f = ref Allocate(out bool ok);
            if (!ok)
                return;
            f.Kind = Kind.Pillar;
            f.Position = lit ? SnapToSurface(ground) : ground; // вода бьёт с поверхности воды, её не ищем
            f.Size = new Vector2(width, height);
            f.Main = body;
            f.Second = shade;
            f.Half = true;
            f.Lit = lit;
            f.Delay = delay;
            f.Life = f.MaxLife = life;
        }

        // Штрихи скорости: center — середина полосы позади туши, dir — куда она движется
        public static void Smear(Vector2 center, float length, float height, int dir, Color head, Color tail, int life = 12, Vector2 velocity = default)
        {
            ref Fx f = ref Allocate(out bool ok);
            if (!ok)
                return;
            f.Kind = Kind.Smear;
            f.Position = center;
            f.Size = new Vector2(length, height);
            f.Main = head;
            f.Second = tail;
            f.Dir = dir >= 0 ? 1f : -1f;
            f.Velocity = velocity;
            f.Life = f.MaxLife = life;
        }

        // Звуковой серп рога: дуга бежит от раструба at по оси axis (мир, единичный) в конусе
        // полуугла spread. size — полный размах квада: фронт доходит до size/2
        public static void Horn(Vector2 at, float size, Vector2 axis, float spread, Color core, Color rim, int life = 20, int delay = 0, Vector2 velocity = default)
        {
            ref Fx f = ref Allocate(out bool ok);
            if (!ok)
                return;
            f.Kind = Kind.Horn;
            f.Position = at;
            f.Size = new Vector2(size);
            f.Axis = axis;
            f.Spread = spread;
            f.Main = core;
            f.Second = rim;
            f.Delay = delay;
            f.Velocity = velocity;
            f.Life = f.MaxLife = life;
        }

        // Всплеск красной воды (BloodWater.fx): столб раскалывается на два гребня, они расходятся и оседают.
        // lean -1..1 — в какую сторону гребень выше, 0 — оба равны. onGround — искать грунт под точкой;
        // false — точка уже на поверхности (волна бежит и по воде)
        // clear — чистая вода вместо красной
        public static void Crown(Vector2 at, float width, float height, float lean, int life = 28, bool onGround = true, bool clear = false)
        {
            ref Fx f = ref Allocate(out bool ok);
            if (!ok)
                return;
            f.Kind = Kind.Crown;
            f.Position = onGround ? SnapToSurface(at) : at;
            f.Size = new Vector2(width, height);
            f.Main = f.Second = Color.White;
            f.Dir = lean;
            f.Clear = clear;
            f.Half = true;
            f.Life = f.MaxLife = life;
        }

        // Вода крови светлее мира, как и спрайт волны: ночью она должна читаться
        public static Vector3 BloodWaterLight(Vector2 world)
            => Vector3.Lerp(Lighting.GetColor(world.ToTileCoordinates()).ToVector3(), Vector3.One, 0.45f);

        // Вал и столб стоят на грунте, а не там, где была нижняя кромка хитбокса: на присяде,
        // в провале и в воздухе она висела на середине туши. Ищем верх твёрдого тайла под точкой
        // (начиная чуть выше — точка могла уйти в грунт); нет грунта рядом — оставляем как есть
        private const int SurfaceSearchUpTiles = 4;
        private const int SurfaceSearchDownTiles = 14;

        private static Vector2 SnapToSurface(Vector2 at)
        {
            int x = (int)(at.X / 16f);
            if (x < 0 || x >= Main.maxTilesX)
                return at;
            int start = (int)(at.Y / 16f) - SurfaceSearchUpTiles;
            for (int y = Math.Max(start, 1); y <= start + SurfaceSearchUpTiles + SurfaceSearchDownTiles && y < Main.maxTilesY; y++)
            {
                if (IsGround(x, y) && !IsGround(x, y - 1))
                    return new Vector2(at.X, y * 16f);
            }
            return at;
        }

        private static bool IsGround(int x, int y)
        {
            Tile t = Main.tile[x, y];
            return t.HasUnactuatedTile && (Main.tileSolid[t.TileType] || Main.tileSolidTop[t.TileType]);
        }

        // Мелкие вспышки (искра попадания, выстрел, клешня) — поверх всего, остальное — под NPC
        private const float FrontBurstMaxSize = 160f;

        // Звук рога идёт поверх всех: волна проходит сквозь врагов
        private static bool BehindNpcs(in Fx f) => f.Kind != Kind.Horn && (f.Kind != Kind.Burst || f.Size.X >= FrontBurstMaxSize);

        public override void PostUpdateDusts()
        {
            if (Main.dedServ)
                return;
            for (int i = _count - 1; i >= 0; i--)
            {
                ref Fx f = ref _fx[i];
                if (f.Delay > 0)
                {
                    f.Delay--;
                    continue;
                }
                f.Position += f.Velocity;
                if (f.Anchor != null)
                    f.Position = f.Anchor();
                if (--f.Life <= 0)
                    _fx[i] = _fx[--_count];
            }
        }

        private static readonly string[] ShaderKeys =
        {
            "SoADev:ImpactBurst", "SoADev:ImpactDust", "SoADev:ImpactArc", "SoADev:ImpactPillar", "SoADev:ImpactSmear", "SoADev:ImpactHorn",
            "SoADev:BloodCrown", "SoADev:CrabShock", "SoADev:CrabPlume",
        };
        private const string SplashKey = "SoADev:CrabSplash"; // Plume без освещения — вода, у неё своя форма

        // Всплеск рисуется полосами по тайлу, каждая стоит на своей поверхности: у ступеньки и у кромки
        // воды он не висит в воздухе плоским дном. Где в пределах CrownStepTiles опоры нет, воды нет
        private const int CrownStepTiles = 3;

        private static void DrawCrown(SpriteBatch sb, MiscShaderData shader, Texture2D quad, Vector2 topLeft, Vector2 size)
        {
            float bottom = topLeft.Y + size.Y;
            float right = topLeft.X + size.X;
            for (float x = topLeft.X; x < right;)
            {
                int tileX = (int)MathF.Floor(x / 16f);
                float next = Math.Min((tileX + 1) * 16f, right);
                if (TryGetStep(tileX, bottom, out float surface))
                {
                    shader.Shader.Parameters["uSpan"]?.SetValue(new Vector2(x - topLeft.X, next - topLeft.X) / size.X);
                    shader.Apply();
                    sb.Draw(quad, Snap(new Vector2(x, surface - size.Y)) - Main.screenPosition, null, Color.White, 0f, Vector2.Zero,
                        new Vector2(next - x, size.Y) / quad.Size(), SpriteEffects.None, 0f);
                }
                x = next;
            }
        }

        // Ближайшая к bottom поверхность столбца: верх блока, платформы или воды
        private static bool TryGetStep(int x, float bottom, out float surface)
        {
            int row = (int)MathF.Round(bottom / 16f);
            for (int step = 0; step <= CrownStepTiles * 2; step++)
            {
                // 0, +1, -1, +2, -2…: ровное место важнее соседней ступеньки
                int y = row + (step % 2 == 1 ? (step + 1) / 2 : -step / 2);
                if (!WorldGen.InWorld(x, y, 2) || IsGround(x, y - 1) || Main.tile[x, y - 1].LiquidAmount > 0)
                    continue;
                bool ground = IsGround(x, y);
                if (!ground && Main.tile[x, y].LiquidAmount == 0)
                    continue;
                surface = ground ? y * 16f : y * 16f + 16f - Main.tile[x, y].LiquidAmount / 16f;
                return true;
            }
            surface = 0f;
            return false;
        }

        // Вал пыли обрезан по стенам ножницами. Батч Immediate: состояние устройства можно менять между
        // отрисовками, а батч ставит своё только в Begin
        private static readonly RasterizerState WallRasterizer = new() { CullMode = CullMode.None, ScissorTestEnable = true };
        private static Rectangle _savedScissor;

        private static void BeginWalls(float x, Vector2 walls)
        {
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            int left = ToScreenX(x - walls.X, device.Viewport.Width);
            int right = ToScreenX(x + walls.Y, device.Viewport.Width);
            _savedScissor = device.ScissorRectangle;
            device.ScissorRectangle = new Rectangle(left, 0, right - left, device.Viewport.Height);
            device.RasterizerState = WallRasterizer;
        }

        private static void EndWalls()
        {
            GraphicsDevice device = Main.graphics.GraphicsDevice;
            device.ScissorRectangle = _savedScissor;
            device.RasterizerState = RasterizerState.CullNone;
        }

        private static int ToScreenX(float worldX, int width)
        {
            float x = Vector2.Transform(new Vector2(worldX - Main.screenPosition.X, 0f), Main.GameViewMatrix.TransformationMatrix).X;
            return (int)MathHelper.Clamp(MathF.Round(x), 0f, width);
        }

        // behindNpcs — слой под NPC (почти всё), иначе — мелкие вспышки поверх частиц
        internal static void Draw(SpriteBatch sb, bool behindNpcs)
        {
            if (_count == 0)
                return;

            bool begun = false;
            Texture2D quad = SoAVfx.Quad;
            for (int i = 0; i < _count; i++)
            {
                ref Fx f = ref _fx[i];
                if (BehindNpcs(f) != behindNpcs || f.Delay > 0)
                    continue;

                if (!begun)
                {
                    begun = true;
                    sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                        DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
                }

                Vector2 topLeft = f.Half
                    ? f.Position - new Vector2(f.Size.X * 0.5f, f.Size.Y)
                    : f.Position - f.Size * 0.5f;
                topLeft = Snap(topLeft);
                Vector3 light = Vector3.One;
                if (f.Lit)
                {
                    // Пыль не чернеет в тени целиком: иначе ночью удар без силуэта
                    Vector3 world = Lighting.GetColor((f.Position - new Vector2(0f, 12f)).ToTileCoordinates()).ToVector3();
                    light = Vector3.Clamp(world * 1.1f + new Vector3(0.22f), Vector3.Zero, Vector3.One);
                }

                if (f.Kind == Kind.Crown)
                {
                    light = BloodWaterLight(f.Position - new Vector2(0f, 12f));
                    // Чистую воду тёплый свет осколка красил бы в зелень: берём от него только яркость
                    if (f.Clear)
                        light = new Vector3(Math.Max(light.X, Math.Max(light.Y, light.Z)));
                }

                MiscShaderData shader = GameShaders.Misc[f.Kind == Kind.Plume && !f.Lit ? SplashKey : ShaderKeys[(int)f.Kind]];
                // Крупная звезда удара — вспышка на пол-экрана: слушается ползунка силы вспышек
                float opacity = f.Kind == Kind.Burst && f.Size.X >= 280f ? 0.4f + 0.6f * Config.SoAClientConfig.FlashScale : 1f;
                shader.UseOpacity(opacity);
                shader.UseColor(f.Main.ToVector3() * light);
                shader.UseSecondaryColor(f.Second.ToVector3() * light);
                EffectParameterCollection parameters = shader.Shader.Parameters;
                float progress = 1f - f.Life / (float)f.MaxLife;
                parameters["uProgress"]?.SetValue(f.Reverse ? 1f - progress : progress);
                parameters["uSizePx"]?.SetValue(f.Size);
                parameters["uSeed"]?.SetValue(f.Seed);
                parameters["uHalf"]?.SetValue(f.Half ? 1f : 0f);
                parameters["uDir"]?.SetValue(f.Dir);
                if (f.Kind is Kind.Shock or Kind.Plume)
                {
                    SoASurge.SetRamp(shader.Shader, SoASurge.Ramp.From(f.Main, f.Second, f.Lit), light);
                    parameters["uFloor"]?.SetValue(f.Floor);
                    parameters["uCone"]?.SetValue(new Vector4(f.Axis.X, -f.Axis.Y, f.Spread, f.Reverse ? 1f : 0f));
                }
                if (f.Kind == Kind.Horn)
                {
                    parameters["uAxis"]?.SetValue(new Vector2(f.Axis.X, -f.Axis.Y)); // в шейдере y вверх
                    parameters["uSpread"]?.SetValue(f.Spread);
                }
                if (f.Kind == Kind.Crown)
                {
                    parameters["uClear"]?.SetValue(f.Clear ? 1f : 0f);
                    DrawCrown(sb, shader, quad, topLeft, f.Size);
                    continue;
                }
                shader.Apply();
                if (f.Kind is Kind.Shock or Kind.Plume)
                    SoAVfx.BindNoise();
                bool walled = f.Kind == Kind.Dust && Math.Min(f.Walls.X, f.Walls.Y) < f.Size.X * 0.5f;
                if (walled)
                    BeginWalls(f.Position.X, f.Walls);
                sb.Draw(quad, topLeft - Main.screenPosition, null, Color.White, 0f, Vector2.Zero,
                    f.Size / quad.Size(), SpriteEffects.None, 0f);
                if (walled)
                    EndWalls();
            }

            if (begun)
                sb.End();
        }
    }
}
