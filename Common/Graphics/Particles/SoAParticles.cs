using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;

namespace SoA.Common.Graphics.Particles
{
    // Собственные частицы мода — то, чего не умеет ванильная пыль (8 px, одинаковая, живёт миг):
    //   • Debris — обломки грунта: гравитация, вращение, отскок от тайлов, освещены миром;
    //   • Smoke  — клубы пыли: растут, тормозят, оседают, освещены миром, НЕ светятся;
    //   • Streak — штрихи вдоль скорости: брызги воды, искры; светятся (аддитив);
    //   • Glow   — мягкое светящееся пятно, гаснет и сжимается;
    //   • Bubble — пузырь в воде: всплывает, покачивается, лопается у поверхности;
    //   • Flake  — снежинка: медленно падает, покачиваясь, тает, коснувшись блока;
    //   • Ember  — уголёк: пиксельная искра, всплывает завиваясь, остывает и мерцает.
    // Плюс световые импульсы: настоящий свет на мир (Lighting.AddLight) на несколько тиков —
    // вспышка удара освещает грунт и стены вокруг, а не только рисуется поверх.
    //
    // Чистая косметика на клиенте. Тикается раз в игровой тик (PostUpdateDusts),
    // рисуется поверх сущностей, сразу после ванильной пыли.
    public class SoAParticles : ModSystem
    {
        private const int MaxParticles = 1500;
        private const int MaxLights = 48;
        private const int DebrisFadeTicks = 14;     // обломок гаснет в последние тики жизни
        private const float DebrisBounce = 0.35f;   // сколько скорости сохраняет отскок
        private const float DebrisGroundFriction = 0.7f;
        private const float BubbleBuoyancy = -0.06f;     // пузырь разгоняется вверх
        private const float BubbleMaxRise = 3.2f;
        private const float BubbleWobble = 0.35f;        // размах покачивания, px за тик
        private static readonly Color BubblePop = new(200, 235, 255);
        private const float FlakeGravity = 0.03f;
        private const float FlakeMaxFall = 1.1f;
        private const float FlakeSway = 0.45f;           // размах покачивания, px за тик
        private const int FlakeMeltTicks = 12;           // коснулась блока — тает за столько тиков
        private const float EmberSway = 0.5f;            // размах завихрения к концу жизни, px за тик
        private const int EmberGustChance = 14;          // раз в ~столько тиков уголёк дёргает вбок
        private const float EmberGust = 0.5f;

        public enum Kind : byte { Debris, Smoke, Streak, Glow, Bubble, Flake, Ember }

        private struct Particle
        {
            public Kind Kind;
            public Vector2 Position;
            public Vector2 Velocity;
            public float Rotation;
            public float Spin;
            public Vector2 Size;       // Debris — стороны обломка; Streak — X длина, Y толщина
            public float EndSize;      // Smoke/Glow — размер к концу жизни (старт в Size.X)
            public Color Color;
            public float Opacity;
            public float Gravity;
            public float Drag;         // множитель скорости за тик
            public int Life;
            public int MaxLife;
        }

        private struct LightPulse
        {
            public Vector2 Position;
            public Vector3 Color;
            public int Life;
            public int MaxLife;
        }

        private static readonly Particle[] _particles = new Particle[MaxParticles];
        private static int _count;
        private static readonly LightPulse[] _lights = new LightPulse[MaxLights];
        private static int _lightCount;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            On_Main.DrawDust += DrawAfterDust;
        }

        public override void Unload()
        {
            _count = 0;
            _lightCount = 0;
        }

        public override void OnWorldUnload()
        {
            _count = 0;
            _lightCount = 0;
        }

        #region Спавн

        // Обломок грунта. size — сторона в px мира, color — цвет грунта (свет мира накладывается сам)
        public static void SpawnDebris(Vector2 position, Vector2 velocity, Color color, float size, int life = 70)
        {
            if (!TryAllocate(out int index))
                return;
            ref Particle p = ref _particles[index];
            p.Kind = Kind.Debris;
            p.Position = position;
            p.Velocity = velocity;
            p.Rotation = Main.rand.NextFloat(MathHelper.TwoPi);
            p.Spin = Main.rand.NextFloatDirection() * 0.25f;
            p.Size = new Vector2(size, size * Main.rand.NextFloat(0.6f, 1f)); // не идеальные квадратики
            p.Color = color;
            p.Opacity = 1f;
            p.Gravity = 0.32f;
            p.Drag = 0.985f;
            p.Life = p.MaxLife = life;
        }

