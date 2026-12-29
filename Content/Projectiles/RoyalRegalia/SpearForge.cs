using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.Graphics.Shaders;
using Terraria.ModLoader;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;

namespace SoADev.Content.Projectiles
{
    // Возвращение Королевского копья песком (RoyalRegaliaReforge ↔ RoyalRegaliaThrown).
    //
    // Каждый арт-пиксель копья — одна песчинка. Она отрывается от воткнутого копья, летит
    // дугой через мир и встаёт в ТОТ ЖЕ пиксель копья в руке: копьё не исчезает там и не
    // появляется здесь, а переливается рекой песка. Порядок пикселей общий (очередь от
    // кулака к концам, остриё последним), поэтому кромка осыпания у воткнутого копья и
    // кромка сборки в руке — одна и та же волна, только сдвинутая на время полёта.
    //
    // Всё — чистая функция шкалы прогресса p (0..1) и двух поз копья: ни одной частицы не
    // симулируется, у всех клиентов картинка одна. Отпустил ПКМ — шкала идёт назад, и та же
    // река течёт обратно в воткнутое копьё.
    //
    // Шкала: песчинка с очередью o отрывается при p = o·LaunchSpan и встаёт на место через
    // Flight. На p = LaunchSpan + Flight (0.95) легло последнее зерно, остаток — посадка.
    public static class SpearForge
    {
        public const float LaunchSpan = 0.55f;
        public const float Flight = 0.4f;
        private const float EdgeOrder = 0.1f;        // ширина раскалённой кромки в единицах очереди
        private const float OrderJitter = 0.12f;     // разброс очереди: фронт рваный, а не по линейке
        private const float TrailStep = 0.022f;      // шаг хвоста песчинки, в единицах шкалы
        private const float MinBow = 28f;            // дуга даже у копья, воткнутого под ногами
        private const float BowShare = 0.28f;        // изгиб дуги — доля расстояния
        private const float ApproachWobble = 5f;     // песчинки вьются на подлёте, px

        // Цвета песка в полёте: приливный песок и редкие капли воды, несущие его
        private static readonly Color[] SandColors =
        {
            new(232, 216, 172), new(214, 192, 142), new(176, 152, 108), new(150, 128, 92),
        };
        private static readonly Color Glint = new(255, 246, 214);

        // Поза спрайта копья в мире: так же, как его рисует EntitySpriteDraw
        public struct Pose
        {
            public Vector2 Center;
            public float Rotation;
            public Vector2 Origin;
            public float Scale;

            public Pose(Vector2 center, float rotation, Vector2 origin, float scale)
            {
                Center = center;
                Rotation = rotation;
                Origin = origin;
                Scale = scale;
            }

            public Vector2 World(Vector2 texPx) => Center + ((texPx - Origin) * Scale).RotatedBy(Rotation);
        }

        private struct Grain
        {
            public Vector2 Tex;     // центр арт-пикселя в пикселях текстуры
            public Color Sprite;    // его цвет в спрайте — таким он и садится
            public Color Fly;       // каким летит
            public float Order;
            public float H1, H2, H3;
            public bool Water;
        }

        private static Texture2D _source;
        private static Texture2D _order;
        private static Grain[] _grains = Array.Empty<Grain>();

        private static float Hash(int i, int k)
        {
            float v = MathF.Sin(i * 12.9898f + k * 78.233f) * 43758.5453f;
            return v - MathF.Floor(v);
        }

