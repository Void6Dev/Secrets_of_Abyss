using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;

namespace SoADev.Content.Projectiles
{
    // Вода Брызгуна (Archerfish.fx): тела летящих струй, всплески о врага и о блок, кольца
    // давления у пасти и «остатки» струи, которая уже умерла, но её вода ещё долетает
    // в стену или в цель. Чистая косметика на клиенте: очередь всплесков с фиксированной
    // длиной, тикается раз в игровой тик, рисуется одним Immediate-батчем после ванильной
    // пыли (поверх врагов: вода бьёт по ним спереди).
    public class ArcherfishFx : ModSystem
    {
        private enum Kind : byte { Ring, Splat, Wall, Remnant }

        private struct Blast
        {
            public Kind Kind;
            public Vector2 Position;
            public float Angle;
            public Vector4 Data;     // по виду: см. методы-конструкторы ниже
            public float Extra;
            public float Seed;
            public int Life;
            public int MaxLife;
        }

        private const int MaxBlasts = 64;
        private const int StreakWindowTicks = 24;   // попадания в одного врага чаще этого — серия

        private static readonly Blast[] _blasts = new Blast[MaxBlasts];
        private static int _count;

        // Серия попаданий по каждому NPC: повторные всплески тише, зато враг мокнет
        private static readonly uint[] _lastHitTick = new uint[Main.maxNPCs];
        private static readonly byte[] _streak = new byte[Main.maxNPCs];

        // ---------- очередь ----------

        // Кольцо давления: r0 → r1 px, уходит вперёд на drift px
        public static void Ring(Vector2 at, float angle, float r0, float r1, float drift, int life)
        {
            Add(Kind.Ring, at, angle, new Vector4(r0, r1, drift, 0f), 0f, life);
        }

        // Удар о врага: size — размах px, flash 0..1, angle — ход струи
        public static void Splat(Vector2 at, float angle, float size, float flash, bool pierce, int life)
        {
            Add(Kind.Splat, at, angle, new Vector4(size, flash, pierce ? 1f : 0f, 0f), 0f, life);
        }

        // Удар о блок: angle — нормаль из блока, slant — косина прихода вдоль поверхности
        public static void Wall(Vector2 at, float normalAngle, float size, float slant, int life)
        {
            Add(Kind.Wall, at, normalAngle, new Vector4(size, 1f, slant, 0f), 0f, life);
        }

        // Остаток струи: кончик стоит на месте удара, тело втягивается в него и рвётся
        public static void Remnant(Vector2 tip, float angle, float length, float halfWidth, float traveled,
            float mass, bool wet, float seed, int life)
        {
            Add(Kind.Remnant, tip, angle, new Vector4(length, halfWidth, traveled, mass), wet ? 1f : 0f, life, seed);
        }

        private static void Add(Kind kind, Vector2 at, float angle, Vector4 data, float extra, int life, float seed = -1f)
        {
            if (Main.dedServ || _count >= MaxBlasts)
                return;
            _blasts[_count++] = new Blast
            {
                Kind = kind,
                Position = at,
                Angle = angle,
                Data = data,
                Extra = extra,
                Seed = seed >= 0f ? seed : Main.rand.NextFloat(),
                Life = life,
                MaxLife = life,
            };
        }

        // Номер попадания в серии по этому NPC: 1 — первое (или после паузы)
        public static int RegisterHit(int npc)
        {
            if (npc < 0 || npc >= Main.maxNPCs)
                return 1;
            uint now = Main.GameUpdateCount;
            bool chained = _streak[npc] > 0 && now - _lastHitTick[npc] <= StreakWindowTicks;
            _streak[npc] = (byte)(chained ? Math.Min(_streak[npc] + 1, 250) : 1);
            _lastHitTick[npc] = now;
            return _streak[npc];
        }

        // ---------- жизнь ----------

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.DrawDust += DrawAfterDust;
        }

        public override void Unload() => _count = 0;

        public override void OnWorldUnload()
        {
            _count = 0;
            Array.Clear(_streak);
            Array.Clear(_lastHitTick);
        }

        public override void PostUpdateDusts()
        {
            for (int i = 0; i < _count; i++)
            {
                if (--_blasts[i].Life <= 0)
                    _blasts[i--] = _blasts[--_count];
            }
        }

        // ---------- отрисовка ----------

        private static void DrawAfterDust(On_Main.orig_DrawDust orig, Main self)
        {
            orig(self);

            int jetType = ModContent.ProjectileType<ArcherfishJet>();
            bool any = _count > 0;
            if (!any)
            {
                foreach (Projectile p in Main.ActiveProjectiles)
                {
                    if (p.type == jetType)
                    {
                        any = true;
                        break;
                    }
                }
            }
            if (!any)
                return;

            SpriteBatch sb = Main.spriteBatch;
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);