        // Клуб пыли: растёт от startSize до endSize по easeOut, тормозит, гаснет к концу
        public static void SpawnSmoke(Vector2 position, Vector2 velocity, Color color, float startSize, float endSize,
            float opacity = 0.55f, int life = 60)
        {
            if (!TryAllocate(out int index))
                return;
            ref Particle p = ref _particles[index];
            p.Kind = Kind.Smoke;
            p.Position = position;
            p.Velocity = velocity;
            p.Rotation = Main.rand.NextFloat(MathHelper.TwoPi);
            p.Spin = Main.rand.NextFloatDirection() * 0.01f;
            p.Size = new Vector2(startSize);
            p.EndSize = endSize;
            p.Color = color;
            p.Opacity = opacity;
            p.Gravity = -0.015f; // пыль чуть поднимается, пока не осядет
            p.Drag = 0.93f;
            p.Life = p.MaxLife = life;
        }

        // Светящийся штрих вдоль скорости: брызги (gravity > 0) и искры (gravity ≈ 0)
        public static void SpawnStreak(Vector2 position, Vector2 velocity, Color color, float thickness,
            float gravity = 0.25f, int life = 28, float lengthPerSpeed = 3.2f)
        {
            if (!TryAllocate(out int index))
                return;
            ref Particle p = ref _particles[index];
            p.Kind = Kind.Streak;
            p.Position = position;
            p.Velocity = velocity;
            p.Size = new Vector2(lengthPerSpeed, thickness);
            p.Color = color;
            p.Opacity = 1f;
            p.Gravity = gravity;
            p.Drag = 0.97f;
            p.Life = p.MaxLife = life;
        }

        // Мягкое светящееся пятно
        public static void SpawnGlow(Vector2 position, Vector2 velocity, Color color, float startSize, float endSize,
            int life = 20)
        {
            if (!TryAllocate(out int index))
                return;
            ref Particle p = ref _particles[index];
            p.Kind = Kind.Glow;
            p.Position = position;
            p.Velocity = velocity;
            p.Size = new Vector2(startSize);
            p.EndSize = endSize;
            p.Color = color;
            p.Opacity = 1f;
            p.Drag = 0.9f;
            p.Life = p.MaxLife = life;
        }

        // Снежинка. size — диаметр в px мира. Падает медленно и покачивается, на блоке тает
        public static void SpawnFlake(Vector2 position, Vector2 velocity, float size, Color color, int life = 120)
        {
            if (!TryAllocate(out int index))
                return;
            ref Particle p = ref _particles[index];
            p.Kind = Kind.Flake;
            p.Position = position;
            p.Velocity = velocity;
            p.Rotation = Main.rand.NextFloat(MathHelper.TwoPi);   // фаза покачивания
            p.Spin = Main.rand.NextFloat(0.04f, 0.09f);           // частота покачивания
            p.Size = new Vector2(size);
            p.Color = color;
            p.Opacity = 1f;
            p.Gravity = FlakeGravity;
            p.Drag = 0.99f;
            p.Life = p.MaxLife = life;
        }

        // Уголёк. size — сторона в px мира, кратна 2 (пиксель арта); крупный к середине жизни
        // крошится на пиксель. Рождается почти белым и остывает до color, всплывает и завивается
        public static void SpawnEmber(Vector2 position, Vector2 velocity, Color color, float size = 2f, int life = 50)
        {
            if (!TryAllocate(out int index))
                return;
            ref Particle p = ref _particles[index];
            p.Kind = Kind.Ember;
            p.Position = position;
            p.Velocity = velocity;
            p.Rotation = Main.rand.NextFloat(MathHelper.TwoPi);   // фаза завихрения
            p.Spin = Main.rand.NextFloat(0.07f, 0.16f);           // частота завихрения
            p.Size = new Vector2(size);
            p.Color = color;
            p.Opacity = 1f;
            p.Gravity = -0.03f * Main.rand.NextFloat(0.6f, 1.4f); // тёплый — всплывает
            p.Drag = 0.95f;
            p.Life = p.MaxLife = life;
        }

        // Пузырь в воде. size — диаметр в px мира. Вне воды лопается сразу
        public static void SpawnBubble(Vector2 position, Vector2 velocity, float size, Color color, int life = 90)
        {
            if (!TryAllocate(out int index))
                return;
            ref Particle p = ref _particles[index];
            p.Kind = Kind.Bubble;
            p.Position = position;
            p.Velocity = velocity;
            p.Rotation = Main.rand.NextFloat(MathHelper.TwoPi);   // фаза покачивания
            p.Spin = Main.rand.NextFloat(0.08f, 0.16f);           // частота покачивания
            p.Size = new Vector2(size);
            p.Color = color;
            p.Opacity = 1f;
            p.Gravity = BubbleBuoyancy * Main.rand.NextFloat(0.7f, 1.3f);
            p.Drag = 0.94f;
            p.Life = p.MaxLife = life;
        }