        // Очередь пикселей строится один раз на текстуру: от кулака (GripOffset) к обоим концам
        private static void Ensure(Texture2D tex)
        {
            if (_source == tex && _order != null && !_order.IsDisposed)
                return;

            int w = tex.Width;
            int h = tex.Height;
            var pixels = new Color[w * h];
            tex.GetData(pixels);
            var order = new Color[w * h];

            float gripY = h - RoyalRegaliaProjectile.GripOffset;
            float reach = Math.Max(gripY, h - gripY);
            var grains = new System.Collections.Generic.List<Grain>();
            for (int cy = 0; cy < h / 2; cy++)
            {
                for (int cx = 0; cx < w / 2; cx++)
                {
                    Color c = pixels[cy * 2 * w + cx * 2];
                    if (c.A < 8)
                        continue;
                    int id = cy * 997 + cx;
                    float along = Math.Abs(cy * 2 + 1 - gripY) / reach;
                    float o = MathHelper.Clamp(along * (1f - OrderJitter) + Hash(id, 1) * OrderJitter, 0f, 1f);

                    byte b = (byte)(o * 255f);
                    for (int y = 0; y < 2; y++)
                        for (int x = 0; x < 2; x++)
                            order[(cy * 2 + y) * w + cx * 2 + x] = new Color(b, b, b, 255);

                    float roll = Hash(id, 2);
                    bool water = roll < 0.12f;
                    Color fly = water ? (Hash(id, 3) < 0.5f ? TideSpearFx.Crest : TideSpearFx.Lite)
                        : roll > 0.95f ? Glint
                        : SandColors[(int)(Hash(id, 4) * SandColors.Length) % SandColors.Length];
                    grains.Add(new Grain
                    {
                        Tex = new Vector2(cx * 2 + 1, cy * 2 + 1),
                        Sprite = c,
                        Fly = fly,
                        Order = (b + 0.5f) / 256f,
                        H1 = Hash(id, 5),
                        H2 = Hash(id, 6),
                        H3 = Hash(id, 7),
                        Water = water,
                    });
                }
            }

            _order?.Dispose();
            _order = new Texture2D(tex.GraphicsDevice, w, h);
            _order.SetData(order);
            _grains = grains.ToArray();
            _source = tex;
        }

        public static void Unload()
        {
            Texture2D order = _order;
            _order = null;
            _source = null;
            _grains = Array.Empty<Grain>();
            if (order != null)
                Main.QueueMainThreadAction(() => order.Dispose());
        }

        // Фронт в единицах очереди: у воткнутого ушло всё, что ниже, в руке встало всё, что ниже
        private static float SourceFront(float p) => p / LaunchSpan;
        private static float HandFront(float p) => (p - Flight) / LaunchSpan;

        // ---------- СПРАЙТ С ФРОНТОМ ----------
        // hand — копьё в руке (собирается), иначе воткнутое (уходит). insidePlayer — рисуется
        // посреди прохода игрока (heldProj): тогда возвращаем батч, который ждёт его рендер
        public static void DrawSprite(Texture2D tex, in Pose pose, float p, bool hand, Color light, float flash, bool insidePlayer)
        {
            Ensure(tex);
            float front = hand ? HandFront(p) : SourceFront(p);

            SpriteBatch sb = Main.spriteBatch;
            SoAVfx.BeginPixelImmediate(sb);
            MiscShaderData shader = GameShaders.Misc["SoADev:SpearForge"];
            shader.Shader.Parameters["uA"]?.SetValue(new Vector4(front, EdgeOrder, hand ? 1f : 0f, flash));
            shader.Shader.Parameters["uB"]?.SetValue(new Vector4(tex.Width, tex.Height, 0f, 0f));
            shader.UseOpacity(1f);
            shader.Apply();
            Main.graphics.GraphicsDevice.Textures[2] = _order;
            Main.graphics.GraphicsDevice.SamplerStates[2] = SamplerState.PointClamp;
            Main.EntitySpriteDraw(tex, pose.Center - Main.screenPosition, null, light, pose.Rotation, pose.Origin,
                pose.Scale, SpriteEffects.None, 0);
            SoAVfx.EndPixelBatch(sb, insidePlayer);
        }

        // ---------- РЕКА ПЕСКА ----------
        // Где песчинка на шкале p. local < 0 — ещё в воткнутом копье, > 1 — уже в руке
        private static Vector2 GrainAt(in Grain g, float p, in Pose from, in Pose to, out float local)
        {
            local = (p - g.Order * LaunchSpan) / Flight;
            Vector2 s = from.World(g.Tex);
            Vector2 e = to.World(g.Tex);
            if (local <= 0f)
                return s;
            if (local >= 1f)
                return e;

            Vector2 delta = e - s;
            float dist = Math.Max(delta.Length(), 1f);
            Vector2 dir = delta / dist;
            Vector2 perp = new(-dir.Y, dir.X);
            if (perp.Y > 0f)
                perp = -perp;   // река выгибается вверх

            // Основной поток одной дугой; каждая пятая песчинка срывается по встречной
            float bow = Math.Max(dist * BowShare, MinBow) * (0.7f + 0.6f * g.H2) * (g.H3 < 0.8f ? 1f : -0.45f);
            Vector2 ctrl = (s + e) * 0.5f + perp * bow + dir * ((g.H1 - 0.5f) * dist * 0.2f);

            // Отрыв мягкий, середина — рывок, посадка мягкая
            float t = local < 0.5f ? 2f * local * local : 1f - 2f * (1f - local) * (1f - local);
            float u = 1f - t;
            Vector2 pos = u * u * s + 2f * u * t * ctrl + t * t * e;

            // На подлёте песчинки вьются вокруг своего места
            float wobble = MathF.Sin(local * MathHelper.Pi * 3f + g.H1 * MathHelper.TwoPi) * ApproachWobble * 4f * t * u;
            return pos + perp * wobble;
        }

