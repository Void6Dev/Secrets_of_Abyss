using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;

namespace SoA.Content.Projectiles
{
    // Вода Королевского копья (TideSpear.fx): лезвие выпада со спиралью и кольцом пробоя,
    // серп волны взмаха, всплеск попадания, водоворот замаха, кильватер броска, рукав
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

            MiscShaderData shader = GameShaders.Misc["SoA:SpearThrust"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(length, halfWidth, grow, fade));
            shader.Shader.Parameters["uB"]?.SetValue(new Vector4(heavy ? 1f : 0f, shaft, ring, rush));
            shader.Shader.Parameters["uC"]?.SetValue(new Vector4(front ? 1f : 0f, 0f, 0f, 0f));
            DrawRegion(shader, min, max - min, tip, angle, seed);
        }

        // ---------- СЕРП ВЗМАХА ----------
        // pivot — кисть, aim — середина дуги, side — куда идёт взмах (±1), arc — полураствор,
        // head — где древко на дуге (0..1), cool — 0 пока бьёт, 1 — волна опала
        public static void DrawSweep(Vector2 pivot, float aim, float side, float arc, float head, float cool,
            float reach, float width, bool heavy, float seed)
        {
            float extent = reach + width * 1.5f + 30f;
            MiscShaderData shader = GameShaders.Misc["SoA:SpearSweep"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(side, arc, head, cool));
            shader.Shader.Parameters["uB"]?.SetValue(new Vector4(reach, width, heavy ? 1f : 0f, 0f));
            DrawRegion(shader, pivot - new Vector2(extent), new Vector2(extent * 2f), pivot, aim, seed);
        }

        // ---------- ВСПЛЕСК ПОПАДАНИЯ ----------
        public static void DrawImpact(Vector2 center, float angle, float progress, float size, bool heavy, float seed)
        {
            float extent = size * 1.5f + 8f;
            MiscShaderData shader = GameShaders.Misc["SoA:SpearImpact"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(progress, size, heavy ? 1f : 0f, 0f));
            DrawRegion(shader, center - new Vector2(extent), new Vector2(extent * 2f), center, angle, seed);
        }

        // ---------- ВОДОВОРОТ ЗАМАХА ----------
        // tip — острие, angle — ось копья, spin — фаза в оборотах, full — замах набит
        public static void DrawVortex(Vector2 tip, float angle, float power, float radius, float spin, bool full, float seed)
        {
            float extent = radius + 6f;
            MiscShaderData shader = GameShaders.Misc["SoA:SpearVortex"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(power, radius, spin, full ? 1f : 0f));
            DrawRegion(shader, tip - new Vector2(extent), new Vector2(extent * 2f), tip, angle, seed);
        }

        // ---------- КИЛЬВАТЕР БРОСКА ----------
        // tip — острие, angle — направление полёта, ring — фаза последнего кольца разгона
        public static void DrawWake(Vector2 tip, float angle, float length, float spearLength, float power, float ring, float seed)
        {
            Vector2 axis = angle.ToRotationVector2();
            Vector2 normal = axis.RotatedBy(MathHelper.PiOver2);
            float side = length * 0.3f + 30f;
            Vector2 a = tip + axis * 8f + normal * side;
            Vector2 b = tip + axis * 8f - normal * side;
            Vector2 c = tip - axis * (length + 8f) + normal * side;
            Vector2 d = tip - axis * (length + 8f) - normal * side;
            Vector2 min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
            Vector2 max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));

            MiscShaderData shader = GameShaders.Misc["SoA:SpearWake"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(length, spearLength, power, ring));
            DrawRegion(shader, min, max - min, tip, angle, seed);
        }

        // ---------- ПРИЛИВНЫЙ РЫВОК ----------
        // Квад охватывает весь путь: от него шейдер меряет расстояния в своих осях
        public static void DrawDash(Vector2 start, Vector2 end, float head, float cool, float halfWidth, float seed)
        {
            float margin = halfWidth * 2f + 24f;
            float length = Math.Max(Vector2.Distance(start, end), 1f);
            float angle = (end - start).ToRotation();
            Vector2 min = Vector2.Min(start, end) - new Vector2(margin);
            Vector2 max = Vector2.Max(start, end) + new Vector2(margin);
            MiscShaderData shader = GameShaders.Misc["SoA:SpearDash"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(length, head, cool, halfWidth));
            DrawRegion(shader, min, max - min, start, angle, seed);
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
            public int Life;
            public int MaxLife;
        }

        private const int MaxSplashes = 32;
        private static readonly Splash[] _splashes = new Splash[MaxSplashes];
        private static int _count;

        public static void Impact(Vector2 at, float angle, float size, bool heavy, int life = 14)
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
                    DrawImpact(s.Position, s.Angle, progress, s.Size, s.Heavy, s.Seed);
                }
                sb.End();
            }

            // Возвращение копья песком: река через весь мир и вспышка посадки — поверх всего
            // Батч открывается только когда есть что рисовать: хук зовётся каждый кадр, а копьё
            // в полёте назад бывает редко
            bool begun = false;
            int thrownType = ModContent.ProjectileType<RoyalSpearThrown>();
            foreach (Projectile proj in Main.ActiveProjectiles)
            {
                if (proj.type == thrownType && proj.ModProjectile is RoyalSpearThrown thrown && thrown.Returning)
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
