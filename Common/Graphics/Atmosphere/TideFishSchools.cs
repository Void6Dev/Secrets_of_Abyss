using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Config;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems;
using SoADev.Common.Systems.JungleLake;
using SoADev.Common.Utils;
using SoADev.Content.Biomes;
using SoADev.Content.Dusts;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Рыба, которая живёт в воде сама по себе:
    //   • стаи в толще воды Ничьего берега — серебристые сардины в порту (зона I), тёмные мальки
    //     со светящейся точкой в Чёрном лесу (II) и редкие в Городе (III). Стая идёт вдоль воды,
    //     огибает грунт, держится ниже зеркала. Кто проплывает рядом — рыбы шарахаются, быстрый
    //     пловец или удар рядом пугают всю стаю: она бросается прочь и потом собирается снова.
    //     На повороте сардины вспыхивают боком на свету. В светящейся воде стая сыплет искрами;
    //   • прыгуны — рыба выскакивает над морем Ничьего берега или над болотным озером и плюхается
    //     обратно. Когда — решает AmbientMoments, здесь только сам прыжок.
    // Чистая косметика на клиенте, по сети ничего. Выключается «Живностью» в конфиге
    public class TideFishSchools : ModSystem
    {
        public enum Species : byte { Sardine, Fry, Mackerel, Carp }

        private const int MaxSchools = 8;
        private const int MaxFish = 280;
        private const int MaxJumpers = 6;
        private const int CellW = 24, CellH = 12;      // ячейка листа SchoolFish, px

        private const float SpawnMarginPx = 80f;        // новая стая — чуть за краем кадра
        private const float DespawnMarginPx = 900f;     // ушла дальше — удаляется
        private const int SpawnCheckTicks = 40;
        private const float SurfaceKeepTiles = 3f;      // не ближе к зеркалу
        private const float ProbeNearTiles = 4f, ProbeFarTiles = 8f;

        private const float FishDodgeRadius = 56f;      // от пловца рыба шарахается на этом расстоянии
        private const float FishDodgeForce = 0.9f;
        private const float SchoolFearRadius = 150f;    // быстрый пловец ближе — пугается вся стая
        private const float SchoolFearSpeed = 3.5f;
        private const int PanicTicks = 75;
        private const float PanicSpeed = 4.2f;

        private const float SparklePerFish = 0.012f;    // искр за тик от каждой рыбы при полном свечении
        private const float SpacingPx = 13f;
        private const float JumpGravity = 0.2f;
        private const int VanishTicks = 14;             // загнанная рыба растворяется за столько тиков
        private const float VanishDartSpeed = 3.5f;
        private const int BlockedVanishTicks = 24;      // тычется в грунт дольше — уходит
        private const float ChasedShare = 0.6f;         // пловец ближе этой доли радиуса — рыба загнана
        private const int SurfaceSearchTiles = 24;      // ниже отметки WaterTopY ищем зеркало на столько            // ближе соседа по стае рыба не подходит

        // Рассеянный свет толщи: у поверхности днём вода светлая, и рыба в ней видна даже там,
        // куда свет мира не дотянулся. Глубже и ночью — почти ничего
        private static readonly Vector3 WaterLightTop = new(0.34f, 0.46f, 0.58f);
        private static readonly Vector3 WaterLightFloor = new(0.04f, 0.05f, 0.09f);
        private const float WaterLightDepth = 1.2f;     // к этой глубине (DepthLevel) свет толщи гаснет
        private const float WaterLightNight = 0.22f;

        // Огонёк мальков: мятный, чтобы не путался с сине-фиолетовым планктоном
        private static readonly Color FryLure = new(150, 255, 190);

        private struct Fish
        {
            public Vector2 Position;
            public Vector2 Velocity;
            public Vector2 Slot;        // место в строю относительно центра стаи
            public float Phase;         // колыхание места в строю
            public float Tail;          // взмахи хвоста: чем быстрее плывёт, тем чаще
            public float Glint;         // вспышка бока на повороте, 0..1
            public float Fade;          // появление/уход, 0..1
            public int School;
            public bool FacingLeft;
            public int Blocked;         // сколько тиков упирается в грунт
            public bool Vanishing;      // загнали в угол — уходит в толщу и растворяется
        }

        private struct School
        {
            public bool Alive;
            public Species Species;
            public Vector2 Center;
            public Vector2 Velocity;
            public float Heading;       // куда идёт, радианы
            public float WantHeading;
            public float Cruise;        // обычная скорость, px за тик
            public float Radius;
            public int WanderTimer;
            public int Panic;           // тиков паники осталось
            public float PanicHeading;
            public int Stuck;           // тиков без открытой воды впереди
            public bool Leaving;        // уходит: рыбы гаснут и стая удаляется
        }

        private struct Jumper
        {
            public Species Species;
            public Vector2 Position;
            public Vector2 Velocity;
            public float SurfaceY;
            public bool Swamp;
            public bool Splashed;
            public int Dive;            // тиков после входа в воду
            public float Phase;
        }

        private static readonly Fish[] _fish = new Fish[MaxFish];
        private static int _fishCount;
        private static readonly School[] _schools = new School[MaxSchools];
        private static readonly Jumper[] _jumpers = new Jumper[MaxJumpers];
        private static int _jumperCount;
        private static int _spawnTimer;
        private static Asset<Texture2D> _sheet;

        // Включена ли живность (стаи, прыгуны, моменты)
        public static bool Enabled => SoAClientConfig.Instance?.AmbientLife ?? true;

        public override void Load()
        {
            if (Main.dedServ)
                return;
            _sheet = ModContent.Request<Texture2D>("SoADev/Assets/Textures/Ambience/SchoolFish");
            On_Main.DrawDust += DrawAfterDust;
        }

        public override void Unload()
        {
            _sheet = null;
            Clear();
        }

        public override void OnWorldUnload() => Clear();

        private static void Clear()
        {
            _fishCount = 0;
            _jumperCount = 0;
            Array.Clear(_schools);
        }

        #region Публичное

        // Сколько стай сейчас живёт (для моментов: пугать есть кого)
        public static int SchoolsAlive
        {
            get
            {
                int n = 0;
                foreach (School s in _schools)
                    n += s.Alive && !s.Leaving ? 1 : 0;
                return n;
            }
        }

        // Напугать все стаи в радиусе: бросаются прочь от точки
        public static void Scare(Vector2 from, float radius)
        {
            for (int i = 0; i < MaxSchools; i++)
            {
                ref School s = ref _schools[i];
                if (!s.Alive || Vector2.DistanceSquared(s.Center, from) > radius * radius)
                    continue;
                Panic(ref s, s.Center - from);
            }
        }

        // Для светящейся воды (TideAmbience): центр, скорость и радиус каждой стаи
        public static int CopySchools(Span<(Vector2 Center, Vector2 Velocity, float Radius)> into)
        {
            int n = 0;
            for (int i = 0; i < MaxSchools && n < into.Length; i++)
            {
                if (_schools[i].Alive)
                    into[n++] = (_schools[i].Center, _schools[i].Velocity, _schools[i].Radius);
            }
            return n;
        }

        // Прыжок рыбы над морем Ничьего берега рядом с кадром. false — подходящей воды не нашлось
        public static bool TryJumpTide()
        {
            if (_jumperCount >= MaxJumpers || !NobodysShoreWorldData.HasBounds)
                return false;

            Rectangle view = VisibleWorldRect();
            for (int attempt = 0; attempt < 20; attempt++)
            {
                float x = Main.rand.NextFloat(view.Left + 80f, view.Right - 80f);
                if (!TideSurfaceAt(x, out float surface) || surface < view.Top + 40f || surface > view.Bottom - 20f)
                    continue;
                if (!PlanJump(Species.Mackerel, x, surface, swamp: false))
                    continue;
                return true;
            }
            return false;
        }

        // Прыжок рыбы над болотным озером в кадре
        public static bool TryJumpSwamp()
        {
            if (_jumperCount >= MaxJumpers || !JungleLakeWorldData.Exists)
                return false;

            Rectangle view = VisibleWorldRect();
            float left = Math.Max(view.Left + 80f, JungleLakeWorldData.LeftX * 16f);
            float right = Math.Min(view.Right - 80f, JungleLakeWorldData.RightX * 16f);
            if (right <= left)
                return false;

            for (int attempt = 0; attempt < 20; attempt++)
            {
                float x = Main.rand.NextFloat(left, right);
                if (!SwampAmbience.WaterSurfaceAt(x, out float surface) || surface < view.Top + 40f || surface > view.Bottom - 20f)
                    continue;
                if (!PlanJump(Species.Carp, x, surface, swamp: true))
                    continue;
                return true;
            }
            return false;
        }

        // Плюх где-то в озере вне кадра — только волна и звук (момент «затишье»)
        public static void UnseenSwampSplash(Vector2 near, float minTiles, float maxTiles)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                float x = near.X + Main.rand.NextFloat(minTiles, maxTiles) * 16f * (Main.rand.NextBool() ? 1 : -1);
                if (!SwampAmbience.WaterSurfaceAt(x, out float surface))
                    continue;
                SwampWaterSurface.Poke(x, 5f, 4);
                SoundEngine.PlaySound(SoundID.Splash with { Volume = 0.7f, Pitch = -0.45f, PitchVariance = 0.1f, Type = SoundType.Ambient },
                    new Vector2(x, surface));
                return;
            }
        }

        // Зеркало моря Ничьего берега в этой колонке: первая вода сверху у уровня океана, над ней воздух
        public static bool TideSurfaceAt(float worldX, out float surface)
        {
            surface = 0f;
            int x = (int)(worldX / 16f);
            int top = NobodysShoreWorldData.WaterTopY;
            if (!WorldGen.InWorld(x, top + SurfaceSearchTiles, 10) || NobodysShoreWorldData.ZoneAt(x, top + 2) != 1)
                return false;

            // Вода оседает: настоящее зеркало бывает на несколько тайлов ниже отметки генерации
            for (int y = top - 6; y <= top + SurfaceSearchTiles; y++)
            {
                Tile tile = Main.tile[x, y];
                if (IsSolid(tile))
                    return false;
                if (tile.LiquidAmount == 0 || tile.LiquidType != LiquidID.Water)
                    continue;

                // Под зеркалом должно быть хотя бы три тайла чистой воды
                for (int d = 1; d <= 3; d++)
                {
                    Tile below = Main.tile[x, y + d];
                    if (IsSolid(below) || below.LiquidAmount < 200)
                        return false;
                }
                surface = y * 16f + (255 - tile.LiquidAmount) / 255f * 16f;
                return true;
            }
            return false;
        }

        #endregion

        #region Тик

        public override void PostUpdateDusts()
        {
            if (Main.dedServ)
                return;

            if (!Enabled)
            {
                Clear();
                return;
            }

            Rectangle view = VisibleWorldRect();
            UpdateSchools(view);
            UpdateFish();
            UpdateJumpers();

            if (TideAtmosphere.IsActive && --_spawnTimer <= 0)
            {
                _spawnTimer = SpawnCheckTicks;
                TrySpawnSchool(view);
            }
        }

        private static void UpdateSchools(Rectangle view)
        {
            Rectangle keep = view;
            keep.Inflate((int)DespawnMarginPx, (int)DespawnMarginPx);
            var disturbers = WaterDisturbers.Get();

            for (int i = 0; i < MaxSchools; i++)
            {
                ref School s = ref _schools[i];
                if (!s.Alive)
                    continue;

                if (!keep.Contains(s.Center.ToPoint()) || !TideAtmosphere.IsActive)
                    s.Leaving = true;

                // Быстрый пловец рядом — паника всей стаи
                foreach (WaterDisturber d in disturbers)
                {
                    if (d.Velocity.LengthSquared() < SchoolFearSpeed * SchoolFearSpeed)
                        continue;
                    float reach = SchoolFearRadius + s.Radius;
                    if (Vector2.DistanceSquared(d.Center, s.Center) < reach * reach)
                        Panic(ref s, s.Center - d.Center);
                }

                if (--s.WanderTimer <= 0)
                {
                    s.WanderTimer = Main.rand.Next(150, 360);
                    // Чаще всего идёт дальше, куда шла; иногда разворачивается
                    bool facingLeft = Math.Cos(s.WantHeading) < 0;
                    if (Main.rand.NextBool(5))
                        facingLeft = !facingLeft;
                    float tilt = Main.rand.NextFloat(-0.35f, 0.35f);
                    s.WantHeading = facingLeft ? MathHelper.Pi - tilt : tilt;
                }

                float want = s.Panic > 0 ? s.PanicHeading : s.WantHeading;
                want = AvoidObstacles(ref s, want);

                float turn = s.Panic > 0 ? 0.12f : 0.035f;
                s.Heading += MathHelper.Clamp(MathHelper.WrapAngle(want - s.Heading), -turn, turn);

                float speed = s.Cruise;
                if (s.Panic > 0)
                {
                    speed = MathHelper.Lerp(s.Cruise, PanicSpeed, s.Panic / (float)PanicTicks);
                    s.Panic--;
                }
                s.Velocity = s.Heading.ToRotationVector2() * speed;
                if (IsOpenWater(s.Center + s.Velocity * 4f))
                    s.Center += s.Velocity;
                else
                    s.Velocity = Vector2.Zero;

                if (s.Leaving && CountFish(i) == 0)
                    s.Alive = false;
            }
        }

        // Впереди грунт, воздух или край биома — ищем ближайшее к желаемому открытое направление
        private static float AvoidObstacles(ref School s, float want)
        {
            float surfaceLimit = (NobodysShoreWorldData.WaterTopY + SurfaceKeepTiles) * 16f;
            if (s.Center.Y < surfaceLimit)
                want = MathHelper.Lerp(want, Math.Cos(want) < 0 ? MathHelper.Pi - 0.6f : 0.6f, 0.5f);

            ReadOnlySpan<float> tries = stackalloc float[] { 0f, 0.5f, -0.5f, 1f, -1f, 1.6f, -1.6f, 2.4f, -2.4f, MathHelper.Pi };
            foreach (float offset in tries)
            {
                float angle = want + offset;
                if (Open(s, angle))
                {
                    s.Stuck = 0;
                    return angle;
                }
            }

            // Заперта со всех сторон — уходит; в панике (загнали) — сразу
            if (++s.Stuck > (s.Panic > 0 ? 15 : 120))
                s.Leaving = true;
            return want + MathHelper.Pi;
        }

        private static bool Open(in School s, float angle)
        {
            Vector2 dir = angle.ToRotationVector2();
            float surfaceLimit = (NobodysShoreWorldData.WaterTopY + SurfaceKeepTiles - 1f) * 16f;
            for (int k = 0; k < 2; k++)
            {
                float reach = (k == 0 ? ProbeNearTiles : ProbeFarTiles) * 16f + s.Radius;
                Vector2 probe = s.Center + dir * reach;
                if (probe.Y < surfaceLimit || !IsOpenWater(probe) || !InSchoolRange(s.Species, probe))
                    return false;
                // Стая широкая: проверяем и края строя
                Vector2 side = new Vector2(-dir.Y, dir.X) * s.Radius * 0.6f;
                if (!IsOpenWater(probe + side) || !IsOpenWater(probe - side))
                    return false;
            }
            return true;
        }

        private static void Panic(ref School s, Vector2 away)
        {
            if (away.LengthSquared() < 1f)
                away = Main.rand.NextVector2Unit();
            s.PanicHeading = away.ToRotation() + Main.rand.NextFloat(-0.3f, 0.3f);
            s.Panic = PanicTicks;
            s.WanderTimer = PanicTicks + Main.rand.Next(60, 200);
            s.WantHeading = Math.Cos(s.PanicHeading) < 0 ? MathHelper.Pi : 0f;
        }

        private static int CountFish(int school)
        {
            int n = 0;
            for (int i = 0; i < _fishCount; i++)
                n += _fish[i].School == school ? 1 : 0;
            return n;
        }

        private static void UpdateFish()
        {
            var disturbers = WaterDisturbers.Get();

            for (int i = _fishCount - 1; i >= 0; i--)
            {
                ref Fish f = ref _fish[i];
                ref School s = ref _schools[f.School];

                // Стая уходит в панике (зажали) — рыбы растворяются почти сразу
                if (s.Leaving && s.Panic > 0 && !f.Vanishing)
                    StartVanish(ref f);

                float fadeOut = f.Vanishing ? 1f / VanishTicks : 0.025f;
                f.Fade = s.Alive && !s.Leaving && !f.Vanishing ? Math.Min(f.Fade + 0.02f, 1f) : f.Fade - fadeOut;
                if (f.Fade <= 0f)
                {
                    _fish[i] = _fish[--_fishCount];
                    continue;
                }

                f.Tail += 0.02f * (8f + f.Velocity.Length() * 10f);
                if (f.Vanishing)
                {
                    // Рывок в толщу: тормозит и тает, в грунт не заходит
                    f.Velocity *= 0.9f;
                    if (IsOpenWater(f.Position + f.Velocity))
                        f.Position += f.Velocity;
                    continue;
                }

                // Место в строю колышется: стая дышит, а не едет плитой
                f.Phase += 0.02f;
                Vector2 wobble = new((float)Math.Sin(f.Phase * 1.3f + f.Slot.Y) * 4f, (float)Math.Cos(f.Phase + f.Slot.X) * 3f);
                Vector2 target = s.Center + f.Slot * (s.Panic > 0 ? 1.6f : 1f) + wobble;
                Vector2 desired = s.Velocity + (target - f.Position) * 0.045f;
                float follow = s.Panic > 0 ? 0.2f : 0.07f;
                f.Velocity = Vector2.Lerp(f.Velocity, desired, follow);

                // Пловец рядом: рыба шарахается
                bool chased = false;
                foreach (WaterDisturber d in disturbers)
                {
                    Vector2 away = f.Position - d.Center;
                    float reach = FishDodgeRadius + Math.Max(d.Hitbox.Width, d.Hitbox.Height) * 0.5f;
                    float dist2 = away.LengthSquared();
                    if (dist2 >= reach * reach || dist2 < 0.01f)
                        continue;
                    float dist = (float)Math.Sqrt(dist2);
                    f.Velocity += away / dist * (FishDodgeForce * (1f - dist / reach));
                    chased |= dist < reach * ChasedShare;
                }

                // Соседи по стае не налезают друг на друга
                for (int j = 0; j < _fishCount; j++)
                {
                    if (j == i || _fish[j].School != f.School)
                        continue;
                    Vector2 apart = f.Position - _fish[j].Position;
                    float d2 = apart.LengthSquared();
                    if (d2 < SpacingPx * SpacingPx && d2 > 0.01f)
                        f.Velocity += apart / (float)Math.Sqrt(d2) * 0.1f;
                }

                float max = s.Panic > 0 ? PanicSpeed * 1.4f : Math.Max(s.Cruise * 2.5f, 2.5f);
                if (f.Velocity.LengthSquared() > max * max)
                    f.Velocity = Vector2.Normalize(f.Velocity) * max;

                // Не заходит в грунт и не выпрыгивает из воды: упёрлась — скользит вдоль стенки.
                // Загнали в угол или долго тычется в грунт — уходит и растворяется
                Vector2 next = f.Position + f.Velocity;
                if (!IsOpenWater(next))
                {
                    Vector2 alongX = f.Position + new Vector2(f.Velocity.X, 0f);
                    Vector2 alongY = f.Position + new Vector2(0f, f.Velocity.Y);
                    if (Math.Abs(f.Velocity.X) > 0.05f && IsOpenWater(alongX))
                    {
                        next = alongX;
                        f.Velocity.Y *= -0.3f;
                    }
                    else if (Math.Abs(f.Velocity.Y) > 0.05f && IsOpenWater(alongY))
                    {
                        next = alongY;
                        f.Velocity.X *= -0.3f;
                    }
                    else
                    {
                        next = f.Position;
                        f.Velocity *= -0.3f;
                    }
                    f.Blocked += 2;
                }
                else if (f.Blocked > 0)
                {
                    f.Blocked--;
                }
                f.Position = next;

                if (f.Blocked > BlockedVanishTicks || (chased && f.Blocked > 0))
                {
                    StartVanish(ref f);
                    continue;
                }

                // Поворот с запасом, чтобы не дрожал на месте; разворот — блик боком
                if (f.Velocity.X < -0.2f && !f.FacingLeft || f.Velocity.X > 0.2f && f.FacingLeft)
                {
                    f.FacingLeft = !f.FacingLeft;
                    f.Glint = 1f;
                }
                f.Glint *= 0.86f;

                if (TideAtmosphere.IsActive)
                    Sparkle(ref f);
            }
        }

        // Рыба уходит: рывок туда, где вода открыта (лучше — прочь от пловца), пара пузырьков
        private static void StartVanish(ref Fish f)
        {
            f.Vanishing = true;
            f.Fade = Math.Min(f.Fade, 1f);

            Vector2 best = -f.Velocity;
            float bestScore = float.MinValue;
            Vector2 player = Main.LocalPlayer.Center;
            for (int k = 0; k < 8; k++)
            {
                Vector2 dir = (k * MathHelper.PiOver4).ToRotationVector2();
                if (!IsOpenWater(f.Position + dir * 12f))
                    continue;
                float score = Vector2.Dot(dir, Vector2.Normalize(f.Position - player + new Vector2(0.01f)));
                if (score > bestScore)
                {
                    bestScore = score;
                    best = dir;
                }
            }
            f.Velocity = Vector2.Normalize(best + new Vector2(0.001f)) * VanishDartSpeed;
            f.FacingLeft = f.Velocity.X < 0f;

            if (Main.rand.NextBool(2))
                SoAParticles.SpawnBubble(f.Position, new Vector2(Main.rand.NextFloat(-0.2f, 0.2f), -0.6f),
                    Main.rand.NextFloat(2f, 4f), new Color(170, 215, 255), 60);
        }

        // В светящейся воде рыбы стаи сыплют искрами, как всё, что в ней плывёт
        private static void Sparkle(ref Fish f)
        {
            float glow = TideAmbience.BioGlowAt(f.Position);
            if (glow <= 0f || Main.rand.NextFloat() > SparklePerFish * glow * (1f + f.Velocity.Length()))
                return;
            TideAmbience.Sparkle(f.Position - f.Velocity * 2f, f.Velocity * 0.1f, glow * 0.6f);
        }

        private static void UpdateJumpers()
        {
            for (int i = _jumperCount - 1; i >= 0; i--)
            {
                ref Jumper j = ref _jumpers[i];
                j.Phase += 0.35f;

                if (!j.Splashed)
                {
                    j.Velocity.Y += JumpGravity;
                    j.Position += j.Velocity;
                    if (j.Velocity.Y > 0f && j.Position.Y >= j.SurfaceY)
                    {
                        j.Splashed = true;
                        Splash(j.Position.X, j.SurfaceY, j.Swamp, entering: true);
                    }
                }
                else
                {
                    j.Velocity *= 0.85f;
                    j.Position += j.Velocity;
                    if (++j.Dive > 12)
                    {
                        _jumpers[i] = _jumpers[--_jumperCount];
                        continue;
                    }
                }
            }
        }

        #endregion

        #region Спавн

        private static void TrySpawnSchool(Rectangle view)
        {
            float wanted = SchoolTarget(TideAtmosphere.DepthLevel) * TideAtmosphere.Presence;
            int alive = SchoolsAlive;
            if (alive >= MaxSchools || alive >= wanted + Main.rand.NextFloat())
                return;

            for (int attempt = 0; attempt < 8; attempt++)
            {
                // Стаи ходят вдоль воды — приходят слева или справа
                bool fromLeft = Main.rand.NextBool();
                float x = fromLeft ? view.Left - SpawnMarginPx : view.Right + SpawnMarginPx;
                float y = Main.rand.NextFloat(view.Top + 40f, view.Bottom - 40f);
                Vector2 at = new(x, y);

                if (at.Y < (NobodysShoreWorldData.WaterTopY + SurfaceKeepTiles + 1f) * 16f)
                    continue;
                Point tile = at.ToTileCoordinates();
                float depth = NobodysShoreWorldData.DepthLevelAt(tile.X, tile.Y);
                if (depth < 0f || !NobodysShoreWorldData.InsideFootprint(tile.X, tile.Y))
                    continue;

                Species species = depth < 1f ? Species.Sardine : Species.Fry;
                if (!InSchoolRange(species, at) || !RoomFor(at, 3))
                    continue;

                AddSchool(species, at, fromLeft ? Main.rand.NextFloat(-0.25f, 0.25f) : MathHelper.Pi + Main.rand.NextFloat(-0.25f, 0.25f), depth);
                return;
            }
        }

        // Сколько стай держать в кадре на этой глубине
        private static float SchoolTarget(float depth)
        {
            if (depth < 1f) return 2.6f;     // порт — светло, рыбы много
            if (depth < 2f) return 1.6f;     // Чёрный лес
            if (depth < 3f) return 0.6f;     // Город — редко
            return 0f;                        // Разлом и Бездна — никого
        }

        private static bool InSchoolRange(Species species, Vector2 at)
        {
            Point tile = at.ToTileCoordinates();
            float depth = NobodysShoreWorldData.DepthLevelAt(tile.X, tile.Y);
            if (depth < 0f)
                return false;
            return species == Species.Sardine ? depth < 1.15f : depth > 0.85f && depth < 3f;
        }

        private static void AddSchool(Species species, Vector2 center, float heading, float depth)
        {
            int index = Array.FindIndex(_schools, s => !s.Alive);
            if (index < 0)
                return;

            int count = species == Species.Sardine ? Main.rand.Next(14, 27)
                : depth < 2f ? Main.rand.Next(8, 15) : Main.rand.Next(5, 10);
            count = Math.Min(count, MaxFish - _fishCount);
            if (count < 3)
                return;

            float radius = 17f * (float)Math.Sqrt(count) + 10f;
            _schools[index] = new School
            {
                Alive = true,
                Species = species,
                Center = center,
                Heading = heading,
                WantHeading = heading,
                Cruise = species == Species.Sardine ? Main.rand.NextFloat(0.9f, 1.3f) : Main.rand.NextFloat(0.55f, 0.8f),
                Radius = radius,
                WanderTimer = Main.rand.Next(200, 400),
            };

            for (int i = 0; i < count; i++)
            {
                // Строй — вытянутый эллипс, плотнее к середине
                Vector2 slot = Main.rand.NextVector2Circular(radius, radius * 0.5f) * (float)Math.Sqrt(Main.rand.NextFloat(0.2f, 1f));
                _fish[_fishCount++] = new Fish
                {
                    Position = center + slot,
                    Velocity = heading.ToRotationVector2(),
                    Slot = slot,
                    Phase = Main.rand.NextFloat(MathHelper.TwoPi),
                    Tail = Main.rand.NextFloat(2f),
                    School = index,
                    FacingLeft = Math.Cos(heading) < 0,
                };
            }
        }

        private static bool RoomFor(Vector2 at, int tiles)
        {
            for (int dx = -tiles; dx <= tiles; dx++)
                for (int dy = -tiles / 2; dy <= tiles / 2; dy++)
                    if (!IsOpenWater(at + new Vector2(dx, dy) * 16f))
                        return false;
            return true;
        }

        // Дуга прыжка целиком в воздухе, и приводняется рыба тоже в открытую воду — иначе
        // она пролетела бы сквозь сваю, пирс или берег (рисуется поверх блоков)
        private static bool PlanJump(Species species, float x, float surface, bool swamp)
        {
            float dir = Main.rand.NextBool() ? 1f : -1f;
            var velocity = new Vector2(dir * Main.rand.NextFloat(1.4f, 2.4f), -5.2f * Main.rand.NextFloat(0.75f, 1.1f));

            Vector2 position = new(x, surface);
            Vector2 v = velocity;
            for (int tick = 0; tick < 120; tick++)
            {
                v.Y += JumpGravity;
                position += v;
                if (v.Y > 0f && position.Y >= surface)
                    break;
                // Тело рыбы ~ полтайла: проверяем нос и хвост
                if (Solid(position + new Vector2(6f * dir, 0f)) || Solid(position - new Vector2(6f * dir, 0f)))
                    return false;
            }

            bool landsInWater = swamp
                ? SwampAmbience.WaterSurfaceAt(position.X, out float landing) && Math.Abs(landing - surface) < 12f
                : TideSurfaceAt(position.X, out landing) && Math.Abs(landing - surface) < 12f;
            if (!landsInWater)
                return false;

            _jumpers[_jumperCount++] = new Jumper
            {
                Species = species,
                Position = new Vector2(x, surface),
                Velocity = velocity,
                SurfaceY = surface,
                Swamp = swamp,
            };
            Splash(x, surface, swamp, entering: false);
            return true;
        }

        private static bool Solid(Vector2 worldPosition)
        {
            Tile tile = Framing.GetTileSafely(worldPosition.ToTileCoordinates());
            return tile.HasTile && !tile.IsActuated && (Main.tileSolid[tile.TileType] || TileID.Sets.IsBeam[tile.TileType]);
        }

        // Брызги и звук на зеркале; на болоте ещё и волна по воде
        private static void Splash(float x, float surface, bool swamp, bool entering)
        {
            int dust = swamp ? ModContent.DustType<SwampSplash>() : DustID.Water;
            int count = entering ? 9 : 6;
            for (int i = 0; i < count; i++)
            {
                Dust d = Dust.NewDustDirect(new Vector2(x - 8f, surface - 4f), 16, 4, dust);
                d.velocity = new Vector2(Main.rand.NextFloat(-1.6f, 1.6f), Main.rand.NextFloat(-3.2f, -1f));
                d.scale = Main.rand.NextFloat(0.9f, 1.3f);
            }

            if (swamp)
                SwampWaterSurface.Poke(x, entering ? 3.5f : 2f, 2);

            SoundStyle sound = SoundID.SplashWeak with
            {
                Volume = entering ? 0.55f : 0.3f, Pitch = entering ? -0.1f : 0.25f, PitchVariance = 0.2f,
                Type = SoundType.Ambient, MaxInstances = 4,
            };
            SoundEngine.PlaySound(sound, new Vector2(x, surface));
        }

        #endregion

        private static bool IsSolid(Tile tile)
            => tile.HasTile && !tile.IsActuated && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType];

        private static bool IsOpenWater(Vector2 worldPosition)
            => SoACombat.IsInWater(worldPosition) && !IsSolid(Framing.GetTileSafely(worldPosition.ToTileCoordinates()));

        internal static Rectangle VisibleWorldRect()
        {
            Vector2 zoom = Main.GameViewMatrix.Zoom;
            Vector2 size = new(Main.screenWidth / zoom.X, Main.screenHeight / zoom.Y);
            Vector2 topLeft = Main.screenPosition + new Vector2(Main.screenWidth, Main.screenHeight) / 2f - size / 2f;
            return new Rectangle((int)topLeft.X, (int)topLeft.Y, (int)size.X, (int)size.Y);
        }

        #region Отрисовка

        private static void DrawAfterDust(On_Main.orig_DrawDust orig, Main self)
        {
            orig(self);
            if ((_fishCount == 0 && _jumperCount == 0) || _sheet == null || !_sheet.IsLoaded)
                return;

            SpriteBatch sb = Main.spriteBatch;
            Texture2D sheet = _sheet.Value;

            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, Main.Rasterizer, null,
                Main.GameViewMatrix.TransformationMatrix);
            for (int i = 0; i < _fishCount; i++)
                DrawFish(sb, sheet, in _fish[i]);
            for (int i = 0; i < _jumperCount; i++)
                DrawJumper(sb, sheet, in _jumpers[i]);
            sb.End();

            // Светящаяся точка у мальков
            bool anyFry = false;
            for (int i = 0; i < _fishCount && !anyFry; i++)
                anyFry = _schools[_fish[i].School].Species == Species.Fry;
            if (!anyFry)
                return;

            Texture2D glow = SoAVfx.SoftGlow;
            Vector2 origin = glow.Size() / 2f;
            sb.Begin(SpriteSortMode.Deferred, SoAVfx.GlowBlend, Main.DefaultSamplerState,
                DepthStencilState.None, Main.Rasterizer, null,
                Main.GameViewMatrix.TransformationMatrix);
            for (int i = 0; i < _fishCount; i++)
            {
                ref Fish f = ref _fish[i];
                if (_schools[f.School].Species != Species.Fry)
                    continue;
                float pulse = 0.7f + 0.3f * (float)Math.Sin(f.Phase * 4f + f.Slot.X);
                Vector2 lure = f.Position + new Vector2(f.FacingLeft ? -6f : 6f, -3f) - Main.screenPosition;
                Color c = FryLure * (f.Fade * pulse);
                sb.Draw(glow, lure, null, c * 0.45f, 0f, origin, 18f / glow.Width, SpriteEffects.None, 0f);
                sb.Draw(glow, lure, null, Color.Lerp(c, Color.White * f.Fade, 0.4f), 0f, origin, 6f / glow.Width, SpriteEffects.None, 0f);
            }
            sb.End();
        }

        private static void DrawFish(SpriteBatch sb, Texture2D sheet, in Fish f)
        {
            Species species = _schools[f.School].Species;
            Vector3 light = Vector3.Max(Lighting.GetColor(f.Position.ToTileCoordinates()).ToVector3(), WaterLight(f.Position));
            Color color = new Color(light) * f.Fade;
            // Блик: на свету сардина на развороте вспыхивает боком
            if (species == Species.Sardine && f.Glint > 0.05f)
                color = Color.Lerp(color, Color.White * f.Fade, f.Glint * Math.Min(light.Length(), 1f) * 0.8f);

            int frame = (int)f.Tail & 1;
            float tilt = MathHelper.Clamp((float)Math.Atan2(f.Velocity.Y, Math.Abs(f.Velocity.X) + 0.01f), -0.6f, 0.6f);
            DrawCell(sb, sheet, species, frame, f.Position, f.FacingLeft ? -tilt : tilt, f.FacingLeft, color);
        }

        internal static Vector3 WaterLight(Vector2 position)
        {
            Point tile = position.ToTileCoordinates();
            float depth = NobodysShoreWorldData.DepthLevelAt(tile.X, tile.Y);
            if (depth < 0f)
                return Vector3.Zero;
            float shallow = 1f - MathHelper.SmoothStep(0f, 1f, Math.Min(depth / WaterLightDepth, 1f));
            float day = Main.dayTime ? 1f : WaterLightNight;
            return WaterLightFloor + WaterLightTop * (shallow * day);
        }

        private static void DrawJumper(SpriteBatch sb, Texture2D sheet, in Jumper j)
        {
            Vector3 light = Lighting.GetColor(j.Position.ToTileCoordinates()).ToVector3();
            float fade = j.Splashed ? 1f - j.Dive / 12f : 1f;
            Color color = new Color(light) * fade;
            bool left = j.Velocity.X < 0f;
            float angle = (float)Math.Atan2(j.Velocity.Y, Math.Abs(j.Velocity.X));
            int frame = (int)j.Phase & 1;
            DrawCell(sb, sheet, j.Species, frame, j.Position, left ? -angle : angle, left, color);
        }

        private static void DrawCell(SpriteBatch sb, Texture2D sheet, Species species, int frame, Vector2 world, float rotation, bool flip, Color color)
        {
            var source = new Rectangle(frame * CellW, (int)species * CellH, CellW, CellH);
            Vector2 screen = world - Main.screenPosition;
            // Без поворота — на сетке 2 px, как всё остальное
            if (Math.Abs(rotation) < 0.12f)
            {
                screen = new Vector2(MathF.Round(screen.X / 2f) * 2f, MathF.Round(screen.Y / 2f) * 2f);
                rotation = 0f;
            }
            sb.Draw(sheet, screen, source, color, rotation, new Vector2(CellW / 2f, CellH / 2f), 1f,
                flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0f);
        }

        #endregion
    }
}