        public static void DrawStream(SpriteBatch sb, Texture2D tex, float p, in Pose from, in Pose to)
        {
            Ensure(tex);
            Texture2D px = TextureAssets.MagicPixel.Value;
            Rectangle one = new(0, 0, 1, 1);
            for (int i = 0; i < _grains.Length; i++)
            {
                ref Grain g = ref _grains[i];
                Vector2 head = GrainAt(g, p, from, to, out float local);
                if (local <= 0f || local >= 1f)
                    continue;

                // Подлетая, песчинка принимает цвет своего пикселя
                Color color = Color.Lerp(g.Fly, g.Sprite, MathHelper.Clamp((local - 0.75f) / 0.25f, 0f, 1f));
                for (int k = 2; k >= 1; k--)
                {
                    Vector2 tail = GrainAt(g, p - TrailStep * k, from, to, out float tailLocal);
                    if (tailLocal <= 0f)
                        continue;
                    DrawCell(sb, px, one, tail, color * (k == 1 ? 0.55f : 0.28f));
                }
                DrawCell(sb, px, one, head, color);
            }
        }

        private static void DrawCell(SpriteBatch sb, Texture2D px, Rectangle one, Vector2 world, Color color)
        {
            Vector2 at = new(MathF.Floor(world.X / 2f) * 2f, MathF.Floor(world.Y / 2f) * 2f);
            sb.Draw(px, at - Main.screenPosition, one, color, 0f, Vector2.Zero, 2f, SpriteEffects.None, 0f);
        }

        // ---------- ЧАСТИЦЫ ----------
        // Песок, сорвавшийся с кромки воткнутого копья: часть не долетает и осыпается вниз
        public static void EmitCrumble(Texture2D tex, float p, in Pose source)
        {
            Ensure(tex);
            if (Main.dedServ || _grains.Length == 0)
                return;
            float front = SourceFront(p);
            for (int tries = 0; tries < 6; tries++)
            {
                ref Grain g = ref _grains[Main.rand.Next(_grains.Length)];
                if (Math.Abs(g.Order - front) > EdgeOrder * 0.5f)
                    continue;
                SoAParticles.SpawnGrain(source.World(g.Tex), new Vector2(Main.rand.NextFloatDirection() * 0.6f, -Main.rand.NextFloat(0.2f, 1.2f)),
                    SandColors[2 + Main.rand.Next(2)], Main.rand.Next(24, 40), 0.18f);
                return;
            }
        }

        // Блики там, где песок только что встал на место в руке
        public static void EmitArrivals(Texture2D tex, float p, in Pose hand)
        {
            Ensure(tex);
            if (Main.dedServ || _grains.Length == 0)
                return;
            float front = HandFront(p);
            for (int tries = 0; tries < 6; tries++)
            {
                ref Grain g = ref _grains[Main.rand.Next(_grains.Length)];
                if (g.Order > front || g.Order < front - EdgeOrder * 0.4f)
                    continue;
                SoAParticles.SpawnGlint(hand.World(g.Tex), g.Water ? TideSpearFx.Foam : Glint, 6f, 6);
                return;
            }
        }

        // Свет вдоль реки: пара точек на средней дуге
        public static void LightStream(float p, in Pose from, in Pose to)
        {
            if (_grains.Length == 0)
                return;
            for (int k = 0; k < 3; k++)
            {
                ref Grain g = ref _grains[(k * 97) % _grains.Length];
                Vector2 at = GrainAt(g, MathHelper.Clamp(g.Order * LaunchSpan + Flight * (0.25f + 0.25f * k), 0f, 1f), from, to, out _);
                Lighting.AddLight(at, new Vector3(0.32f, 0.28f, 0.18f) * (0.4f + 0.6f * MathF.Min(p * 4f, 1f)));
            }
        }