            // Остатки — под живыми струями: следующая струя летит сквозь воду предыдущей
            for (int i = 0; i < _count; i++)
            {
                ref Blast b = ref _blasts[i];
                if (b.Kind == Kind.Remnant)
                    DrawRemnant(ref b);
            }
            foreach (Projectile p in Main.ActiveProjectiles)
            {
                if (p.type == jetType && p.ModProjectile is ArcherfishJet jet)
                    jet.DrawJet();
            }
            for (int i = 0; i < _count; i++)
            {
                ref Blast b = ref _blasts[i];
                float progress = 1f - b.Life / (float)b.MaxLife;
                switch (b.Kind)
                {
                    case Kind.Ring:
                        DrawRing(ref b, progress);
                        break;
                    case Kind.Splat:
                        DrawSplat(ref b, progress);
                        break;
                    case Kind.Wall:
                        DrawWall(ref b, progress);
                        break;
                }
            }
            sb.End();
        }

        // Свет мира у точки, но вода не уходит в черноту: блестит и в пещере
        private static Vector3 WaterLight(Vector2 at)
        {
            Vector3 light = Lighting.GetColor(at.ToTileCoordinates()).ToVector3() * 1.1f;
            return Vector3.Clamp(light, new Vector3(0.5f), Vector3.One);
        }

        // Тело струи. tip — кончик головы, angle — ход, остальное — см. JetPS
        public static void DrawJet(Vector2 tip, float angle, float length, float halfWidth, float squash, float fade,
            float traveled, float age, bool wet, float mass, float seed)
        {
            Vector2 axis = angle.ToRotationVector2();
            Vector2 normal = axis.RotatedBy(MathHelper.PiOver2);
            float ahead = 12f;
            float behind = length * 1.45f + 8f;
            float side = halfWidth * 1.6f + 14f;
            Vector2 a = tip + axis * ahead + normal * side;
            Vector2 b = tip + axis * ahead - normal * side;
            Vector2 c = tip - axis * behind + normal * side;
            Vector2 d = tip - axis * behind - normal * side;
            Vector2 min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
            Vector2 max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));

            MiscShaderData shader = GameShaders.Misc["SoADev:ArcherJet"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(length, halfWidth, squash, fade));
            shader.Shader.Parameters["uB"]?.SetValue(new Vector4(traveled, age, wet ? 1f : 0f, mass));
            shader.Shader.Parameters["uC"]?.SetValue(new Vector4(WaterLight(tip), axis.X >= 0f ? 1f : -1f));
            TideSpearFx.DrawRegion(shader, min, max - min, tip, angle, seed);
        }

        private static void DrawRemnant(ref Blast blast)
        {
            float progress = 1f - blast.Life / (float)blast.MaxLife;
            float shrink = 1f - progress;
            float length = Math.Max(blast.Data.X * shrink * shrink, 4f);
            float age = blast.MaxLife - blast.Life + blast.Seed * 100f;
            DrawJet(blast.Position, blast.Angle, length, blast.Data.Y * (1f + 0.3f * progress), 1f, progress,
                blast.Data.Z, age, blast.Extra > 0f, blast.Data.W, blast.Seed);
        }

        private static void DrawRing(ref Blast blast, float progress)
        {
            float extent = blast.Data.Y + blast.Data.Z + 6f;
            MiscShaderData shader = GameShaders.Misc["SoADev:ArcherRing"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(progress, blast.Data.X, blast.Data.Y, blast.Data.Z));
            shader.Shader.Parameters["uC"]?.SetValue(new Vector4(WaterLight(blast.Position), 0f));
            TideSpearFx.DrawRegion(shader, blast.Position - new Vector2(extent), new Vector2(extent * 2f),
                blast.Position, blast.Angle, blast.Seed);
        }

        private static void DrawSplat(ref Blast blast, float progress)
        {
            float extent = blast.Data.X * 1.4f + 10f;
            MiscShaderData shader = GameShaders.Misc["SoADev:ArcherSplat"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(progress, blast.Data.X, blast.Data.Y, blast.Data.Z));
            shader.Shader.Parameters["uC"]?.SetValue(new Vector4(WaterLight(blast.Position), 0f));
            TideSpearFx.DrawRegion(shader, blast.Position - new Vector2(extent), new Vector2(extent * 2f),
                blast.Position, blast.Angle, blast.Seed);
        }

        private static void DrawWall(ref Blast blast, float progress)
        {
            float extent = blast.Data.X * 1.6f + 10f;
            MiscShaderData shader = GameShaders.Misc["SoADev:ArcherWall"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(progress, blast.Data.X, blast.Data.Y, blast.Data.Z));
            shader.Shader.Parameters["uC"]?.SetValue(new Vector4(WaterLight(blast.Position), 0f));
            TideSpearFx.DrawRegion(shader, blast.Position - new Vector2(extent), new Vector2(extent * 2f),
                blast.Position, blast.Angle, blast.Seed);
        }
    }
}
