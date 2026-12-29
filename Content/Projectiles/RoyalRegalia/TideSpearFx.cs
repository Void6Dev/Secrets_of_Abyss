using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.Projectiles
{
    // Вода Королевского копья (TideSpear.fx): лезвие выпада с лентой и кольцом пробоя, серп
    // волны взмаха, всплеск попадания, водяной бур замаха и полёта, хвост броска, волна
    // приливного рывка. Цвета — палитра прилива, как у короля и его волн.
    // Draw* звать внутри SoAVfx.BeginPixelImmediate / EndPixelBatch. Всплески попаданий живут
    // дольше самого удара, поэтому идут очередью и рисуются после ванильной пыли.
    public class TideSpearFx : ModSystem
    {
        public static readonly Color Abyss = new(5, 23, 48);
        public static readonly Color Deep = new(9, 38, 71);
        public static readonly Color Mid = new(13, 84, 133);
        public static readonly Color Lite = new(56, 158, 199);
        public static readonly Color Crest = new(115, 209, 230);
        public static readonly Color Foam = new(225, 247, 255);

        // Случайный цвет брызг: в основном гребень и пена, изредка толща
        public static Color SprayColor() => Main.rand.Next(4) switch
        {
            0 => Lite,
            1 or 2 => Crest,
            _ => Foam,
        };

        // ---------- ЛЕЗВИЕ ВЫПАДА ----------
        // tip — острие копья, angle — направление удара. front: false — слой за древком,
        // true — передние витки спирали и передняя половина кольца (рисовать после спрайта)
        public static void DrawThrust(Vector2 tip, float angle, float length, float halfWidth, float grow, float fade,
            bool heavy, float shaft, float ring, float rush, bool front, float seed)
        {
            float ahead = length + 40f + (heavy ? 40f : 20f);
            float side = halfWidth * (heavy ? 6f : 4.5f) + 14f;
            float behind = shaft + 12f;

            // Квад охватывает лезвие впереди, древко позади и кольцо по бокам
            Vector2 axis = angle.ToRotationVector2();
            Vector2 normal = axis.RotatedBy(MathHelper.PiOver2);
            Vector2 a = tip + axis * ahead + normal * side;
            Vector2 b = tip + axis * ahead - normal * side;
            Vector2 c = tip - axis * behind + normal * side;
            Vector2 d = tip - axis * behind - normal * side;
            Vector2 min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
            Vector2 max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));

            MiscShaderData shader = GameShaders.Misc["SoADev:SpearThrust"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(length, halfWidth, grow, fade));
            shader.Shader.Parameters["uB"]?.SetValue(new Vector4(heavy ? 1f : 0f, shaft, ring, rush));
            shader.Shader.Parameters["uC"]?.SetValue(new Vector4(front ? 1f : 0f, 0f, 0f, 0f));
            DrawRegion(shader, min, max - min, tip, angle, seed);
        }

        // ---------- СЕРП ВЗМАХА ----------
        // pivot — кисть, aim — середина дуги, side — куда идёт взмах (±1), arc — полураствор,
        // head — где древко на дуге (0..1), cool — 0 пока бьёт, 1 — волна опала
        public static void DrawSweep(Vector2 pivot, float aim, float side, float arc, float head, float cool,
            float reach, float width, float seed)
        {
            float extent = reach + width * 0.8f + 16f;
            MiscShaderData shader = GameShaders.Misc["SoADev:SpearSweep"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(side, arc, head, cool));
            shader.Shader.Parameters["uB"]?.SetValue(new Vector4(reach, width, 0f, 0f));
            DrawRegion(shader, pivot - new Vector2(extent), new Vector2(extent * 2f), pivot, aim, seed);
        }

        // ---------- ВСПЛЕСК ПОПАДАНИЯ ----------
        // staff — старый рисунок, им пользуется посох краба-мага
        public static void DrawImpact(Vector2 center, float angle, float progress, float size, bool heavy, bool staff, float seed)
        {
            float extent = size * 1.5f + 8f;
            MiscShaderData shader = GameShaders.Misc[staff ? "SoADev:SpearImpact" : "SoADev:SpearHit"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(progress, size, heavy ? 1f : 0f, 0f));
            DrawRegion(shader, center - new Vector2(extent), new Vector2(extent * 2f), center, angle, seed);
        }

        // ---------- ВОДОВОРОТ ПОСОХА КРАБА-МАГА ----------
        // tip — острие, angle — ось копья, spin — фаза в оборотах, full — замах набит
        public static void DrawVortex(Vector2 tip, float angle, float power, float radius, float spin, bool full, float seed)
        {
            float extent = radius + 6f;
            MiscShaderData shader = GameShaders.Misc["SoADev:SpearVortex"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(power, radius, spin, full ? 1f : 0f));
            DrawRegion(shader, tip - new Vector2(extent), new Vector2(extent * 2f), tip, angle, seed);
        }

        // ---------- ВОДЯНОЙ БУР ----------
        // Ленты воды вокруг наконечника: замах и разогнанное копьё. Размеры растут с power,
        // spin — обороты. front: false — дальняя половина витков (до спрайта), true — ближняя
        private const float SheathLength = 34f;
        private const float SheathLengthFull = 92f;
        private const float SheathRadius = 15f;
        private const float SheathRadiusFull = 21f;
        private const float SheathNose = 4f;
        private const float SheathNoseFull = 22f;

        public static void DrawSheath(Vector2 tip, float angle, float power, float spin, bool full, bool front, float seed)
        {
            float length = MathHelper.Lerp(SheathLength, SheathLengthFull, power);
            float radius = MathHelper.Lerp(SheathRadius, SheathRadiusFull, power);
            float nose = MathHelper.Lerp(SheathNose, SheathNoseFull, power);

            MiscShaderData shader = GameShaders.Misc["SoADev:SpearSheath"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(power, length, radius, spin));
            shader.Shader.Parameters["uB"]?.SetValue(new Vector4(nose, front ? 1f : 0f, full ? 1f : 0f, 0f));
            DrawAlongAxis(shader, tip, angle, nose + 4f, length + 4f, radius * 1.3f, seed);
        }

        // ---------- ХВОСТ БРОСКА ----------
        // tip — острие, angle — направление полёта
        public static void DrawWake(Vector2 tip, float angle, float length, float halfWidth, float power, float seed)
        {
            MiscShaderData shader = GameShaders.Misc["SoADev:SpearWake"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(length, halfWidth, power, 0f));
            DrawAlongAxis(shader, tip, angle, 10f, length + 4f, halfWidth * 2.4f, seed);
        }

        // Квад вокруг полосы вдоль оси: ahead px впереди опоры, behind позади, side в стороны
        private static void DrawAlongAxis(MiscShaderData shader, Vector2 pivot, float angle, float ahead, float behind,
            float side, float seed)
        {
            Vector2 axis = angle.ToRotationVector2();
            Vector2 normal = axis.RotatedBy(MathHelper.PiOver2) * side;
            Vector2 head = pivot + axis * ahead;
            Vector2 tail = pivot - axis * behind;
            Vector2 min = Vector2.Min(Vector2.Min(head + normal, head - normal), Vector2.Min(tail + normal, tail - normal));
            Vector2 max = Vector2.Max(Vector2.Max(head + normal, head - normal), Vector2.Max(tail + normal, tail - normal));
            DrawRegion(shader, min, max - min, pivot, angle, seed);
        }

        // ---------- ПРИЛИВНЫЙ РЫВОК ----------
        // points — ломаная пути, первые count точек. Шейдер принимает ровно DashPoints:
        // недостающие повторяют последнюю
        public const int DashPoints = 5;
        private const float DashFall = 90f;   // насколько куски опавшей волны проваливаются вниз
        private static readonly Vector4[] _dashPath = new Vector4[3];

        public static void DrawDash(Vector2[] points, int count, float cool, float halfWidth, float seed)
        {
            Vector2 start = points[0];
            Vector2 min = start;
            Vector2 max = start;
            for (int i = 1; i < count; i++)
            {
                min = Vector2.Min(min, points[i]);
                max = Vector2.Max(max, points[i]);
            }
            Vector2 At(int i) => points[Math.Min(i, count - 1)] - start;
            for (int i = 0; i < _dashPath.Length; i++)
            {
                Vector2 a = At(i * 2);
                Vector2 b = At(i * 2 + 1);
                _dashPath[i] = new Vector4(a.X, a.Y, b.X, b.Y);
            }

            Vector2 margin = new(halfWidth * 3.2f + 4f);
            min -= margin;
            max += margin + new Vector2(0f, cool > 0f ? DashFall : 0f);
            MiscShaderData shader = GameShaders.Misc["SoADev:SpearDash"];
            shader.Shader.Parameters["uPath"]?.SetValue(_dashPath);
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(cool, halfWidth, 0f, 0f));
            DrawRegion(shader, min, max - min, start, 0f, seed);
        }

        // Капля пиксель-артом: квадрат на сетке 2 px с кромкой. Без смены батча — для
        // счётчиков, которые рисуются прямо внутри прохода игрока
        public static void DrawPixelDrop(Vector2 at, int sizePx, Color core, Color rim)
        {
            Texture2D px = Terraria.GameContent.TextureAssets.MagicPixel.Value;
            Vector2 snapped = new(MathF.Floor(at.X / 2f) * 2f, MathF.Floor(at.Y / 2f) * 2f);
            Vector2 topLeft = snapped - new Vector2(sizePx / 2) - Main.screenPosition;
            Rectangle one = new(0, 0, 1, 1);
            Main.EntitySpriteDraw(px, topLeft - new Vector2(2f), one, rim, 0f, Vector2.Zero, new Vector2(sizePx + 4, sizePx + 4), SpriteEffects.None, 0);
            Main.EntitySpriteDraw(px, topLeft, one, core, 0f, Vector2.Zero, new Vector2(sizePx), SpriteEffects.None, 0);
            Main.EntitySpriteDraw(px, topLeft, one, Color.White, 0f, Vector2.Zero, new Vector2(2f), SpriteEffects.None, 0);
        }

        // Угол квада — на сетке арт-пикселей мира: пиксели эффекта не плавают относительно тайлов
        internal static void DrawRegion(MiscShaderData shader, Vector2 topLeft, Vector2 size, Vector2 pivot, float angle, float seed)
        {
            topLeft = new Vector2(MathF.Floor(topLeft.X / 2f) * 2f, MathF.Floor(topLeft.Y / 2f) * 2f);
            size = new Vector2(MathF.Ceiling(size.X / 2f) * 2f, MathF.Ceiling(size.Y / 2f) * 2f);

            shader.Shader.Parameters["uSizePx"]?.SetValue(size);
            shader.Shader.Parameters["uPivot"]?.SetValue(pivot - topLeft);
            shader.Shader.Parameters["uRot"]?.SetValue(new Vector2(MathF.Cos(-angle), MathF.Sin(-angle)));
            shader.Shader.Parameters["uSeed"]?.SetValue(seed);
            shader.UseOpacity(1f);
            shader.Apply();
            SoAVfx.BindNoise();

            Texture2D tex = SoAVfx.Quad;
            Main.EntitySpriteDraw(tex, topLeft - Main.screenPosition, null, Color.White, 0f, Vector2.Zero,
                size / tex.Size(), SpriteEffects.None, 0);
        }

        // ---------- ОЧЕРЕДЬ ВСПЛЕСКОВ ----------
        // Чистая косметика на клиенте: удар копья живёт 6–12 тиков, а всплеск должен доиграть
        private struct Splash
        {
            public Vector2 Position;
            public float Angle;
            public float Size;
            public float Seed;
            public bool Heavy;
            public bool Staff;
            public int Life;
            public int MaxLife;
        }

        private const int MaxSplashes = 32;
        private static readonly Splash[] _splashes = new Splash[MaxSplashes];
        private static int _count;

        // Попадание копья
        public static void Hit(Vector2 at, float angle, float size, bool heavy, int life = 14)
            => Queue(at, angle, size, heavy, false, life);

        // Попадание посоха краба-мага
        public static void Impact(Vector2 at, float angle, float size, bool heavy, int life = 14)
            => Queue(at, angle, size, heavy, true, life);

        private static void Queue(Vector2 at, float angle, float size, bool heavy, bool staff, int life)
        {
            if (Main.dedServ || _count >= MaxSplashes)
                return;
            _splashes[_count++] = new Splash
            {
                Position = at,
                Angle = angle,
                Size = size,
                Seed = Main.rand.NextFloat(),
                Heavy = heavy,
                Staff = staff,
                Life = life,
                MaxLife = life,
            };
        }

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.DrawDust += DrawAfterDust;
        }

        public override void Unload()
        {
            _count = 0;
            SpearForge.Unload();
        }

        public override void OnWorldUnload()
        {
            _count = 0;
            SpearForge.ClearSettles();
        }

        public override void PostUpdateDusts()
        {
            SpearForge.UpdateSettles();
            for (int i = 0; i < _count; i++)
            {
                if (--_splashes[i].Life <= 0)
                    _splashes[i--] = _splashes[--_count];
            }
        }

        private static void DrawAfterDust(On_Main.orig_DrawDust orig, Main self)
        {
            orig(self);
            SpriteBatch sb = Main.spriteBatch;

            if (_count > 0)
            {
                sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                    DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
                for (int i = 0; i < _count; i++)
                {
                    ref Splash s = ref _splashes[i];
                    float progress = 1f - s.Life / (float)s.MaxLife;
                    DrawImpact(s.Position, s.Angle, progress, s.Size, s.Heavy, s.Staff, s.Seed);
                }
                sb.End();
            }

            // Возвращение копья песком: река через весь мир и вспышка посадки — поверх всего
            // Батч открывается только когда есть что рисовать: хук зовётся каждый кадр, а копьё
            // в полёте назад бывает редко
            bool begun = false;
            int thrownType = ModContent.ProjectileType<RoyalRegaliaThrown>();
            foreach (Projectile proj in Main.ActiveProjectiles)
            {
                if (proj.type == thrownType && proj.ModProjectile is RoyalRegaliaThrown thrown && thrown.Returning)
                {
                    BeginReturnBatch(sb, ref begun);
                    thrown.DrawReturn(sb);
                }
            }
            if (SpearForge.HasSettles)
            {
                BeginReturnBatch(sb, ref begun);
                SpearForge.DrawSettles(sb);
            }
            if (begun)
                sb.End();
        }

        private static void BeginReturnBatch(SpriteBatch sb, ref bool begun)
        {
            if (begun)
                return;
            begun = true;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
        }

        // ---------- ЧАСТИЦЫ ----------
        // Брызги навылет: штрихи по ходу удара, капли, что потом падают, и блик на острие
        public static void SpraySplash(Vector2 at, Vector2 dir, int streaks, int drops, float speed, float spread = 0.7f)
        {
            if (Main.dedServ)
                return;
            for (int i = 0; i < streaks; i++)
            {
                SoAParticles.SpawnStreak(at, dir.RotatedByRandom(spread) * Main.rand.NextFloat(0.45f, 1f) * speed,
                    Color.Lerp(Crest, Foam, Main.rand.NextFloat(0.6f)), Main.rand.NextFloat(2f, 3f),
                    gravity: 0.16f, life: Main.rand.Next(12, 22), lengthPerSpeed: 2.2f);
            }
            for (int i = 0; i < drops; i++)
            {
                Vector2 velocity = dir.RotatedByRandom(spread * 1.5f) * Main.rand.NextFloat(0.2f, 0.7f) * speed
                    + new Vector2(0f, -Main.rand.NextFloat(0.5f, 2.5f));
                SoAParticles.SpawnDroplet(at + Main.rand.NextVector2Circular(4f, 4f), velocity, SprayColor(),
                    Main.rand.NextBool(3) ? 4f : 2f, Main.rand.Next(28, 48));
            }
        }

        // Кольцо брызг вокруг точки: замах набит, ступень шквала, рывок
        public static void RingBurst(Vector2 at, int count, float speed, float radius = 6f)
        {
            if (Main.dedServ)
                return;
            for (int i = 0; i < count; i++)
            {
                Vector2 dir = (MathHelper.TwoPi * i / count + Main.rand.NextFloat(-0.1f, 0.1f)).ToRotationVector2();
                SoAParticles.SpawnStreak(at + dir * radius, dir * speed * Main.rand.NextFloat(0.7f, 1.1f),
                    Color.Lerp(Crest, Foam, Main.rand.NextFloat()), 2f, gravity: 0f, life: 14, lengthPerSpeed: 2f);
            }
        }
    }
}