        // ---------- ПОСАДКА ----------
        // Копьё собралось: силуэт вспыхивает пеной и чуть подпрыгивает в руке, уже после того
        // как снаряд пересборки исчез (рука свободна сразу). Очередь — чистая косметика клиента
        private struct Settle
        {
            public int Player;
            public Vector2 Offset;
            public float Rotation;
            public float Scale;
            public int Life;
        }

        private const int SettleTicks = 16;
        private const int MaxSettles = 8;
        private static readonly Settle[] _settles = new Settle[MaxSettles];
        private static int _settleCount;

        public static void Complete(Player owner, in Pose hand, Texture2D tex)
        {
            if (Main.dedServ)
                return;

            if (_settleCount < MaxSettles)
            {
                _settles[_settleCount++] = new Settle
                {
                    Player = owner.whoAmI,
                    Offset = hand.Center - owner.MountedCenter,
                    Rotation = hand.Rotation,
                    Scale = hand.Scale,
                    Life = SettleTicks,
                };
            }

            Vector2 axis = (hand.Rotation - MathHelper.PiOver2).ToRotationVector2();
            Vector2 tip = hand.Center + axis * ((RoyalRegaliaProjectile.SpriteLength - RoyalRegaliaProjectile.GripOffset) * hand.Scale);
            TideSpearFx.RingBurst(owner.MountedCenter, 14, 4.5f, 8f);
            TideSpearFx.Hit(hand.Center + axis * 20f, axis.ToRotation(), 44f, false, 12);
            SoAParticles.SpawnGlint(tip, TideSpearFx.Foam, 24f, 14);
            SoAParticles.SpawnGlow(hand.Center, Vector2.Zero, new Color(255, 236, 170) * 0.5f, 30f, 90f, 12);
            SoAParticles.AddLight(hand.Center, new Color(255, 236, 170), 1.6f, 14);

            // Лишний песок ссыпается с древка
            for (int i = 0; i < 14; i++)
            {
                Vector2 at = Vector2.Lerp(hand.Center, tip, Main.rand.NextFloat());
                SoAParticles.SpawnGrain(at, new Vector2(Main.rand.NextFloatDirection() * 1.2f, -Main.rand.NextFloat(0.5f, 2f)),
                    SandColors[Main.rand.Next(SandColors.Length)], Main.rand.Next(26, 44), 0.2f);
            }
        }

        // Тик и отрисовка — из хука TideSpearFx после ванильной пыли
        internal static void UpdateSettles()
        {
            for (int i = 0; i < _settleCount; i++)
            {
                if (--_settles[i].Life <= 0)
                    _settles[i--] = _settles[--_settleCount];
            }
        }

        internal static void ClearSettles() => _settleCount = 0;

        // Батч уже открыт: Deferred + AlphaBlend
        internal static bool HasSettles => _settleCount > 0;

        internal static void DrawSettles(SpriteBatch sb)
        {
            if (_settleCount == 0)
                return;
            int type = ModContent.ProjectileType<RoyalRegaliaThrown>();
            Main.instance.LoadProjectile(type);
            Texture2D tex = TextureAssets.Projectile[type].Value;
            Texture2D mask = SilhouetteCache.Get(tex);
            Vector2 origin = new(tex.Width / 2f, tex.Height - RoyalRegaliaProjectile.GripOffset);
            for (int i = 0; i < _settleCount; i++)
            {
                ref Settle s = ref _settles[i];
                Player owner = Main.player[s.Player];
                if (!owner.active)
                    continue;
                float t = 1f - s.Life / (float)SettleTicks;
                float pop = 1f + 0.1f * MathF.Sin(MathF.Min(t * 2f, 1f) * MathHelper.Pi);
                Color color = Color.Lerp(Color.White, TideSpearFx.Crest, t) * (1f - t * t);
                Vector2 at = owner.MountedCenter + s.Offset + new Vector2(0f, owner.gfxOffY);
                sb.Draw(mask, at - Main.screenPosition, null, SoAVfx.Additive(color), s.Rotation, origin,
                    s.Scale * pop, SpriteEffects.None, 0f);
            }
        }
    }
}
