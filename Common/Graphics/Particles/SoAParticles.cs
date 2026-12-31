using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics.Particles
{
    // Собственные частицы мода — то, чего не умеет ванильная пыль (8 px, одинаковая, живёт миг):
    //   • Debris — обломки грунта: гравитация, вращение, отскок от тайлов, освещены миром;
    //   • Smoke  — клубы пыли: растут, тормозят, оседают, освещены миром, НЕ светятся;
    //   • Streak — штрихи вдоль скорости: брызги воды, искры; светятся (аддитив);
    //   • Glow   — мягкое светящееся пятно, гаснет и сжимается;
    //   • Bubble — пузырь в воде: всплывает, покачивается, лопается у поверхности;
    //   • Flake  — снежинка: медленно падает, покачиваясь, тает, коснувшись блока;
    //   • Ember  — уголёк: пиксельная искра, всплывает завиваясь, остывает и мерцает;
    //   • Molten — капля расплава: летит дугой, застывает лужицей на блоке, в воде шипит;
    //   • Clod   — ком грунта на сетке 2 px: отскакивает, катится и оседает;
    //   • Grain  — песчинка: быстрая, тонкая, гаснет о грунт;
    //   • Puff   — клуб пыли пиксельными кадрами (SoAVfx.PuffAtlas), не мыльное пятно;
    //   • Droplet — капля воды на сетке 2 px, светится;
    //   • Shard  — осколок панциря: кувыркается, сверкая гранями;
    //   • Glint  — звёздочка-блик: вспышка и след на кромке;
    //   • TileCrack — ванильная трещина на настоящем блоке (как от кирки), строго по сетке тайлов;
    //   • TileChunk — кусок настоящего блока: летит и кувыркается шагами по 90°, рисуется кадром тайла;
    //   • Heave — кочка грунта НА поверхности (сами тайлы не двигаются): столбцы по 2 px, растёт
    //     ступенями и осыпается песком.
    // Плюс световые импульсы: настоящий свет на мир (Lighting.AddLight) на несколько тиков —
    // вспышка удара освещает грунт и стены вокруг, а не только рисуется поверх.
    //
    // Чистая косметика на клиенте. Тикается раз в игровой тик (PostUpdateDusts),
    // рисуется поверх сущностей, сразу после ванильной пыли.
    public class SoAParticles : ModSystem
    {
        private const int MaxParticles = 1500;
        private const int MaxLights = 48;
        private const int TileCrackStyles = 4;      // столбцов в ванильной TileCracks
        private const int TileCrackStages = 4;
        private const int TileCrackFrameStep = 18;
        private const int TileCrackFadeTicks = 50;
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
        private const float MoltenGravity = 0.2f;
        private const float MoltenStuck = 1f;            // Rotation капли: 0 — летит, 1 — застыла на блоке
        private const int MoltenPuddleMaxTicks = 70;     // застывшая лужица не лежит дольше этого
        private const float MoltenWideSize = 8f;         // до какой ширины растекается лужица, px
        private static readonly Color[] MoltenCooling =
        {
            new(255, 248, 214), new(255, 217, 102), new(249, 163, 27), new(250, 106, 10),
            new(232, 28, 13), new(180, 32, 42), new(115, 23, 45),
        };
        // То же у озера Шлакоеда: капли в цветах его лавы
        private static readonly Color[] LakeCooling =
        {
            new(255, 240, 176), new(255, 210, 124), new(249, 160, 72), new(224, 110, 50),
            new(168, 58, 14), new(112, 34, 8), new(70, 20, 6),
        };

        public enum Kind : byte { Debris, Smoke, Streak, Glow, Bubble, Flake, Ember, Molten, Clod, Grain, Puff, Droplet, Shard, Glint, TileCrack, TileChunk, Heave, BloodDrop }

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
            public Func<Vector2> Anchor; // Glint — точка, за которой блик едет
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
            On_Main.DoDraw_DrawNPCsOverTiles += DrawBehindNpcs;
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

        // Капля расплава. size — сторона в px мира, кратна 2. Цвет считается по возрасту: от белого
        // накала до багрового
        public static void SpawnMolten(Vector2 position, Vector2 velocity, float size = 2f, int life = 80)
        {
            if (!TryAllocate(out int index))
                return;
            ref Particle p = ref _particles[index];
            p.Kind = Kind.Molten;
            p.Position = position;
            p.Velocity = velocity;
            p.Rotation = 0f;
            p.Size = new Vector2(size);
            p.Opacity = 1f;
            p.Gravity = MoltenGravity;
            p.Drag = 0.992f;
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

        // Ком грунта: сторона кратна 2, катится после отскока
        public static void SpawnClod(Vector2 position, Vector2 velocity, Color color, float size, int life = 80)
        {
            if (!TryAllocate(out int index))
                return;
            ref Particle p = ref _particles[index];
            p.Kind = Kind.Clod;
            p.Position = position;
            p.Velocity = velocity;
            p.Spin = Main.rand.NextFloatDirection() * 0.2f;
            float cells = System.Math.Max(1f, (float)System.Math.Round(size / 2f));
            p.Size = new Vector2(cells * 2f, System.Math.Max(1f, cells - (Main.rand.NextBool() ? 1f : 0f)) * 2f);
            p.Color = color;
            p.Opacity = 1f;
            p.Gravity = 0.34f;
            p.Drag = 0.988f;
            p.Life = p.MaxLife = life;
        }

        // Песчинка: 2×2 с хвостом по скорости
        public static void SpawnGrain(Vector2 position, Vector2 velocity, Color color, int life = 40, float gravity = 0.26f)
        {
            if (!TryAllocate(out int index))
                return;
            ref Particle p = ref _particles[index];
            p.Kind = Kind.Grain;
            p.Position = position;
            p.Velocity = velocity;
            p.Color = color;
            p.Opacity = 1f;
            p.Gravity = gravity;
            p.Drag = 0.985f;
            p.Life = p.MaxLife = life;
        }

        // На сколько ячеек поднять центр клуба над грунтом, чтобы низ не лёг поверх земли
        public const float PuffLift = 11f;

        // Клуб пыли кадрами. cellPx — пикселей мира на пиксель кадра (2, 4, 6): ширина клуба 24×cellPx
        public static void SpawnPuff(Vector2 position, Vector2 velocity, Color color, int cellPx = 2,
            float opacity = 0.9f, int life = 40, float drag = 0.93f, float gravity = -0.01f)
            => AddPuff(position, velocity, color, cellPx, opacity, life, drag, gravity, 0, SoAVfx.PuffVariants);

        // Тот же клуб, но из круглых комьев (SoAVfx.CloudAtlas): пыль и пена короля. Размеры — как у SpawnPuff,
        // а пиксель всегда 2×2
        public static void SpawnCloud(Vector2 position, Vector2 velocity, Color color, int cellPx = 2,
            float opacity = 0.9f, int life = 40, float drag = 0.93f, float gravity = -0.01f)
            => AddPuff(position, velocity, color, cellPx, opacity, life, drag, gravity, SoAVfx.PuffVariants, SoAVfx.CloudVariants);

        // Строки атласа: сперва шумные клубы, за ними клубы из комьев. Случайная — только после TryAllocate:
        // на сервере частиц нет, и лишний Main.rand сдвигал бы там ход боя
        private static void AddPuff(Vector2 position, Vector2 velocity, Color color, int cellPx,
            float opacity, int life, float drag, float gravity, int firstRow, int rows)
        {
            if (!TryAllocate(out int index))
                return;
            ref Particle p = ref _particles[index];
            p.Kind = Kind.Puff;
            p.Position = position;
            p.Velocity = velocity;
            p.Size = new Vector2(cellPx);
            p.EndSize = firstRow + Main.rand.Next(rows);
            p.Rotation = Main.rand.NextBool() ? 1f : 0f; // зеркало по X
            p.Color = color;
            p.Opacity = opacity;
            p.Gravity = gravity;
            p.Drag = drag;
            p.Life = p.MaxLife = life;
        }

        // Капля воды: 2×2 с коротким следом, светится. Малая гравитация и сильное торможение
        // дают водяную взвесь: капля зависает в воздухе и медленно оседает
        public static void SpawnDroplet(Vector2 position, Vector2 velocity, Color color, float size = 2f, int life = 36,
            float gravity = 0.28f, float drag = 0.99f)
        {
            if (!TryAllocate(out int index))
                return;
            ref Particle p = ref _particles[index];
            p.Kind = Kind.Droplet;
            p.Position = position;
            p.Velocity = velocity;
            p.Size = new Vector2(size);
            p.Color = color;
            p.Opacity = 1f;
            p.Gravity = gravity;
            p.Drag = drag;
            p.Life = p.MaxLife = life;
        }

        // Капля красной воды: та же капля, но непрозрачная и в свете мира — со свечением она днём белела
        public static void SpawnBloodDrop(Vector2 position, Vector2 velocity, Color color, float size = 2f, int life = 36,
            float gravity = 0.28f, float drag = 0.99f)
        {
            int before = _count;
            SpawnDroplet(position, velocity, color, size, life, gravity, drag);
            if (_count > before)
                _particles[_count - 1].Kind = Kind.BloodDrop;
        }

        // Осколок панциря: кувыркается и сверкает гранями
        public static void SpawnShard(Vector2 position, Vector2 velocity, Color color, float size, int life = 60)
        {
            if (!TryAllocate(out int index))
                return;
            ref Particle p = ref _particles[index];
            p.Kind = Kind.Shard;
            p.Position = position;
            p.Velocity = velocity;
            p.Rotation = Main.rand.NextFloat(MathHelper.TwoPi);
            p.Spin = Main.rand.NextFloatDirection() * 0.35f;
            p.Size = new Vector2(size, size * 0.6f);
            p.Color = color;
            p.Opacity = 1f;
            p.Gravity = 0.3f;
            p.Drag = 0.985f;
            p.Life = p.MaxLife = life;
        }

        // Блик-звёздочка: быстро раскрывается и сжимается
        public static void SpawnGlint(Vector2 position, Color color, float size, int life = 12, Func<Vector2> anchor = null)
        {
            if (!TryAllocate(out int index))
                return;
            ref Particle p = ref _particles[index];
            p.Kind = Kind.Glint;
            p.Position = position;
            p.Anchor = anchor;
            p.Size = new Vector2(size);
            p.Color = color;
            p.Opacity = 1f;
            p.Life = p.MaxLife = life;
        }

        // Трещина на блоке: stage 0..3 — кадры ванильной текстуры. Только на целом сплошном блоке:
        // на склонах ваниль трещин не рисует. Повторный удар по тому же блоку углубляет трещину
        // heat > 0 — трещина столько тиков светится изнутри (жар удара, король под самой поверхностью)
        public static void SpawnTileCrack(int tileX, int tileY, int stage, int life = 240, int heat = 0)
        {
            if (Main.dedServ || !WorldGen.InWorld(tileX, tileY))
                return;
            Tile tile = Framing.GetTileSafely(tileX, tileY);
            if (!tile.HasUnactuatedTile || !Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType]
                || tile.Slope != Terraria.ID.SlopeType.Solid || tile.IsHalfBlock)
                return;

            Vector2 position = new(tileX * 16f, tileY * 16f);
            for (int i = 0; i < _count; i++)
            {
                ref Particle old = ref _particles[i];
                if (old.Kind != Kind.TileCrack || old.Position != position)
                    continue;
                old.Size.Y = Math.Max(old.Size.Y, stage);
                if (heat > 0)
                {
                    // Жар считается от рождения: повторный удар разжигает трещину заново
                    old.Life = old.MaxLife = Math.Max(old.Life, life);
                    old.EndSize = heat;
                }
                else
                {
                    // Без жара возраст не трогаем: иначе холодный повтор зажёг бы старый жар снова
                    int age = old.MaxLife - old.Life;
                    int left = Math.Max(old.Life, life);
                    old.MaxLife = left + age;
                    old.Life = left;
                }
                return;
            }

            if (!TryAllocate(out int index))
                return;
            ref Particle p = ref _particles[index];
            p.Kind = Kind.TileCrack;
            p.Position = position;
            p.Size = new Vector2(Main.rand.Next(TileCrackStyles), Math.Clamp(stage, 0, TileCrackStages - 1));
            p.EndSize = heat;
            p.Opacity = 1f;
            p.Life = p.MaxLife = life;
        }

        // Кусок настоящего блока из точки (tileX, tileY): берёт его текстуру и кадр. Нет сплошного
        // блока — вместо куска летит обычный ком того же цвета
        public static void SpawnTileChunk(Vector2 position, Vector2 velocity, int tileX, int tileY, Color fallback, int life = 90)
        {
            if (Main.dedServ)
                return;
            Tile tile = Framing.GetTileSafely(tileX, tileY);
            if (!tile.HasUnactuatedTile || !Main.tileSolid[tile.TileType] || Main.tileSolidTop[tile.TileType])
            {
                SpawnClod(position, velocity, fallback, 12f, life);
                return;
            }
            if (!TryAllocate(out int index))
                return;
            Main.instance.LoadTiles(tile.TileType);
            ref Particle p = ref _particles[index];
            p.Kind = Kind.TileChunk;
            p.Position = position;
            p.Velocity = velocity;
            p.Spin = Main.rand.NextFloatDirection() * 0.22f;
            p.Size = new Vector2(tile.TileFrameX, tile.TileFrameY); // кадр тайла
            p.EndSize = tile.TileType;
            p.Opacity = 1f;
            p.Gravity = 0.36f;
            p.Drag = 0.988f;
            p.Life = p.MaxLife = life;
        }

        // Кочка на поверхности: bottomY — верх блока грунта, widthPx и heightPx — размер на пике.
        // Сама по себе не сдвигает тайлы: это куча песка поверх земли. Осыпается к концу жизни
        public static void SpawnHeave(float centerX, float bottomY, float widthPx, float heightPx, Color color, int life = 60, float riseShare = HeaveRiseShare)
        {
            if (!TryAllocate(out int index))
                return;
            ref Particle p = ref _particles[index];
            p.Kind = Kind.Heave;
            p.Position = new Vector2(centerX, bottomY);
            p.Size = new Vector2(widthPx, heightPx);
            p.EndSize = Main.rand.NextFloat(1000f); // зерно профиля
            p.Color = color;
            p.Opacity = 1f;
            p.Drag = riseShare; // доля жизни на подъём: кочка-телеграф растёт весь телеграф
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

                if (p.Kind != Kind.Heave)
                {
                    p.Velocity.Y += p.Gravity;
                    p.Velocity *= p.Drag;
                    p.Rotation += p.Spin;
                }

                if (p.Kind is Kind.Debris or Kind.Clod or Kind.Shard or Kind.TileChunk)
                {
                    MoveDebris(ref p);
                }
                else if (p.Kind == Kind.Heave)
                {
                    SpillHeave(ref p);
                }
                else if (p.Kind is Kind.Grain or Kind.Droplet or Kind.BloodDrop)
                {
                    MoveGrain(ref p);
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
                else if (p.Kind == Kind.Molten)
                {
                    MoveMolten(ref p);
                }
                else if (p.Anchor != null)
                {
                    p.Position = p.Anchor();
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

        // Кочка растёт и оседает кадрами, с неё сыплется песок; в конце жизни — струйка песка
        private const float HeaveRiseShare = 0.16f;
        private const float HeaveFallShare = 0.34f;

        private static float HeaveHeight(in Particle p)
        {
            float age = Age(p);
            float up = MathHelper.Clamp(age / Math.Max(p.Drag, 0.01f), 0f, 1f);
            float down = MathHelper.Clamp((1f - age) / HeaveFallShare, 0f, 1f);
            float height = p.Size.Y * MathF.Min(up * (2f - up), down * down * (3f - 2f * down));
            return MathF.Round(height / 2f) * 2f; // сетка арта
        }

        private static void SpillHeave(ref Particle p)
        {
            float age = Age(p);
            if (age < 1f - HeaveFallShare || !Main.rand.NextBool(3) || p.Size.Y < 6f)
                return;
            float along = Main.rand.NextFloatDirection() * p.Size.X * 0.45f;
            float bell = HeaveBell(along / (p.Size.X * 0.5f));
            SpawnGrain(p.Position + new Vector2(along, -HeaveHeight(p) * bell - 2f),
                new Vector2(Math.Sign(along) * Main.rand.NextFloat(0.4f, 1.6f), -Main.rand.NextFloat(0.2f, 1.2f)),
                Color.Lerp(p.Color, Color.White, 0.2f), Main.rand.Next(14, 24));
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

        // Летит, пока не коснётся блока: на грунте сразу гаснет
        private static void MoveGrain(ref Particle p)
        {
            p.Position += p.Velocity;
            if (Collision.SolidCollision(p.Position - new Vector2(1f), 2, 2))
                p.Life = Math.Min(p.Life, 2);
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

        // Летит дугой; на блоке застывает лужицей и растекается, в воде шипит и гаснет
        private static void MoveMolten(ref Particle p)
        {
            if (p.Rotation >= MoltenStuck)
            {
                p.Velocity = Vector2.Zero;
                return;
            }

            // Родилась внутри блока (замах прошёл под ногами) — в грунте её не видно
            if (Collision.SolidCollision(p.Position - Vector2.One, 2, 1))
            {
                p.Life = 1;
                return;
            }

            Vector2 next = p.Position + p.Velocity;
            Tile tile = Framing.GetTileSafely(next.ToTileCoordinates());
            if (tile.LiquidAmount > 0 && tile.LiquidType == Terraria.ID.LiquidID.Water)
            {
                SpawnSmoke(p.Position, new Vector2(0f, -0.6f), new Color(180, 180, 190), 6f, 20f, 0.4f, 24);
                p.Life = 1;
                return;
            }

            if (Collision.SolidCollision(next - new Vector2(1f), 2, 2))
            {
                bool floor = p.Velocity.Y > 0f && Collision.SolidCollision(p.Position + new Vector2(-1f, p.Velocity.Y - 1f), 2, 2);
                if (!floor)
                {
                    // Стена или потолок: дальше стекает вниз, а не висит в воздухе рядом
                    p.Velocity = new Vector2(0f, Math.Max(p.Velocity.Y, 0f));
                    return;
                }

                // Верх блока, которого коснулся нижний край капли (+1 px)
                Point ground = new Vector2(p.Position.X, next.Y + 1f).ToTileCoordinates();
                p.Position.Y = ground.Y * 16f + (Framing.GetTileSafely(ground).IsHalfBlock ? 8f : 0f) - 2f;
                p.Rotation = MoltenStuck;
                p.Velocity = Vector2.Zero;
                p.Gravity = 0f;
                p.Size.X = Math.Min(p.Size.X * 2f, MoltenWideSize);
                p.Life = Math.Min(p.Life, MoltenPuddleMaxTicks);
                return;
            }
            p.Position = next;
        }

        // Всплывает с покачиванием; false — вышел из воды или упёрся в блок и лопнул
        private static bool MoveBubble(ref Particle p)
        {
            if (p.Velocity.Y < -BubbleMaxRise)
                p.Velocity.Y = -BubbleMaxRise;
            p.Position += p.Velocity + new Vector2((float)Math.Sin(p.Rotation) * BubbleWobble, 0f);

            Tile tile = Framing.GetTileSafely(p.Position.ToTileCoordinates());
            bool inWater = tile.LiquidAmount > 0 && tile.LiquidType == Terraria.ID.LiquidID.Water;
            bool blocked = tile.HasUnactuatedTile && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];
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

        // Король всегда впереди своих эффектов: крупные формы удара и клубы пыли — под NPC.
        // Батч здесь закрыт (между тайлами и NPC), открываем свой
        private static void DrawBehindNpcs(On_Main.orig_DoDraw_DrawNPCsOverTiles orig, Main self)
        {
            SpriteBatch sb = Main.spriteBatch;
            SoAImpactFx.Draw(sb, behindNpcs: true);
            if (_count > 0)
                DrawPuffs(sb);
            orig(self);
        }

        private static void DrawPuffs(SpriteBatch sb)
        {
            bool begun = false;
            for (int i = 0; i < _count; i++)
            {
                ref Particle p = ref _particles[i];
                if (p.Kind != Kind.Puff)
                    continue;
                if (!begun)
                {
                    begun = true;
                    sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                        DepthStencilState.None, Main.Rasterizer, null,
                        Main.GameViewMatrix.TransformationMatrix);
                }
                DrawPuff(sb, ref p);
            }
            if (begun)
                sb.End();
        }

        private static void DrawAfterDust(On_Main.orig_DrawDust orig, Main self)
        {
            orig(self);
            SpriteBatch sb = Main.spriteBatch;

            // Слои: частицы → мелкие вспышки → телеграфы. Опасность всегда сверху: зона удара
            // не должна тонуть в брызгах и пыли. Крупные формы и клубы — в DrawBehindNpcs
            if (_count > 0)
                DrawParticles(sb);
            SoAImpactFx.Draw(sb, behindNpcs: false);
            SoAVfx.FlushDangerZones(sb);
        }

        private static void DrawParticles(SpriteBatch sb)
        {

            // Обломки и пыль — непрозрачные и освещённые миром: в темноте темнеют вместе с грунтом
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, Main.DefaultSamplerState,
                DepthStencilState.None, Main.Rasterizer, null,
                Main.GameViewMatrix.TransformationMatrix);
            for (int i = 0; i < _count; i++)
            {
                ref Particle p = ref _particles[i];
                if (p.Kind == Kind.Smoke)
                    DrawSmoke(sb, ref p);
                else if (p.Kind == Kind.Debris)
                    DrawDebris(sb, ref p);
                else if (p.Kind == Kind.Clod)
                    DrawClod(sb, ref p);
                else if (p.Kind == Kind.Grain)
                    DrawGrain(sb, ref p);
                else if (p.Kind == Kind.Shard)
                    DrawShard(sb, ref p);
                else if (p.Kind == Kind.TileCrack)
                    DrawTileCrack(sb, ref p);
                else if (p.Kind == Kind.TileChunk)
                    DrawTileChunk(sb, ref p);
                else if (p.Kind == Kind.Heave)
                    DrawHeave(sb, ref p);
                else if (p.Kind == Kind.BloodDrop)
                    DrawDroplet(sb, ref p);
            }
            sb.End();

            // Брызги, искры, свечения — светятся сами
            sb.Begin(SpriteSortMode.Deferred, SoAVfx.GlowBlend, Main.DefaultSamplerState,
                DepthStencilState.None, Main.Rasterizer, null,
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
                else if (p.Kind == Kind.Molten)
                    DrawMolten(sb, ref p);
                else if (p.Kind == Kind.Droplet)
                    DrawDroplet(sb, ref p);
                else if (p.Kind == Kind.Glint)
                    DrawGlint(sb, ref p);
                else if (p.Kind == Kind.TileCrack && p.EndSize > 0f)
                    DrawTileCrackHeat(sb, ref p);
            }
            sb.End();
        }

        // Пиксельная капля на сетке арта с коротким хвостом по скорости; застывшая — плоская
        // лужица. Цвет — ступени остывания, без плавных переходов
        private static void DrawMolten(SpriteBatch sb, ref Particle p)
        {
            float age = Age(p);
            int step = Math.Min((int)(age * MoltenCooling.Length), MoltenCooling.Length - 1);
            Color color = Color.Lerp(MoltenCooling[step], LakeCooling[step], Atmosphere.LavaLairBackdrop.LakeShown) * Math.Min((1f - age) / 0.2f, 1f);
            bool stuck = p.Rotation >= MoltenStuck;

            Texture2D glow = SoAVfx.SoftGlow;
            sb.Draw(glow, p.Position - Main.screenPosition, null, color * 0.28f, 0f, glow.Size() / 2f,
                p.Size.X * 3.5f / glow.Width, SpriteEffects.None, 0f);

            Texture2D quad = SoAVfx.Quad;
            Vector2 screen = Main.screenPosition.Floor();
            Vector2 cell = Snap(p.Position);
            Vector2 size = stuck ? new Vector2(p.Size.X, 2f) : p.Size;
            sb.Draw(quad, cell - screen - (stuck ? new Vector2(p.Size.X / 2f, 0f) : Vector2.Zero), null, color, 0f, Vector2.Zero,
                size / quad.Width, SpriteEffects.None, 0f);

            if (!stuck && p.Velocity.LengthSquared() > 4f)
            {
                sb.Draw(quad, Snap(p.Position - p.Velocity * 1.2f) - screen, null, color * 0.55f, 0f, Vector2.Zero,
                    2f / quad.Width, SpriteEffects.None, 0f);
            }
        }

        private static Vector2 Snap(Vector2 world)
            => new((float)Math.Floor(world.X / 2f) * 2f, (float)Math.Floor(world.Y / 2f) * 2f);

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

        // Кадр по возрасту; весь рост и рассыпание нарисованы в самих кадрах, масштаб целый
        private static void DrawPuff(SpriteBatch sb, ref Particle p)
        {
            float age = Age(p);
            int frame = Math.Min((int)(age * SoAVfx.PuffFrames), SoAVfx.PuffFrames - 1);
            int row = (int)p.EndSize;
            float cell = p.Size.X;
            Texture2D atlas = SoAVfx.PuffAtlas;
            int side = SoAVfx.PuffCell;
            if (row >= SoAVfx.PuffVariants)
            {
                bool large = cell >= 4f;
                row -= SoAVfx.PuffVariants;
                atlas = SoAVfx.CloudAtlas(large);
                side = SoAVfx.CloudCell(large);
                if (large)
                    cell *= 0.5f;
            }
            Rectangle src = new(frame * side, row * side, side, side);
            float half = side * cell * 0.5f;
            Vector2 at = Snap(p.Position - new Vector2(half)) - Main.screenPosition.Floor();
            SpriteEffects fx = p.Rotation > 0.5f ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            sb.Draw(atlas, at, src, Lit(p.Position, p.Color) * p.Opacity, 0f, Vector2.Zero, cell, fx, 0f);
        }

        private static void DrawClod(SpriteBatch sb, ref Particle p)
        {
            float fade = MathHelper.Clamp(p.Life / (float)DebrisFadeTicks, 0f, 1f);
            Texture2D quad = SoAVfx.Quad;
            Vector2 cell = Snap(p.Position) - Main.screenPosition.Floor();
            Color body = Lit(p.Position, p.Color) * (p.Opacity * fade);
            Color lit = Lit(p.Position, Color.Lerp(p.Color, Color.White, 0.3f)) * (p.Opacity * fade);
            Color shade = Lit(p.Position, Color.Lerp(p.Color, Color.Black, 0.45f)) * (p.Opacity * fade);
            bool wide = (int)(p.Rotation / MathHelper.PiOver2) % 2 == 0; // кувыркается шагами по 90°: в пикселях ровно
            Vector2 size = wide ? p.Size : new Vector2(p.Size.Y, p.Size.X);
            sb.Draw(quad, cell, null, body, 0f, Vector2.Zero, size / quad.Width, SpriteEffects.None, 0f);
            sb.Draw(quad, cell, null, lit, 0f, Vector2.Zero, new Vector2(size.X, 2f) / quad.Width, SpriteEffects.None, 0f);
            if (size.Y > 2f)
                sb.Draw(quad, cell + new Vector2(0f, size.Y - 2f), null, shade, 0f, Vector2.Zero, new Vector2(size.X, 2f) / quad.Width, SpriteEffects.None, 0f);
        }

        private static void DrawGrain(SpriteBatch sb, ref Particle p)
        {
            float fade = Math.Min((1f - Age(p)) / 0.3f, 1f);
            Texture2D quad = SoAVfx.Quad;
            Vector2 screen = Main.screenPosition.Floor();
            Color color = Lit(p.Position, p.Color) * fade;
            sb.Draw(quad, Snap(p.Position) - screen, null, color, 0f, Vector2.Zero, 2f / quad.Width, SpriteEffects.None, 0f);
            if (p.Velocity.LengthSquared() > 12f)
                sb.Draw(quad, Snap(p.Position - p.Velocity) - screen, null, color * 0.55f, 0f, Vector2.Zero, 2f / quad.Width, SpriteEffects.None, 0f);
        }

        private static void DrawShard(SpriteBatch sb, ref Particle p)
        {
            float fade = MathHelper.Clamp(p.Life / (float)DebrisFadeTicks, 0f, 1f);
            float face = Math.Abs((float)Math.Cos(p.Rotation * 2f));
            Texture2D quad = SoAVfx.Quad;
            // Блеск только в полёте и под светом места: в темноте и на грунте осколок не белеет
            bool glint = face > 0.92f && p.Velocity.LengthSquared() > 1f;
            Color color = Lit(p.Position, glint ? Color.Lerp(p.Color, Color.White, 0.7f) : p.Color) * (p.Opacity * fade);
            sb.Draw(quad, p.Position - Main.screenPosition, null, color, p.Rotation, quad.Size() / 2f,
                new Vector2(p.Size.X * MathHelper.Lerp(0.3f, 1f, face), p.Size.Y) / quad.Width, SpriteEffects.None, 0f);
        }

        private static void DrawDroplet(SpriteBatch sb, ref Particle p)
        {
            float fade = Math.Min((1f - Age(p)) / 0.35f, 1f);
            Texture2D quad = SoAVfx.Quad;
            Vector2 screen = Main.screenPosition.Floor();
            Color color = p.Color * (p.Opacity * fade);
            if (p.Kind == Kind.BloodDrop)
                color = new Color(p.Color.ToVector3() * SoAImpactFx.BloodWaterLight(p.Position)) * (p.Opacity * fade);
            sb.Draw(quad, Snap(p.Position) - screen, null, color, 0f, Vector2.Zero, p.Size / quad.Width, SpriteEffects.None, 0f);
            sb.Draw(quad, Snap(p.Position - p.Velocity * 0.9f) - screen, null, color * 0.5f, 0f, Vector2.Zero, 2f / quad.Width, SpriteEffects.None, 0f);
        }

        // Звезда из двух перекрещенных штрихов: раскрылась и схлопнулась
        private static void DrawGlint(SpriteBatch sb, ref Particle p)
        {
            float age = Age(p);
            float open = age < 0.3f ? age / 0.3f : 1f - (age - 0.3f) / 0.7f;
            float length = p.Size.X * open;
            if (length < 2f)
                return;
            Texture2D tex = SoAVfx.SoftStreak;
            Vector2 at = p.Position - Main.screenPosition;
            Color color = p.Color * (0.4f + 0.6f * open);
            Vector2 horizontal = new Vector2(length, Math.Max(2f, length * 0.07f)) / new Vector2(tex.Width, tex.Height);
            Vector2 vertical = new Vector2(length * 0.7f, Math.Max(2f, length * 0.07f)) / new Vector2(tex.Width, tex.Height);
            sb.Draw(tex, at, null, color, 0f, tex.Size() / 2f, horizontal, SpriteEffects.None, 0f);
            sb.Draw(tex, at, null, color, MathHelper.PiOver2, tex.Size() / 2f, vertical, SpriteEffects.None, 0f);
        }

        // Та же текстура и те же кадры, что у Main.DrawTileCracks. Блок исчез — трещина тоже
        private static void DrawTileCrack(SpriteBatch sb, ref Particle p)
        {
            int tileX = (int)(p.Position.X / 16f);
            int tileY = (int)(p.Position.Y / 16f);
            if (!Framing.GetTileSafely(tileX, tileY).HasTile)
                return;
            Rectangle frame = new((int)p.Size.X * TileCrackFrameStep, (int)p.Size.Y * TileCrackFrameStep, 16, 16);
            float fade = Math.Min(p.Life / (float)TileCrackFadeTicks, 1f);
            sb.Draw(TextureAssets.TileCrack.Value, p.Position - Main.screenPosition.Floor(), frame,
                Lighting.GetColor(tileX, tileY) * fade, 0f, Vector2.Zero, 1f, SpriteEffects.None, 0f);
        }

        // Жар в трещине: тот же кадр белым силуэтом, аддитивно. Остывает от жёлтого к багровому
        private static readonly Color CrackHeatHot = new(255, 214, 120);
        private static readonly Color CrackHeatCold = new(255, 70, 24);

        private static void DrawTileCrackHeat(SpriteBatch sb, ref Particle p)
        {
            float age = (p.MaxLife - p.Life) / p.EndSize;
            if (age >= 1f)
                return;
            int tileX = (int)(p.Position.X / 16f);
            int tileY = (int)(p.Position.Y / 16f);
            if (!Framing.GetTileSafely(tileX, tileY).HasTile)
                return;
            Rectangle frame = new((int)p.Size.X * TileCrackFrameStep, (int)p.Size.Y * TileCrackFrameStep, 16, 16);
            float glow = (1f - age) * (1f - age);
            Color color = Color.Lerp(CrackHeatCold, CrackHeatHot, glow) * glow;
            Texture2D mask = SilhouetteCache.Get(TextureAssets.TileCrack.Value);
            Vector2 at = p.Position - Main.screenPosition.Floor();
            sb.Draw(mask, at, frame, color, 0f, Vector2.Zero, 1f, SpriteEffects.None, 0f);
            // Отсвет на блоке вокруг щели — только пока трещина горячая
            if (glow > 0.3f)
            {
                Texture2D soft = SoAVfx.SoftGlow;
                sb.Draw(soft, at + new Vector2(8f), null, CrackHeatCold * (glow * 0.22f), 0f, soft.Size() / 2f, 44f / soft.Width, SpriteEffects.None, 0f);
            }
        }

        // Настоящий блок, кувыркается шагами по 90°: при произвольном угле пиксели поплыли бы
        private static void DrawTileChunk(SpriteBatch sb, ref Particle p)
        {
            int type = (int)p.EndSize;
            if (type < 0 || type >= TextureAssets.Tile.Length || TextureAssets.Tile[type] == null)
                return;
            // Угловатый ком, а не целый блок; в последние тики крошится ступенями, а не бледнеет
            int stage = p.Life > DebrisFadeTicks * 2 / 3 ? 0 : p.Life > DebrisFadeTicks / 3 ? 1 : 2;
            float rotation = MathF.Floor(p.Rotation / MathHelper.PiOver2) * MathHelper.PiOver2;
            Vector2 at = Snap(p.Position) - Main.screenPosition.Floor() + new Vector2(0f, stage * 2f); // низ остаётся на грунте
            Color light = Lighting.GetColor(p.Position.ToTileCoordinates());
            DrawTileLump(sb, type, p.Size, at, stage, light.MultiplyRGB(ChunkShade), rotation);
            DrawTileLump(sb, type, p.Size, at - new Vector2(0f, 2f), stage, light, rotation);
        }

        // Полосы силуэта кома: целый 12 px, обкрошенный 8 px, крошка 4 px
        private static readonly Rectangle[][] ChunkShapes =
        {
            new Rectangle[] { new(2, 0, 8, 2), new(0, 2, 12, 6), new(0, 8, 10, 2), new(4, 10, 6, 2) },
            new Rectangle[] { new(2, 0, 4, 2), new(0, 2, 8, 4), new(2, 6, 6, 2) },
            new Rectangle[] { new(0, 0, 4, 2), new(2, 2, 2, 2) },
        };
        private static readonly Color ChunkShade = new(115, 107, 128); // тень снизу

        // Кусок кадра тайла по силуэту: низ кадра, чтобы у травы был виден и грунт
        private static void DrawTileLump(SpriteBatch sb, int type, Vector2 frame, Vector2 at, int stage, Color color, float rotation)
        {
            int half = 6 - stage * 2;
            Point corner = new((int)frame.X + 8 - half, (int)frame.Y + 10 - half);
            foreach (Rectangle band in ChunkShapes[stage])
            {
                Rectangle part = new(corner.X + band.X, corner.Y + band.Y, band.Width, band.Height);
                sb.Draw(TextureAssets.Tile[type].Value, at, part, color, rotation, new Vector2(half - band.X, half - band.Y), 1f, SpriteEffects.None, 0f);
            }
        }

        // Профиль кочки: купол с зубчатым верхом, 1 в центре и 0 у краёв
        private static float HeaveBell(float x)
        {
            float k = 1f - x * x;
            return k <= 0f ? 0f : k * MathF.Sqrt(k);
        }

        private static float HeaveJag(int column, float seed)
        {
            float v = MathF.Sin(column * 12.9898f + seed) * 43758.547f;
            return v - MathF.Floor(v);
        }

        // Столбики по 2 px. Цвет: светлая кромка сверху, тело, тёмный низ — свет мира берётся по точке
        private static void DrawHeave(SpriteBatch sb, ref Particle p)
        {
            float height = HeaveHeight(p);
            if (height < 2f)
                return;

            Texture2D quad = SoAVfx.Quad;
            float scale = 2f / quad.Width;
            int half = (int)(p.Size.X / 4f);
            float screenX = (float)Math.Floor(p.Position.X / 2f) * 2f - Main.screenPosition.Floor().X;
            float screenY = (float)Math.Floor(p.Position.Y / 2f) * 2f - Main.screenPosition.Floor().Y;
            Color light = Lighting.GetColor((p.Position - new Vector2(0f, 8f)).ToTileCoordinates());
            Color body = p.Color.MultiplyRGB(light);
            Color top = Color.Lerp(p.Color, Color.White, 0.3f).MultiplyRGB(light);
            Color deep = Color.Lerp(p.Color, Color.Black, 0.38f).MultiplyRGB(light);

            for (int column = -half; column <= half; column++)
            {
                float x = column / (half + 1f);
                float jag = HeaveJag(column >> 1, p.EndSize);
                int cells = (int)(height * 0.5f * HeaveBell(x) * (0.84f + 0.16f * jag));
                if (cells <= 0)
                    continue;
                Vector2 at = new(screenX + column * 2f, screenY - cells * 2f);
                sb.Draw(quad, at + new Vector2(0f, 2f), null, body, 0f, Vector2.Zero, new Vector2(scale, scale * Math.Max(0, cells - 1)), SpriteEffects.None, 0f);
                sb.Draw(quad, at, null, top, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                if (cells >= 3)
                    sb.Draw(quad, new Vector2(at.X, screenY - 2f), null, deep, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                // Крапинки: песок не бывает одного тона
                if (cells >= 4 && jag > 0.72f)
                    sb.Draw(quad, new Vector2(at.X, screenY - (int)(cells * jag) * 2f), null, deep, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            }
        }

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
