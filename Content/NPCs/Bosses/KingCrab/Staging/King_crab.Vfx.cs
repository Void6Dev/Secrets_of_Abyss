using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Config;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Dusts;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Визуальный слой Короля-краба: свечение/аура, афтеримиджи на рывке-прыжке, кольца ударов.
    // Чистая косметика — считается локально на клиентах из синхронизированных позиции/стадии,
    // по сети ничего не шлём. Вызывается из PreDraw (King_crab.Legs.cs).
    public partial class King_crab
    {
        private const int MaxRings = 6;            // одновременных колец удара
        private const int MaxBursts = 4;           // одновременных пылевых всплесков
        private const int MaxFlashes = 6;
        private const int CrackTilesPerCount = 4;  // сколько блоков пробует треснуть за единицу count
        private const int CrackLifeTicks = 260;
        private const float CrackProbeDepth = 64f; // как глубоко под точкой удара искать грунт
        private const int SandyFeetTicks = 60;     // сколько с лап сыплется песок после подкопа
        private const int WetTicks = 180;          // сколько с панциря капает вода
        private const int ShellGrainLife = 200;    // сколько песчинки держатся на панцире

        private readonly List<BurrowBurst> _bursts = new();

        private struct BurrowBurst
        {
            public Vector2 Base;   // точка на поверхности грунта (низ квада)
            public float Age;
            public float Duration;
            public float Width;    // размеры квада в px
            public float Height;
            public Vector3 Color;  // цвет грунта в точке всплеска
        }

        // Быстрые стадии, на которых тянем шлейф: рывок, прыжок в воздухе, вылет из-под земли
        private bool IsFastState()
        {
            // Под землёй шлейфа быть не может. Проверка обязательна первой: подземный ход идёт
            // на 13 px/тик, и нижнее условие по скорости само его подхватывало
            if (BurrowBuried)
                return false;
            if (State == CrabState.CrownTaken || TideDeath)
                return false; // несёт волна: своего следа у него нет
            if (State == CrabState.ClawSweep && SubState != 0f)
                return true;
            if (State == CrabState.JumpCrush && SubState >= 1f || PounceAirborne)
                return true;
            if (State == CrabState.Burrow && SubState >= 2f)
                return true;
            if (State == CrabState.SandVolley && SubState >= SandSubErupt)
                return true;
            if (State == CrabState.RoyalAscent && SubState == AscentSubFall) // на взлёте под тушей уже бьёт струя
                return true;
            if (State == CrabState.CourtDuel && SubState >= 2f)
                return true;
            if (State == CrabState.Intro && SubState == IntroSubErupt)
                return true;
            return Math.Abs(NPC.velocity.X) > 9f;
        }

        // --- Кольца ударов (публичный триггер зовётся из AI на импактах) ---

        // Кольцо удара. Раньше — мягкий круг SoADev:CrabRing с центром на грунте: половина уходила под
        // землю, а верхняя терялась на небе. Теперь чёткая дуга ударного набора (SoAImpactFx):
        // у грунта — полукольцо над поверхностью. blend: ближе к 0 — вода (пена и бирюза),
        // к 1 — сухой удар (светлая пыль и жар)
        private void TriggerImpactRing(Vector2 pos, float maxSize, float duration, float blend = 0f)
        {
            if (Main.dedServ)
                return;
            float ground = FindGroundY(pos.X, pos.Y - 20f, 44f, true);
            bool onGround = !float.IsNaN(ground);
            if (onGround)
                pos.Y = ground;
            bool wet = blend < 0.3f && (!onGround || WaterAt(pos - new Vector2(0f, 8f)));
            Color core = wet ? FoamCore : ChitinCore;
            Color rim = wet ? FoamRim : blend > 0.75f ? RoyalRim : HotCore;
            SoAImpactFx.Shock(pos, maxSize * (onGround ? 1.5f : 1.1f), core, rim, (int)(duration * 0.8f), half: onGround);
        }

        // --- Пылевые всплески закапывания/выныривания (шейдер SoADev:BurrowBurst) ---

        // basePos — точка на поверхности грунта; цвет пыли берём из тайла под ней
        private void TriggerBurrowBurst(Vector2 basePos, float widthPx, float heightPx, float duration)
        {
            if (Main.dedServ)
                return;
            if (_bursts.Count >= MaxBursts)
                _bursts.RemoveAt(0);
            _bursts.Add(new BurrowBurst
            {
                Base = basePos,
                Age = 0f,
                Duration = duration,
                Width = widthPx,
                Height = heightPx,
                Color = GetGroundTint(basePos)
            });
        }

        // Тайл грунта под точкой — общий источник и для цвета пыли, и для типа частиц
        private static ushort GroundTileType(Vector2 worldPos)
        {
            int tx = (int)(worldPos.X / 16f);
            int ty = (int)(worldPos.Y / 16f) + 1; // на тайл ниже поверхности — сам грунт
            Tile tile = Framing.GetTileSafely(tx, ty);
            if (!tile.HasTile)
                tile = Framing.GetTileSafely(tx, ty + 1);
            return tile.TileType;
        }

        // Тип пылинки по грунту: песок шага должен быть песком, а снег — снегом
        internal static int GroundDustType(Vector2 worldPos) => GroundTileType(worldPos) switch
        {
            // Грунт Ничьего берега — король всегда дерётся на нём (алтарь требует биом)
            var t when t == ModContent.TileType<Tidesand_tile>() => ModContent.DustType<TidesandGrain>(),
            var t when ZoneStones.Contains(t) => DustID.Stone,
            TileID.Pearlsand => DustID.Pearlsand,
            // Порченый и багровый песок отдельной пылинки не имеют — берём песок,
            // а цвет ему выставит GetGroundTint
            TileID.SnowBlock or TileID.IceBlock => DustID.Snow,
            TileID.Stone or TileID.Sandstone => DustID.Stone,
            TileID.Dirt or TileID.Grass or TileID.Mud or TileID.JungleGrass => DustID.Dirt,
            _ => DustID.Sand,
        };

        // Цвет пыли по типу грунта в точке: песок/снег/земля/камень и т.д.
        internal static Vector3 GetGroundTint(Vector2 worldPos)
        {
            ushort type = GroundTileType(worldPos);
            if (type == ModContent.TileType<Tidesand_tile>())
                return new Vector3(0.26f, 0.29f, 0.74f);  // синий Tidesand (основной цвет текстуры)
            if (ZoneStones.Contains(type))
                return new Vector3(0.36f, 0.40f, 0.42f);
            switch (type)
            {
                case TileID.Sand:
                case TileID.HardenedSand:
                case TileID.Sandstone:
                    return new Vector3(0.82f, 0.72f, 0.45f);
                case TileID.Pearlsand:
                    return new Vector3(0.85f, 0.80f, 0.75f);
                case TileID.Ebonsand:
                    return new Vector3(0.45f, 0.40f, 0.50f);
                case TileID.Crimsand:
                    return new Vector3(0.60f, 0.35f, 0.28f);
                case TileID.SnowBlock:
                case TileID.IceBlock:
                    return new Vector3(0.85f, 0.92f, 1.0f);
                case TileID.Dirt:
                case TileID.Grass:
                case TileID.Mud:
                case TileID.JungleGrass:
                    return new Vector3(0.55f, 0.42f, 0.30f);
                case TileID.Stone:
                    return new Vector3(0.55f, 0.55f, 0.58f);
                default:
                    return new Vector3(0.65f, 0.58f, 0.45f); // нейтральный пыльный
            }
        }

        private void UpdateBursts()
        {
            for (int i = _bursts.Count - 1; i >= 0; i--)
            {
                BurrowBurst b = _bursts[i];
                b.Age += 1f;
                if (b.Age >= b.Duration)
                {
                    _bursts.RemoveAt(i);
                    continue;
                }
                _bursts[i] = b;
            }
        }

        // Рисовать внутри BeginAlphaImmediate/EndAdditive: пыль непрозрачная, не светится
        private void DrawBursts(SpriteBatch sb)
        {
            foreach (BurrowBurst b in _bursts)
                SoAVfx.DrawBurrowBurst(b.Base, b.Width, b.Height, b.Age / b.Duration, b.Color);
        }

        // Вертикальный водяной столб — драматический акцент на смене фаз/финале
        private void SpawnWaterColumn(int count)
        {
            if (Main.dedServ)
                return;
            for (int i = 0; i < count; i++)
            {
                Vector2 p = NPC.Bottom + new Vector2(Main.rand.NextFloat(-45f, 45f), 0f);
                // Искры только в фазе 2: в спокойной воде красным брызгать неоткуда
                Dust d = Dust.NewDustPerfect(p, _phase2Aura > 0.5f && Main.rand.NextBool(3) ? DustID.RedTorch : DustID.Water,
                    new Vector2(Main.rand.NextFloatDirection() * 1.5f, -Main.rand.NextFloat(6f, 14f)));
                d.noGravity = Main.rand.NextBool();
                d.scale = Main.rand.NextFloat(1.2f, 2.2f);
            }
        }

        // Кик-ап песка из-под краба — общий эмиттер для всех наземных ударов/закапываний
        private void SpawnSandBurst(Vector2 rectPos, int width, int height, int count,
            float spread, float upMin, float upMax, float scaleMin = 1.2f, float scaleMax = 2f,
            int dustType = -1)
        {
            if (Main.netMode == NetmodeID.Server)
                return;
            // По умолчанию — пыль грунта под всплеском: на синем Tidesand жёлтый песок чужой
            if (dustType < 0)
                dustType = GroundDustType(rectPos + new Vector2(width * 0.5f, height));
            for (int i = 0; i < count; i++)
            {
                Dust d = Dust.NewDustDirect(rectPos, width, height, dustType);
                d.velocity = new Vector2(Main.rand.NextFloatDirection() * spread, -Main.rand.NextFloat(upMin, upMax));
                d.scale = Main.rand.NextFloat(scaleMin, scaleMax);
            }
        }

        // --- След туши (рывок, прыжок, вылет) ---

        // Туша тащит за собой воду или песок: струи по пройденному пути, шириной все вместе с панцирь.
        // Копии силуэта на рывке слипались в бледное облако, сплошная лента за прыжком стояла айсбергом
        private const int WakePoints = 30;
        private const float WakeHalfX = 96f;      // полуширина ленты, когда туша летит вверх или вниз
        private const float WakeHalfY = 66f;      // и когда несётся вбок
        private const float WakeTaper = 0.35f;    // насколько лента сужается к хвосту
        private const float WakeBareX = 120f;     // столько ленты закрыто тушей на рывке вбок
        private const float WakeBareY = 50f;      // и на вертикальном полёте
        private const float WakeMinStep = 5f;
        private const int WakeFadeTicks = 11;
        private const float WakeFall = 7f;        // px/тик к концу: так опадает след, когда туша остановилась

        private readonly Vector2[] _wake = new Vector2[WakePoints];
        private int _wakeCount;
        private float _wakeFade;
        private float _wakeSeed;
        private SoASurge.Ramp _wakeRamp;

        private void RecordWake()
        {
            // Скрылся под грунтом — следа нет сразу: он рисовался бы сквозь землю
            if (BurrowBuried)
            {
                _wakeCount = 0;
                return;
            }

            Vector2 center = AnimatedBodyCenter();
            bool moved = _wakeCount == 0 || Vector2.DistanceSquared(center, _wake[0]) > WakeMinStep * WakeMinStep;
            if (IsFastState() && moved)
            {
                if (_wakeCount == 0 || _wakeFade > 0.5f || Vector2.DistanceSquared(center, _wake[0]) > 200f * 200f)
                {
                    _wakeCount = 0; // новый рывок — новый след
                    _wakeSeed = Main.rand.NextFloat(10f);
                    _wakeRamp = WakeRamp();
                }
                _wakeFade = 0f;
                _wakeCount = Math.Min(_wakeCount + 1, WakePoints);
                for (int i = _wakeCount - 1; i > 0; i--)
                    _wake[i] = _wake[i - 1];
                _wake[0] = center;
            }
            else if (_wakeCount > 0)
            {
                _wakeFade += 1f / WakeFadeTicks;
                for (int i = 0; i < _wakeCount; i++) // туша встала — вода больше не тянется за ней и падает
                    _wake[i].Y += WakeFall * _wakeFade;
                if (_wakeFade >= 1f)
                    _wakeCount = 0;
            }
        }

        // Из-под земли король вылетает в песке, в ярости след раскалён, иначе — вода
        private SoASurge.Ramp WakeRamp()
        {
            if (InOceanRage)
                return SoASurge.Ramp.From(RageCore, RageRim);
            if (InWaterDash || InWaterBreach)
                return SoASurge.Ramp.Tide;
            if ((State == CrabState.Burrow || State == CrabState.CourtDuel || State == CrabState.SandVolley) && SubState >= 2f
                || State == CrabState.Intro && SubState == IntroSubErupt)
                return SoASurge.Ramp.From(DustTone(NPC.Bottom), DustShade(NPC.Bottom), ground: true);
            return SoASurge.Ramp.Tide;
        }

        private void DrawWake()
        {
            if (_wakeCount < 3 || BurrowBuried)
                return;
            Span<Vector2> top = stackalloc Vector2[WakePoints];
            Span<Vector2> bottom = stackalloc Vector2[WakePoints];
            for (int i = 0; i < _wakeCount; i++)
            {
                Vector2 along = _wake[Math.Max(i - 1, 0)] - _wake[Math.Min(i + 1, _wakeCount - 1)];
                Vector2 normal = new Vector2(-along.Y, along.X).SafeNormalize(Vector2.UnitY);
                // Ведущий край (пена) — верхний: свет сверху. На вертикальном полёте — передний
                if (Math.Abs(normal.Y) > 0.25f ? normal.Y > 0f : normal.X * VisualDir < 0f)
                    normal = -normal;
                float half = Math.Abs(normal.X) * WakeHalfX + Math.Abs(normal.Y) * WakeHalfY;
                half *= NPC.scale * (1f - WakeTaper * i / (WakePoints - 1f));
                top[i] = _wake[i] + normal * half;
                bottom[i] = _wake[i] - normal * half;
            }
            Vector3 light = Vector3.Max(Lighting.GetColor(NPC.Center.ToTileCoordinates()).ToVector3(), new Vector3(0.75f));
            Vector2 heading = (_wake[0] - _wake[_wakeCount - 1]).SafeNormalize(Vector2.UnitX);
            float bare = Math.Abs(heading.X) * WakeBareX + Math.Abs(heading.Y) * WakeBareY;
            SoASurge.DrawRibbon(top[.._wakeCount], bottom[.._wakeCount], _wakeRamp, light, _wakeSeed, _wakeFade, 0.8f, bare, strands: true);
        }

        // --- Ауры ---

        // Приливная аура через шейдер SoADev:CrabAura (рисовать в отдельном аддитив-батче)
        private void DrawWaterAura(SpriteBatch sb)
        {
            // Под толщей грунта ауры нет: она светила сквозь землю и выдавала подземный ход
            if (BurrowBuried || BodyInsideGround || State == CrabState.CrownTaken || TideDeath) // море от него отвернулось
                return;
            Vector2 c = NPC.Center - new Vector2(0f, BodyLift * 0.4f);
            float breathe = 0.85f + 0.15f * (float)Math.Sin(Main.GameUpdateCount * 0.06f);
            float opacity = (Phase2 ? 0.5f : 0.32f) * breathe * DeathPartOpacity(); // гаснет вместе с тушей
            SoAVfx.DrawGlow(sb, c, NPC.width * 1.15f, opacity);
        }

        // Плоские цветные ауры: ярость фазы 2 и красный пульс «треснувшего панциря»
        // (без шейдера — рисовать в отдельном аддитив-батче, не смешивая с DrawWaterAura)
        private void DrawTintAuras(SpriteBatch sb)
        {
            float alive = DeathPartOpacity();
            if (BurrowBuried || BodyInsideGround || alive <= 0f)
                return;
            Vector2 c = NPC.Center - new Vector2(0f, BodyLift * 0.4f);
            float breathe = 0.85f + 0.15f * (float)Math.Sin(Main.GameUpdateCount * 0.06f);
            float baseSize = NPC.width * 1.15f;

            // Разгорается 40 тиков (_phase2Aura), а не включается скачком по HP
            if (_phase2Aura > 0.01f)
            {
                Color rage = new Color(255, 90, 40) * ((Desperate ? 0.5f : 0.28f) * breathe * _phase2Aura * alive);
                rage.A = 0;
                SoAVfx.DrawTintedGlow(sb, c, new Vector2(baseSize * 0.9f), rage);
            }

            if (_vulnerableTimer > 0)
            {
                float pulse = 0.55f + 0.45f * (float)Math.Sin(Main.GameUpdateCount * 0.3f);
                float fade = _vulnerableTimer / (float)ShellCrackTicks;
                Color crack = new Color(255, 70, 30) * (pulse * (0.4f + 0.6f * fade) * alive);
                crack.A = 0;
                SoAVfx.DrawTintedGlow(sb, c, new Vector2(baseSize * 1.1f * (0.9f + 0.2f * pulse)), crack);

                // Контурное свечение по силуэту панциря: блоб один читается «подсветкой пола»,
                // а трещина в панцире должна обводить сам панцирь
                float sx = 1f + _bodySquash * BodySquashAmount;
                float sy = 1f - _bodySquash * BodySquashAmount;
                Color outline = new Color(255, 60, 30) * (0.3f * fade * pulse * alive);
                outline.A = 0;
                DrawBodySprite(AnimatedBodyCenter(), AnimatedBodyRotation(),
                    new Vector2(NPC.scale * sx, NPC.scale * sy) * 1.05f, outline, Main.screenPosition, DeathWipe());
            }
        }

        // ==================================================================================
        //  ОТЛОЖЕННЫЕ ЭФФЕКТЫ
        // ==================================================================================

        // Второе кольцо через 3 тика, второй слой звука, оседающая пыль, рыцари вразнобой —
        // всем этим нужна задержка. Один общий планировщик вместо россыпи таймеров.
        private readonly List<(int Delay, Action Act)> _delayedFx = new();

        private void ScheduleFx(int delay, Action act)
        {
            if (Main.dedServ)
                return;
            _delayedFx.Add((Math.Max(1, delay), act));
        }

        private void UpdateDelayedFx()
        {
            for (int i = _delayedFx.Count - 1; i >= 0; i--)
            {
                (int delay, Action act) = _delayedFx[i];
                if (--delay > 0)
                {
                    _delayedFx[i] = (delay, act);
                    continue;
                }
                _delayedFx.RemoveAt(i);
                act();
            }
        }

        // ==================================================================================
        //  ВСПЫШКИ И ТРЕЩИНЫ
        // ==================================================================================

        private struct Flash
        {
            public Vector2 Pos;
            public float Size;
            public Color Color;
            public int Life;
            public int Max;
        }

        private readonly List<Flash> _flashes = new();

        // «Искра от столкновения»: белая вспышка на 2–3 кадра в точке любого импакта
        private void SpawnFlash(Vector2 pos, float size, Color color, int life = 3)
        {
            if (Main.dedServ)
                return;
            if (_flashes.Count >= MaxFlashes)
                _flashes.RemoveAt(0);
            // Крупная вспышка заливает заметную часть экрана — слушается ползунка силы вспышек
            if (size >= 280f)
                color *= SoAClientConfig.FlashScale;
            _flashes.Add(new Flash { Pos = pos, Size = size, Color = color, Life = life, Max = life });
        }

        // Трескаться может только ТВЁРДЫЙ грунт прямо под точкой удара. Ни воздух, ни настил
        // платформы трещину держать не могут: в воздухе она висела бы сама по себе, а на
        // платформе — рисовалась поверх сквозной доски, под которой пустота.
        private bool CanCrackGround(float worldX, float fromY, out float groundY)
        {
            groundY = FindGroundY(worldX, fromY - 8f, CrackProbeDepth, false); // только сплошные блоки
            if (float.IsNaN(groundY))
                return false;

            // Первое, что попалось сверху, — платформа? Значит стоим на настиле, а не на грунте
            float floorY = FindGroundY(worldX, fromY - 8f, CrackProbeDepth, true);
            return float.IsNaN(floorY) || floorY >= groundY - 0.5f;
        }

        // Трещины после тяжёлых ударов — те же, что на блоке под киркой: только по настоящим
        // тайлам и строго по их сетке. Ближе к точке удара глубже, у краёв реже и мельче
        private void SpawnCracks(Vector2 center, int count, float spread, int heat = 0)
        {
            if (Main.dedServ)
                return;
            int radius = Math.Max(1, (int)(spread / 16f));
            int centerTile = (int)(center.X / 16f);
            for (int i = 0; i < count * CrackTilesPerCount; i++)
            {
                int tileX = centerTile + Main.rand.Next(-radius, radius + 1);
                if (!CanCrackGround(tileX * 16f + 8f, center.Y, out float groundY))
                    continue;

                float closeness = 1f - Math.Abs(tileX - centerTile) / (radius + 1f);
                int stage = Math.Clamp((int)(closeness * 3.6f) + Main.rand.Next(-1, 1), 0, 3);
                int tileY = (int)(groundY / 16f);
                int life = CrackLifeTicks + Main.rand.Next(60);
                // Жар — у точки удара: дальние трещины холодные
                int glow = closeness > 0.35f ? (int)(heat * closeness) : 0;
                SoAParticles.SpawnTileCrack(tileX, tileY, stage, life, glow);
                if (stage >= 2 && Main.rand.NextBool(2))
                    SoAParticles.SpawnTileCrack(tileX, tileY + 1, stage - 2, life, glow / 2);
            }
        }

        private void UpdateFlashes()
        {
            for (int i = _flashes.Count - 1; i >= 0; i--)
            {
                Flash f = _flashes[i];
                if (--f.Life <= 0)
                    _flashes.RemoveAt(i);
                else
                    _flashes[i] = f;
            }

        }

        // Аддитивно, поверх всего
        private void DrawFlashes(SpriteBatch sb)
        {
            foreach (Flash f in _flashes)
            {
                float t = f.Life / (float)f.Max;
                Color c = f.Color * t;
                c.A = 0;
                SoAVfx.DrawTintedGlow(sb, f.Pos, new Vector2(f.Size * (1.4f - 0.4f * t)), c);
            }
        }

        // ==================================================================================
        //  ТЕНИ И ТЕЛЕГРАФЫ НА ГРУНТЕ
        // ==================================================================================

        // ЗОНЫ УДАРА (SoADev:DangerZone). Раньше телеграфы были мягкими аддитивными пятнами:
        // на дневном небе и светлом песке аддитив почти не виден, и предупреждение терялось.
        // Теперь каждая опасная атака размечает ровно ту область, куда придёт удар, рамкой,
        // полосами и заливкой-таймером: зона залилась доверху — удар сейчас.
        // Рисовать внутри BeginAlphaImmediate/EndAdditive.
        private void DrawDangerZones(SpriteBatch sb)
        {
            if (InVictory)
                return; // бить больше некого: стадия атаки замерла, и её рамка висела бы до конца
            // Рамки — только у прыжка и рывков (решение пользователя 2026-11-22): остальные удары
            // читаются по телу короля, сигналам и частицам. Безопасная зона (брешь) — не удары
            DrawLandingZone(sb);
            DrawPounceZone(sb); // прыжок за короной: куда придёт клешня (King_crab.CrownSnatch.cs)
            DrawAscentZones(sb); // взлёт — тоже прыжок: полоса вверх и зона посадки (King_crab.Ascent.cs)
            DrawSweepZone(sb);
            DrawTideGapZone(sb);
        }

        private const float ZoneGroundProbe = 400f;

        // Приземление — самый опасный момент боя. Точку считаем баллистикой от текущей
        // скорости, а не «под крабом»; зона наполняется по мере снижения
        private void DrawLandingZone(SpriteBatch sb)
        {
            bool jumping = (State == CrabState.JumpCrush && SubState == 1f)
                        || (State == CrabState.OceanRage && SubState == RageSubFlank)
                        || (State == CrabState.Burrow && SubState >= BurrowSubErupt && NPC.velocity.Y > 0f)
                        || (State == CrabState.SandVolley && SubState >= SandSubErupt && NPC.velocity.Y > 0f)
                        || (InWaterBreach && NPC.velocity.Y > 0f);
            if (!jumping)
                return;

            // Падает обратно в море: зона на поверхности, а не на дне под ней
            if (InWaterBreach && WaterAt(new Vector2(NPC.Center.X, StateData + 8f)))
            {
                if (NPC.Center.Y > StateData)
                    return; // уже в воде
                float fall = 1f - MathHelper.Clamp((StateData - NPC.Bottom.Y) / 400f, 0f, 1f);
                SoAVfx.DrawDangerZone(sb, new Vector2(NPC.Center.X, StateData), new Vector2(NPC.width * 0.95f, 90f), 0.2f + 0.8f * fall);
                return;
            }

            // Время до земли при текущем ускорении: t = (-v + sqrt(v² + 2*g*h)) / g
            float ground = FindGroundY(NPC.Center.X, NPC.Bottom.Y, 1200f, true);
            if (float.IsNaN(ground))
                return;

            float h = ground - NPC.Bottom.Y;
            float v = NPC.velocity.Y;
            float disc = v * v + 2f * Gravity * Math.Max(0f, h);
            float ticks = disc <= 0f ? 0f : (-v + (float)Math.Sqrt(disc)) / Gravity;
            float landX = NPC.Center.X + NPC.velocity.X * ticks;

            float groundAtLand = FindGroundY(landX, NPC.Bottom.Y, 1400f, true);
            if (float.IsNaN(groundAtLand))
                groundAtLand = ground;

            float closeness = 1f - MathHelper.Clamp(h / 600f, 0f, 1f);
            SoAVfx.DrawDangerZone(sb, new Vector2(landX, groundAtLand), new Vector2(NPC.width * 0.95f, 90f),
                0.2f + 0.8f * closeness);
        }

        // Рывок: полоса, которую пройдёт клешня у грунта (ранит она, туша безвредна), высотой
        // с её хитбокс — видно, что её перепрыгивают. Таран ярости — вся полоса туши.
        // До фиксации зона полупрозрачная (король ещё доворачивается), после — сплошная
        private void DrawSweepZone(SpriteBatch sb)
        {
            if (State == CrabState.ClawSweep && SubState == 0f)
            {
                float far = SweepDashSpeed * ClawSweepDashTicks + SweepClawFar;
                DrawLaneZone(sb, SweepClawNear, far, SweepClawHeight, 1f - Timer / ClawSweepWindupTicks,
                    SweepCommitted ? 1f : 0.55f);
                return;
            }
            if (State == CrabState.OceanRage && SubState == RageSubCharge)
            {
                float reach = RageRamSpeed * RageRamTicks * 0.8f;
                DrawLaneZone(sb, 0f, reach + NPC.width * 0.5f, 130f, 1f - Timer / RageChargeWindupTicks);
            }
        }

        // Полоса по направлению взгляда: от near до far px от центра туши
        private void DrawLaneZone(SpriteBatch sb, float near, float far, float height, float progress, float opacity = 1f)
        {
            float ground = FindGroundY(NPC.Center.X, NPC.Bottom.Y - 20f, ZoneGroundProbe, true);
            if (float.IsNaN(ground))
                return;
            float centerX = NPC.Center.X + NPC.spriteDirection * (near + far) * 0.5f;
            SoAVfx.DrawDangerZone(sb, new Vector2(centerX, ground), new Vector2(far - near, height), progress, opacity);
        }

        // Брешь в приливной стене — единственный проход, размечен безопасной зоной заранее
        private void DrawTideGapZone(SpriteBatch sb)
        {
            if (State != CrabState.TideCall)
                return;

            float elapsed = TideTelegraphTicks - Timer;
            if (elapsed < 20f)
                return;

            float progress = MathHelper.Clamp((elapsed - 20f) / 20f, 0f, 1f);
            int gapWidth = TideGapWidth;
            // Валы стоят центрами на baseY - i * шаг: низ бреши — на полшага ниже центра нижнего пропущенного
            float gapBottom = NPC.Bottom.Y - (TideGapIndex() - 0.5f) * TideWallSpacing;
            int dir = Math.Sign(NPC.Center.X - Main.player[NPC.target].Center.X);
            if (dir == 0)
                dir = -NPC.spriteDirection;

            SoAVfx.DrawDangerZone(sb, new Vector2(NPC.Center.X - dir * TideWallStartDist * 0.5f, gapBottom),
                new Vector2(TideWallStartDist, TideWallSpacing * gapWidth), progress, 0.9f, safe: true);
        }

        // Внутренняя подсветка пинцера на изготовке захлопа: распахнутый пинцер — хороший
        // телеграф, но ему не хватало красного акцента между половинками
        private void DrawGripGlow(SpriteBatch sb)
        {
            if (InVictory)
                return; // замах замер вместе со стадией, и пинцер светился бы до конца
            bool windup = State == CrabState.CrushingGrip && SubState == 0f;
            bool grabbing = State == CrabState.OceanRage && SubState == RageSubGrab;
            if (!windup && !grabbing)
                return;

            float progress = windup ? MathHelper.Clamp(1f - Timer / GripWindupTicks, 0f, 1f) : 1f;
            Color c = new Color(255, 70, 40) * (progress * progress * 0.7f);
            c.A = 0;
            SoAVfx.DrawTintedGlow(sb, _clawWristWorld[0], new Vector2(70f * NPC.scale * (0.6f + 0.5f * progress)), c);
        }

        // Свет от короны на грунт: эллипс под боссом, пульсирующий В ТАКТ свечению самой
        // короны: рёв и смена фазы освещают арену, а не только голову.
        private void DrawCrownGroundLight(SpriteBatch sb)
        {
            if (BurrowBuried || _crownMode != CrownMode.Seated)
                return;

            float glow = AnimPose(LayerCrown).Aux;
            if (Desperate)
                glow += 0.25f;
            if (glow <= 0.05f)
                return;

            float ground = FindGroundY(NPC.Center.X, NPC.Bottom.Y - 20f, 300f, true);
            if (float.IsNaN(ground))
                return;

            Color c = new Color(255, 205, 110) * (MathHelper.Clamp(glow, 0f, 1f) * 0.45f);
            c.A = 0;
            SoAVfx.DrawTintedGlow(sb, new Vector2(NPC.Center.X, ground),
                new Vector2(NPC.width * 1.5f, 70f) * (0.8f + 0.2f * glow), c);
        }

        // Вспышка туши на попадание: короткая подсветка силуэта панциря. В окне ShellCrack —
        // ярче и теплее: видно, что сейчас бить выгодно. Рисовать внутри BeginAdditive/EndAdditive
        private const int HitFlashTicks = 4;
        private int _hitFlash;

        private void DrawHitFlash()
        {
            if (_hitFlash <= 0 || BurrowBuried || DeathWipe() > 0f)
                return;
            float k = _hitFlash / (float)HitFlashTicks;
            Color c = (_vulnerableTimer > 0 ? new Color(255, 190, 140) : new Color(255, 255, 255)) * (0.32f * k);
            c.A = 0;
            BodySpriteTransform(out Vector2 center, out float rotation, out Vector2 scale);
            _bodyOverlayPass = true;
            DrawShellAndJaw(center, rotation, scale, c, Main.screenPosition, 0f);
            _bodyOverlayPass = false;
        }

        // Блик на панцире: мокрый хитин обязан бликовать, а положение блика — зависеть
        // от угла тела, иначе он выглядит наклейкой
        private void DrawShellGlint(SpriteBatch sb)
        {
            if (BurrowBuried || DeathWipe() > 0f) // блеск на осыпающемся панцире висел бы в воздухе
                return;

            float rot = AnimatedBodyRotation();
            float slide = (float)Math.Sin(rot * 3f) * 30f;
            Vector2 pos = AnimatedFacingToWorld(new Vector2(slide, -46f) * NPC.scale);
            Color c = new Color(180, 225, 255) * (0.18f + 0.12f * _calmness);
            c.A = 0;
            SoAVfx.DrawTintedQuad(sb, pos, new Vector2(96f * NPC.scale, 12f * NPC.scale), rot, c);
        }

        // ==================================================================================
        //  «ЖИВОСТЬ»: ШАГИ, ПЕСОК НА ЛАПАХ, ВОДА, ПУЗЫРЬКИ
        // ==================================================================================

        private int _sandyFeet;   // тиков, пока с лап сыплется песок после выхода из земли
        private int _wetTimer;    // тиков, пока с панциря стекает вода
        private readonly List<(Vector2 Local, int Life)> _shellGrains = new();
        private Color _shellGrainColor; // цвет грунта, из которого он вылез

        // Постановка стопы: восемь ног, которые СЛЫШНО, — половина ощущения массы.
        // Раньше краб весом с дом ходил абсолютно бесшумно.
        private void OnFootPlanted(int legIndex, Vector2 foot, float speedT, int side, bool silent)
        {
            if (Main.dedServ)
                return;

            ApplyFootPlant(legIndex, side, foot, speedT);
            if (silent)
                return;

            Vector3 tint = GetGroundTint(foot);
            Color dustColor = new Color(tint.X, tint.Y, tint.Z);
            int type = GroundDustType(foot);

            int count = 2 + (int)(2f * speedT);
            for (int i = 0; i < count; i++)
            {
                Dust d = Dust.NewDustPerfect(foot + new Vector2(Main.rand.NextFloatDirection() * 6f, -2f), type,
                    new Vector2(Main.rand.NextFloatDirection() * 1.2f, -Main.rand.NextFloat(0.4f, 1.6f)));
                d.scale = Main.rand.NextFloat(0.9f, 1.5f);
                d.color = dustColor;
            }

            // Клубок пыли на быстром шаге: вес туши читается и по грунту, не только по звуку
            if (speedT > 0.5f && Main.rand.NextBool(2))
            {
                SoAParticles.SpawnSmoke(foot + new Vector2(0f, -8f),
                    new Vector2(Main.rand.NextFloatDirection() * 0.8f, -0.4f),
                    Color.Lerp(dustColor, Color.White, 0.15f), 26f, 70f, 0.35f, 40);
            }

            // В агонии из-под лап выбивает уже камешки, а не песок
            if (Desperate && Main.rand.NextBool(3))
            {
                Dust rock = Dust.NewDustPerfect(foot + new Vector2(0f, -3f), DustID.Stone,
                    new Vector2(Main.rand.NextFloatDirection() * 1.6f, -Main.rand.NextFloat(1f, 2.6f)));
                rock.scale = Main.rand.NextFloat(0.8f, 1.2f);
            }

            // Песок сыплется с лап ещё 60 тиков после выхода из земли
            if (_sandyFeet > 0)
            {
                for (int i = 0; i < 3; i++)
                {
                    Dust grain = Dust.NewDustPerfect(foot + new Vector2(Main.rand.NextFloatDirection() * 8f, -10f),
                        GroundDustType(NPC.Bottom), new Vector2(0f, Main.rand.NextFloat(0.5f, 1.8f)));
                    grain.scale = Main.rand.NextFloat(0.8f, 1.3f);
                }
            }

            // Питч от индекса ноги: восемь ног дают ритм, а не один повторяющийся щелчок
            SoundEngine.PlaySound(SoundID.Item14 with
            {
                Volume = MathHelper.Lerp(0.12f, 0.25f, speedT),
                Pitch = -0.55f + legIndex * 0.13f,
                PitchVariance = 0.08f,
                MaxInstances = 0,
            }, foot);

            // Микро-тряска — только на полной скорости и только от двух задних ног
            if (speedT > 0.85f && legIndex >= 2)
                ScreenRumble(0.35f);
        }

        // Разворот: 260-пиксельная туша разворачивалась беззвучно и бесследно
        private const float TurnFootShift = 8f; // на сколько стопы подаются в новую сторону (px ноги)

        private void OnTurnAround()
        {
            if (!_anim.IsPlaying("roar_release"))
                _anim.PlayOnce("turn");

            if (Main.dedServ || _legs == null)
                return;

            // Волна перестановки от хвоста к голове: туша проворачивается на лапах.
            // Раньше здесь заводился только таймер шага без начальной и конечной точек,
            // и стопа летела к координатам прошлого шага (у первого шага — к началу мира)
            float scale = NPC.scale * LegScale;
            for (int i = HipLocal.Length - 1; i >= 0; i--)
            {
                for (int s = 0; s < 2; s++)
                {
                    Leg leg = _legs[i * 2 + s];
                    if (leg.StepTimer > 0)
                        continue;

                    int sign = s == 0 ? -1 : 1;
                    float x = leg.Hip.X + sign * FootSpread[i] * scale + NPC.spriteDirection * TurnFootShift * scale;
                    float ground = FindGroundY(x, leg.Hip.Y - 8f, FootProbeDepth, true);
                    if (float.IsNaN(ground))
                        continue;

                    leg.StepFrom = leg.Foot;
                    leg.StepTo = ClampToLegReach(leg.Hip, new Vector2(x, ground), scale);
                    leg.StepTimer = leg.StepSpan = 10 + (HipLocal.Length - 1 - i) * 2;
                    leg.LiftMul = 0.7f;
                }
            }
        }

        // Раз в N тиков: капли с панциря, пузыри в воде, редкие пузырьки изо рта,
        // осыпающиеся песчинки на панцире
        private void UpdateLiveliness()
        {
            if (Main.dedServ)
                return;

            if (_sandyFeet > 0) _sandyFeet--;
            if (_hitFlash > 0) _hitFlash--;
            if (_wetTimer > 0) _wetTimer--;

            // Вышел из воды или его окатило приливом — с панциря стекает вода
            if (Collision.WetCollision(NPC.position, NPC.width, NPC.height))
                _wetTimer = WetTicks;

            if (_wetTimer > 0 && Main.GameUpdateCount % 5 == 0 && !BurrowBuried)
            {
                Vector2 from = AnimatedFacingToWorld(new Vector2(Main.rand.NextFloat(-90f, 90f), -60f) * NPC.scale);
                Dust drop = Dust.NewDustPerfect(from, DustID.Water, new Vector2(0f, 1f));
                drop.scale = Main.rand.NextFloat(0.9f, 1.4f);
            }

            // Пузыри при движении в воде — пропорционально скорости
            if (Collision.WetCollision(NPC.position, NPC.width, NPC.height))
            {
                int bubbles = (int)(Math.Abs(NPC.velocity.X) / 3f);
                for (int i = 0; i < bubbles; i++)
                {
                    Dust b = Dust.NewDustDirect(NPC.position, NPC.width, NPC.height, DustID.BubbleBurst_Blue);
                    b.velocity = new Vector2(0f, -Main.rand.NextFloat(1f, 2.5f));
                    b.noGravity = true;
                }
            }

            // Краб — водное существо на суше: редкие одиночные пузырьки от морды
            if (!BurrowBuried && _calmness > 0.5f && Main.rand.NextBool(200))
            {
                Vector2 mouth = AnimatedFacingToWorld(new Vector2(70f, -10f) * NPC.scale);
                Dust b = Dust.NewDustPerfect(mouth, DustID.BubbleBurst_Blue, new Vector2(0f, -1.2f));
                b.noGravity = true;
                b.scale = Main.rand.NextFloat(0.8f, 1.2f);
            }

            UpdateShellGrains();
        }

        // Песчинки, налипшие на панцирь после подкопа: осыпаются по одной, а не разом
        private void AddShellGrains(int count, Color ground)
        {
            if (Main.dedServ)
                return;
            _shellGrainColor = Color.Lerp(ground, Color.White, 0.25f); // как крупа в залпе из песка
            for (int i = 0; i < count; i++)
            {
                _shellGrains.Add((new Vector2(Main.rand.NextFloat(-95f, 95f), Main.rand.NextFloat(-58f, 10f)),
                    ShellGrainLife + Main.rand.Next(60)));
            }
        }

        private void UpdateShellGrains()
        {
            for (int i = _shellGrains.Count - 1; i >= 0; i--)
            {
                (Vector2 local, int life) = _shellGrains[i];
                if (--life <= 0)
                {
                    _shellGrains.RemoveAt(i);
                    Dust d = Dust.NewDustPerfect(AnimatedFacingToWorld(local * NPC.scale), GroundDustType(NPC.Bottom),
                        new Vector2(0f, 1.2f));
                    d.scale = 1.1f;
                    continue;
                }
                _shellGrains[i] = (local, life);
            }
        }

        private void DrawShellGrains(SpriteBatch sb, Color light)
        {
            if (_shellGrains.Count == 0 || BurrowBuried)
                return;

            Color sand = _shellGrainColor.MultiplyRGB(light) * 0.75f;
            foreach ((Vector2 local, int _) in _shellGrains)
            {
                SoAVfx.DrawTintedQuad(sb, AnimatedFacingToWorld(local * NPC.scale),
                    new Vector2(5f * NPC.scale), 0f, sand);
            }
        }

        // Общий примитив отрисовки панциря — переиспользуют DrawBody и афтеримиджи
        // topCut 0..1 — какая доля спрайта сверху уже осыпалась (сцена смерти): верх срезаем,
        // а оставшаяся часть стоит на прежнем месте
        private void DrawBodySprite(Vector2 worldCenter, float rotation, Vector2 scale, Color color, Vector2 screenPos,
            float topCut = 0f, bool deform = false, Texture2D texture = null)
        {
            Texture2D tex = texture ?? WornBodyTexture() ?? TextureAssets.Npc[Type].Value;
            if (tex == null)
                return;
            if (deform && topCut <= 0f && !_dissolveActive)
            {
                DrawShellStrips(tex, worldCenter, rotation, scale, color, screenPos);
                return;
            }
            int frameCount = Math.Max(1, Main.npcFrameCount[Type]);
            int frameHeight = tex.Height / frameCount;
            int cut = (int)(frameHeight * MathHelper.Clamp(topCut, 0f, 1f));
            if (cut >= frameHeight)
                return;
            Rectangle src = new Rectangle(0, NPC.frame.Y + cut, tex.Width, frameHeight - cut);
            Vector2 origin = new Vector2(tex.Width / 2f, frameHeight / 2f - cut);
            SpriteEffects fx = BodyFlip;
            PrepareDissolve(tex);
            Main.EntitySpriteDraw(tex, worldCenter - screenPos, src, color, rotation, origin, scale, fx, 0);
        }
    }
}