        // Свет на мир: intensity ~1 — факел, 2–3 — вспышка удара. Гаснет линейно за life тиков
        public static void AddLight(Vector2 position, Color color, float intensity, int life = 12)
        {
            if (Main.dedServ || _lightCount >= MaxLights)
                return;
            _lights[_lightCount++] = new LightPulse
            {
                Position = position,
                Color = color.ToVector3() * intensity,
                Life = life,
                MaxLife = life,
            };
        }

        // Слот под новую частицу; переполнение — частица просто не рождается
        private static bool TryAllocate(out int index)
        {
            index = _count;
            if (Main.dedServ || _count >= MaxParticles)
                return false;
            _particles[_count++] = default;
            return true;
        }

        #endregion

        #region Тик

        public override void PostUpdateDusts()
        {
            if (Main.dedServ)
                return;

            for (int i = _count - 1; i >= 0; i--)
            {
                ref Particle p = ref _particles[i];
                if (--p.Life <= 0)
                {
                    _particles[i] = _particles[--_count]; // swap-remove: порядок не важен
                    continue;
                }

                p.Velocity.Y += p.Gravity;
                p.Velocity *= p.Drag;
                p.Rotation += p.Spin;

                if (p.Kind == Kind.Debris)
                {
                    MoveDebris(ref p);
                }
                else if (p.Kind == Kind.Bubble)
                {
                    if (!MoveBubble(ref p))
                        p.Life = 1; // лопнул — уйдёт на следующем тике
                }
                else if (p.Kind == Kind.Flake)
                {
                    MoveFlake(ref p);
                }
                else if (p.Kind == Kind.Ember)
                {
                    MoveEmber(ref p);
                }
                else
                {
                    p.Position += p.Velocity;
                }
            }

            for (int i = _lightCount - 1; i >= 0; i--)
            {
                ref LightPulse l = ref _lights[i];
                if (--l.Life <= 0)
                {
                    _lights[i] = _lights[--_lightCount];
                    continue;
                }
                Vector3 c = l.Color * (l.Life / (float)l.MaxLife);
                Lighting.AddLight(l.Position, c.X, c.Y, c.Z);
            }
        }

        // Обломок отскакивает от тайлов по осям отдельно: удар о стену гасит X, о пол — Y
        private static void MoveDebris(ref Particle p)
        {
            Vector2 half = new Vector2(2f);
            Vector2 next = p.Position + p.Velocity;
            if (!Collision.SolidCollision(next - half, 4, 4))
            {
                p.Position = next;
                return;
            }

            if (Collision.SolidCollision(new Vector2(next.X, p.Position.Y) - half, 4, 4))
                p.Velocity.X *= -DebrisBounce;
            if (Collision.SolidCollision(new Vector2(p.Position.X, next.Y) - half, 4, 4))
            {
                p.Velocity.Y *= -DebrisBounce;
                p.Velocity.X *= DebrisGroundFriction;
                p.Spin *= 0.5f;
            }

            next = p.Position + p.Velocity;
            if (!Collision.SolidCollision(next - half, 4, 4))
                p.Position = next;
        }

        // Падает с покачиванием; на блоке останавливается и тает
        private static void MoveFlake(ref Particle p)
        {
            if (p.Velocity.Y > FlakeMaxFall)
                p.Velocity.Y = FlakeMaxFall;

            if (Collision.SolidCollision(p.Position - new Vector2(1f), 2, 2))
            {
                p.Velocity = Vector2.Zero;
                p.Gravity = 0f;
                p.Life = Math.Min(p.Life, FlakeMeltTicks);
                return;
            }
            p.Position += p.Velocity + new Vector2((float)Math.Sin(p.Rotation) * FlakeSway, 0f);
        }

        // Завивается всё шире по мере подъёма, изредка его дёргает порывом; в блоке гаснет
        private static void MoveEmber(ref Particle p)
        {
            if (Main.rand.NextBool(EmberGustChance))
                p.Velocity.X += Main.rand.NextFloatDirection() * EmberGust;
            p.Position += p.Velocity + new Vector2((float)Math.Sin(p.Rotation) * EmberSway * Age(p), 0f);

            if (Collision.SolidCollision(p.Position - new Vector2(1f), 2, 2))
                p.Life = Math.Min(p.Life, 3);
        }

