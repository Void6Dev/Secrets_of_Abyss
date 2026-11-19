using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;

namespace SoA.Common.Graphics.Particles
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
        public enum Kind : byte { Burst, Dust, Arc, Pillar, Smear, Horn }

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
            public float Spread;      // Horn: полуугол конуса, рад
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
        // size — полный размах в px. hot — основной тон, rim — кромка
        public static void Burst(Vector2 at, float size, Color hot, Color rim, int life = 10, bool half = false, int delay = 0)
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
                if (--f.Life <= 0)
                    _fx[i] = _fx[--_count];
            }
        }

        private static readonly string[] ShaderKeys =
        {
            "SoA:ImpactBurst", "SoA:ImpactDust", "SoA:ImpactArc", "SoA:ImpactPillar", "SoA:ImpactSmear", "SoA:ImpactHorn",
        };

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

                MiscShaderData shader = GameShaders.Misc[ShaderKeys[(int)f.Kind]];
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
                if (f.Kind == Kind.Horn)
                {
                    parameters["uAxis"]?.SetValue(new Vector2(f.Axis.X, -f.Axis.Y)); // в шейдере y вверх
                    parameters["uSpread"]?.SetValue(f.Spread);
                }
                shader.Apply();
                sb.Draw(quad, topLeft - Main.screenPosition, null, Color.White, 0f, Vector2.Zero,
                    f.Size / quad.Size(), SpriteEffects.None, 0f);
            }

            if (begun)
                sb.End();
        }
    }
}