        // Всплывает с покачиванием; false — вышел из воды или упёрся в блок и лопнул
        private static bool MoveBubble(ref Particle p)
        {
            if (p.Velocity.Y < -BubbleMaxRise)
                p.Velocity.Y = -BubbleMaxRise;
            p.Position += p.Velocity + new Vector2((float)Math.Sin(p.Rotation) * BubbleWobble, 0f);

            Tile tile = Framing.GetTileSafely(p.Position.ToTileCoordinates());
            bool inWater = tile.LiquidAmount > 0 && tile.LiquidType == Terraria.ID.LiquidID.Water;
            bool blocked = tile.HasTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];
            if (inWater && !blocked)
                return true;

            // Хлопок: пара брызг и вспышка
            for (int i = 0; i < 2; i++)
            {
                Vector2 dir = new Vector2(Main.rand.NextFloatDirection(), -1f).SafeNormalize(-Vector2.UnitY);
                SpawnStreak(p.Position, dir * Main.rand.NextFloat(1f, 2.2f), BubblePop * 0.6f, 1.2f,
                    gravity: 0.12f, life: 10, lengthPerSpeed: 2f);
            }
            return false;
        }

        #endregion

        #region Отрисовка

        private static void DrawAfterDust(On_Main.orig_DrawDust orig, Main self)
        {
            orig(self);
            if (_count == 0)
                return;

            SpriteBatch sb = Main.spriteBatch;

            // Обломки и пыль — непрозрачные и освещённые миром: в темноте темнеют вместе с грунтом
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, RasterizerState.CullCounterClockwise, null,
                Main.GameViewMatrix.TransformationMatrix);
            for (int i = 0; i < _count; i++)
            {
                ref Particle p = ref _particles[i];
                if (p.Kind == Kind.Smoke)
                    DrawSmoke(sb, ref p);
                else if (p.Kind == Kind.Debris)
                    DrawDebris(sb, ref p);
            }
            sb.End();

            // Брызги, искры, свечения — светятся сами
            sb.Begin(SpriteSortMode.Deferred, SoAVfx.GlowBlend, Main.DefaultSamplerState,
                DepthStencilState.None, RasterizerState.CullCounterClockwise, null,
                Main.GameViewMatrix.TransformationMatrix);
            for (int i = 0; i < _count; i++)
            {
                ref Particle p = ref _particles[i];
                if (p.Kind == Kind.Streak)
                    DrawStreak(sb, ref p);
                else if (p.Kind == Kind.Glow)
                    DrawGlow(sb, ref p);
                else if (p.Kind == Kind.Bubble)
                    DrawBubble(sb, ref p);
                else if (p.Kind == Kind.Flake)
                    DrawFlake(sb, ref p);
                else if (p.Kind == Kind.Ember)
                    DrawEmber(sb, ref p);
            }
            sb.End();
        }

        // Снежинка — мягкое пятно с ярким ядром: в темноте чуть светится, на свету белая.
        // Плавно появляется и тает к концу жизни
        private static void DrawFlake(SpriteBatch sb, ref Particle p)
        {
            float age = Age(p);
            float alpha = Math.Min(age / 0.1f, 1f) * Math.Min((1f - age) / 0.25f, 1f) * p.Opacity;
            Color tint = Color.Lerp(Lit(p.Position, p.Color), p.Color, 0.5f);

            Texture2D tex = SoAVfx.SoftGlow;
            Vector2 at = p.Position - Main.screenPosition;
            sb.Draw(tex, at, null, tint * (alpha * 0.6f), 0f, tex.Size() / 2f, p.Size.X * 1.8f / tex.Width, SpriteEffects.None, 0f);
            sb.Draw(tex, at, null, tint * alpha, 0f, tex.Size() / 2f, p.Size.X * 0.7f / tex.Width, SpriteEffects.None, 0f);
        }

        // Уголёк: мягкий ореол цвета color и резкое ядро на сетке пикселей арта (2 px мира).
        // Ядро остывает от почти белого к color, мерцает и к концу гаснет
        private static void DrawEmber(SpriteBatch sb, ref Particle p)
        {
            float age = Age(p);
            float twinkle = 0.65f + 0.35f * (float)Math.Sin(p.Rotation * 4.3f);
            float alpha = (1f - age * age) * twinkle * p.Opacity;
            Color core = Color.Lerp(Color.Lerp(Color.White, p.Color, 0.3f), p.Color, Math.Min(age * 2.5f, 1f));
            float size = age > 0.5f && p.Size.X > 2f ? p.Size.X - 2f : p.Size.X;

            Texture2D glow = SoAVfx.SoftGlow;
            sb.Draw(glow, p.Position - Main.screenPosition, null, p.Color * (alpha * 0.3f), 0f, glow.Size() / 2f,
                size * 3.5f / glow.Width, SpriteEffects.None, 0f);

            Vector2 cell = new((float)Math.Floor(p.Position.X / 2f) * 2f, (float)Math.Floor(p.Position.Y / 2f) * 2f);
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, cell - Main.screenPosition.Floor(), null, core * alpha, 0f, Vector2.Zero,
                size / quad.Width, SpriteEffects.None, 0f);
        }

        private static float Age(in Particle p) => 1f - p.Life / (float)p.MaxLife; // 0 → 1

        private static Color Lit(Vector2 worldPos, Color color)
            => color.MultiplyRGB(Lighting.GetColor(worldPos.ToTileCoordinates()));

        private static void DrawDebris(SpriteBatch sb, ref Particle p)
        {
            float fade = MathHelper.Clamp(p.Life / (float)DebrisFadeTicks, 0f, 1f);
            Texture2D tex = SoAVfx.Quad;
            sb.Draw(tex, p.Position - Main.screenPosition, null, Lit(p.Position, p.Color) * (p.Opacity * fade),
                p.Rotation, tex.Size() / 2f, p.Size / tex.Width, SpriteEffects.None, 0f);
        }

        private static void DrawSmoke(SpriteBatch sb, ref Particle p)
        {
            float age = Age(p);
            float grow = 1f - (1f - age) * (1f - age); // easeOut: клуб вспухает сразу, потом медленно
            float size = MathHelper.Lerp(p.Size.X, p.EndSize, grow);
            // Короткий вход (иначе клуб «выскакивает»), затем долгий спад
            float alpha = Math.Min(age / 0.08f, 1f) * (float)Math.Pow(1f - age, 1.4f);

            Texture2D tex = SoAVfx.SoftGlow;
            sb.Draw(tex, p.Position - Main.screenPosition, null, Lit(p.Position, p.Color) * (p.Opacity * alpha),
                p.Rotation, tex.Size() / 2f, size / tex.Width, SpriteEffects.None, 0f);
        }

        private static void DrawStreak(SpriteBatch sb, ref Particle p)
        {
            float age = Age(p);
            float speed = p.Velocity.Length();
            float length = Math.Max(p.Size.Y * 2f, speed * p.Size.X);
            Color c = p.Color * (p.Opacity * (1f - age));

            Texture2D tex = SoAVfx.SoftStreak;
            Vector2 scale = new Vector2(length / tex.Width, p.Size.Y / tex.Height);
            sb.Draw(tex, p.Position - Main.screenPosition, null, c, p.Velocity.ToRotation(),
                tex.Size() / 2f, scale, SpriteEffects.None, 0f);
        }

        private static void DrawGlow(SpriteBatch sb, ref Particle p)
        {
            float age = Age(p);
            float size = MathHelper.Lerp(p.Size.X, p.EndSize, age);
            Color c = p.Color * (p.Opacity * (1f - age) * (1f - age));

            Texture2D tex = SoAVfx.SoftGlow;
            sb.Draw(tex, p.Position - Main.screenPosition, null, c, 0f, tex.Size() / 2f,
                size / tex.Width, SpriteEffects.None, 0f);
        }

        // Пузырь светится слабо: в тёмной воде почти прозрачен, но обод и блик читаются.
        // Появляется за несколько тиков и немного «дышит» размером
        private static void DrawBubble(SpriteBatch sb, ref Particle p)
        {
            float age = Age(p);
            float alpha = Math.Min(age / 0.08f, 1f) * Math.Min((1f - age) / 0.15f, 1f);
            float breathe = 1f + 0.06f * (float)Math.Sin(p.Rotation * 1.7f);
            Color light = Color.Lerp(Lit(p.Position, p.Color), p.Color, 0.4f);

            Texture2D tex = SoAVfx.Bubble;
            sb.Draw(tex, p.Position - Main.screenPosition, null, light * (p.Opacity * alpha), 0f, tex.Size() / 2f,
                p.Size.X * breathe / tex.Width, SpriteEffects.None, 0f);
        }

        #endregion
    }
}
