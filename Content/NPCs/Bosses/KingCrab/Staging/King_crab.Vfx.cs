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
using SoA.Common.Config;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Content.Dusts;
using SoA.Content.Tiles.Nature;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    // Визуальный слой Короля-краба: свечение/аура, афтеримиджи на рывке-прыжке, кольца ударов.
    // Чистая косметика — считается локально на клиентах из синхронизированных позиции/стадии,
    // по сети ничего не шлём. Вызывается из PreDraw (King_crab.Legs.cs).
    public partial class King_crab
    {
        private const int AfterimageMax = 4;       // длина шлейфа: 3–4 копии силуэта, не рой панцирей
        private const int MaxRings = 6;            // одновременных колец удара
        private const int MaxBursts = 4;           // одновременных пылевых всплесков
        private const int MaxFlashes = 6;
        private const int CrackTilesPerCount = 4;  // сколько блоков пробует треснуть за единицу count
        private const int CrackLifeTicks = 260;
        private const float CrackProbeDepth = 64f; // как глубоко под точкой удара искать грунт
        private const int SandyFeetTicks = 60;     // сколько с лап сыплется песок после подкопа
        private const int WetTicks = 180;          // сколько с панциря капает вода
        private const int ShellGrainLife = 200;    // сколько песчинки держатся на панцире

        // Снимок позы для шлейфа: тело + мировые точки запястий. Раньше писались только
        // NPC.Center и NPC.rotation, а рисовался один панцирь — за крабом летел рой
        // одиноких панцирей, оторванных от анимированного тела.
        private struct Ghost
        {
            public Vector2 Center;
            public float Rot;
            public Vector2 Scale;
            public Vector2 Wrist0;
            public Vector2 Wrist1;
        }

        private readonly List<Ghost> _afterimages = new();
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
            if (State == CrabState.ClawSweep && SubState != 0f)
                return true;
            if (State == CrabState.JumpCrush && SubState >= 1f)
                return true;
            if (State == CrabState.Burrow && SubState >= 2f)
                return true;
            if (State == CrabState.CourtDuel && SubState >= 2f)
                return true;
            if (State == CrabState.Intro && SubState == IntroSubErupt)
                return true;
            return Math.Abs(NPC.velocity.X) > 9f;
        }

        // --- Кольца ударов (публичный триггер зовётся из AI на импактах) ---

        // Кольцо удара. Раньше — мягкий круг SoA:CrabRing с центром на грунте: половина уходила под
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
            SoAImpactFx.Arc(pos, maxSize * (onGround ? 1.5f : 1.1f), core, rim, (int)(duration * 0.8f), half: onGround);
        }

        // --- Пылевые всплески закапывания/выныривания (шейдер SoA:BurrowBurst) ---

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
            // Грунт Прилива Теней — король всегда дерётся на нём (алтарь требует биом)
            var t when t == ModContent.TileType<Tidesand_tile>() => ModContent.DustType<TidesandGrain>(),
            var t when t == ModContent.TileType<Tidestone_tile>() => DustID.Stone,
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
            if (type == ModContent.TileType<Tidestone_tile>())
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

        // --- Афтеримиджи (шлейф тела) ---

        private void RecordAfterimage()
        {
            // Скрылся под грунтом — шлейф гасим ЦЕЛИКОМ и сразу. Иначе уже записанные копии
            // продолжают рисоваться: тело — сквозь землю, а клешни — по последним точкам
            // запястий, оставшимся на поверхности, и в воздухе висят две оторванные клешни
            if (BurrowBuried)
            {
                _afterimages.Clear();
                return;
            }

            if (IsFastState())
            {
                // Копия раз в GhostStride тиков: соседние копии на 8 px друг от друга сливались
                // в мутный ореол, а три силуэта через 25–30 px читаются как скорость
                if (_ghostClock++ % GhostStride != 0)
                    return;
                float sx = 1f + _bodySquash * BodySquashAmount;
                float sy = 1f - _bodySquash * BodySquashAmount;

                // На рывке копии РАСТЯГИВАЮТСЯ по ходу движения. Настоящий smear-кадр в
                // пиксель-арте требует отдельного спрайта, растянутая копия даёт 80% эффекта.
                float smear = State == CrabState.ClawSweep && SubState != 0f ? 1.25f : 1f;

                _afterimages.Insert(0, new Ghost
                {
                    Center = AnimatedBodyCenter(),
                    Rot = AnimatedBodyRotation(),
                    Scale = new Vector2(NPC.scale * sx * smear, NPC.scale * sy),
                    Wrist0 = _clawWristWorld[0],
                    Wrist1 = _clawWristWorld[1],
                });
                if (_afterimages.Count > AfterimageMax)
                    _afterimages.RemoveAt(_afterimages.Count - 1);
            }
            else if (_afterimages.Count > 0)
            {
                _ghostClock = 0;
                if (_aiTicks % 2 == 0)
                    _afterimages.RemoveAt(_afterimages.Count - 1); // плавно тают, когда затормозил
            }
        }

        private const int GhostStride = 3;
        private int _ghostClock;

        // Цвет шлейфа — ОТ СОСТОЯНИЯ: холодный синий на красном боссе в ярости был прямым
        // конфликтом, а из-под земли краб обязан вылетать в песке, а не в воде.
        private Color AfterimageTint()
        {
            if (InOceanRage)
                return new Color(255, 70, 40);
            if ((State == CrabState.Burrow || State == CrabState.CourtDuel) && SubState >= 2f
                || State == CrabState.Intro && SubState == IntroSubErupt)
                return DustTone(NPC.Bottom);
            return new Color(170, 226, 255);
        }

        // Копии — чистым силуэтом своего цвета: тинт поверх красного спрайта давал тёмно-бурое
        // пятно, которого на фоне не видно. Ближняя к туше — плотнее, дальняя — прозрачнее
        private void DrawAfterimages(SpriteBatch sb, Vector2 screenPos)
        {
            if (_afterimages.Count == 0 || BurrowBuried)
                return;

            Color tint = AfterimageTint();
            Texture2D body = SilhouetteCache.Get(TextureAssets.Npc[Type].Value);
            Texture2D claw = _clawBase?.Value == null ? null : SilhouetteCache.Get(_clawBase.Value);
            // Хвост рисуем первым (тусклее), голова ложится поверх
            for (int i = _afterimages.Count - 1; i >= 0; i--)
            {
                Ghost g = _afterimages[i];
                float t = 1f - i / (float)AfterimageMax; // ближе к голове — ярче
                Color c = tint * (0.16f + 0.4f * t);
                c.A = (byte)(c.A * 0.55f); // наполовину свечение: видно и на светлом небе, и на тёмном
                DrawBodySprite(g.Center, g.Rot, g.Scale, c, screenPos, texture: body);
                DrawClawGhost(sb, 1, g.Wrist1, g.Rot, screenPos, c, claw);
                DrawClawGhost(sb, 0, g.Wrist0, g.Rot, screenPos, c, claw);
            }
        }

        // --- Ауры ---

        // Приливная аура через шейдер SoA:CrabAura (рисовать в отдельном аддитив-батче)
        private void DrawWaterAura(SpriteBatch sb)
        {
            // Под толщей грунта ауры нет: она светила сквозь землю и выдавала подземный ход
            if (BurrowBuried || BodyInsideGround)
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

        // ЗОНЫ УДАРА (SoA:DangerZone). Раньше телеграфы были мягкими аддитивными пятнами:
        // на дневном небе и светлом песке аддитив почти не виден, и предупреждение терялось.
        // Теперь каждая опасная атака размечает ровно ту область, куда придёт удар, рамкой,
        // полосами и заливкой-таймером: зона залилась доверху — удар сейчас.
        // Рисовать внутри BeginAlphaImmediate/EndAdditive.
        private void DrawDangerZones(SpriteBatch sb)
        {
            DrawLandingZone(sb);
            DrawSlamZone(sb);
            DrawSweepZone(sb);
            DrawGripZone(sb);
            DrawClapZones(sb);
            DrawBurrowExitZone(sb);
            DrawBreachZones(sb);
            DrawTideGapZone(sb);
            DrawLastTideDomeZone(sb);
        }

        private const float ZoneGroundProbe = 400f;

        // Приземление — самый опасный момент боя. Точку считаем баллистикой от текущей
        // скорости, а не «под крабом»; зона наполняется по мере снижения
        private void DrawLandingZone(SpriteBatch sb)
        {
            bool jumping = (State == CrabState.JumpCrush && SubState == 1f)
                        || (State == CrabState.OceanRage && SubState == RageSubFlank)
                        || (State == CrabState.Burrow && SubState >= BurrowSubErupt && NPC.velocity.Y > 0f);
            if (!jumping)
                return;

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

        // Слэм: точка удара клешнёй, откуда в обе стороны побегут разломы
        private void DrawSlamZone(SpriteBatch sb)
        {
            if (State != CrabState.ClawSlam || SubState != 0f)
                return;

            Vector2 impact = SlamImpactPoint();
            float ground = FindGroundY(impact.X, impact.Y - 30f, ZoneGroundProbe, true);
            if (float.IsNaN(ground))
                return;
            SoAVfx.DrawDangerZone(sb, new Vector2(impact.X, ground), new Vector2(190f, 70f), 1f - Timer / ClawWindupTicks);

            // Ранит не сам удар, а ударные волны в обе стороны: под конец замаха — их полосы,
            // высотой с волну, чтобы читалось «перепрыгни»
            if (Timer > SlamLaneWarnTicks)
                return;
            float lanes = 1f - Timer / SlamLaneWarnTicks;
            for (int side = -1; side <= 1; side += 2)
                SoAVfx.DrawDangerZone(sb, new Vector2(impact.X + side * SlamWaveReach * 0.5f, ground),
                    new Vector2(SlamWaveReach, SlamWaveHeight), lanes, 0.45f + 0.4f * lanes);
        }

        private const float SlamLaneWarnTicks = 15f;
        private const float SlamWaveReach = 630f;   // 7 px/тик × 90 тиков жизни KingCrabShockwave
        private const float SlamWaveHeight = 46f;   // = высота хитбокса волны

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

        // Захлоп: место, куда щёлкнет пинцер. До фиксации — под игроком (следит), после — в
        // запомненной точке. В воде выпад идёт прямо к игроку — зона на нём самом
        private void DrawGripZone(SpriteBatch sb)
        {
            if (State != CrabState.CrushingGrip || SubState != 0f)
                return;

            Player target = Main.player[NPC.target];
            float progress = 1f - Timer / GripWindupTicks;
            if (_swimming)
            {
                SoAVfx.DrawDangerZone(sb, target.Bottom + new Vector2(0f, 20f), new Vector2(GripPincerWidth, GripPincerHeight), progress, 0.7f);
                return;
            }

            float snapX = GripCommitted && StateData != 0f ? StateData : target.Center.X;
            int dir = NPC.spriteDirection;
            float near = NPC.Center.X + dir * GripReach;
            float x = dir > 0 ? MathHelper.Clamp(snapX, near, near + GripLungeMax)
                              : MathHelper.Clamp(snapX, near - GripLungeMax, near);
            float ground = FindGroundY(x, NPC.Bottom.Y - 40f, ZoneGroundProbe, true);
            if (float.IsNaN(ground))
                return;
            SoAVfx.DrawDangerZone(sb, new Vector2(x, ground), new Vector2(GripPincerWidth, GripPincerHeight),
                progress, GripCommitted ? 1f : 0.55f);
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

        // Хлопок: два вала уходят от туши в обе стороны — размечаем их старт
        private void DrawClapZones(SpriteBatch sb)
        {
            if (State != CrabState.TsunamiClap || SubState != 0f)
                return;

            float progress = (TsunamiWindupTicks - Timer) / 47f; // клап на 47-м тике замаха
            float ground = FindGroundY(NPC.Center.X, NPC.Bottom.Y - 20f, ZoneGroundProbe, true);
            if (float.IsNaN(ground))
                return;
            const float length = 260f;
            for (int side = -1; side <= 1; side += 2)
            {
                float x = NPC.Center.X + side * (NPC.width * 0.5f + length * 0.5f);
                SoAVfx.DrawDangerZone(sb, new Vector2(x, ground), new Vector2(length, 64f), progress);
            }
        }

        // Выход из-под земли: бугор уже есть, но зона показывает всю ширину туши
        private void DrawBurrowExitZone(SpriteBatch sb)
        {
            if (State == CrabState.CourtDuel && SubState == CourtSubBreachWarn)
                return; // всплытие рисует свои две зоны
            if (!InEmergenceWarn(out float exitX, out float total))
                return;
            float ground = SurfaceAbove(exitX, NPC.Center.Y);
            SoAVfx.DrawDangerZone(sb, new Vector2(exitX, ground), new Vector2(NPC.width, NPC.height * 0.9f),
                1f - Timer / total, 0.7f, style: SoAVfx.ZoneStyle.King); // зона в рост туши не должна закрывать игрока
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
        private void AddShellGrains(int count)
        {
            if (Main.dedServ)
                return;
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

        private void DrawShellGrains(SpriteBatch sb)
        {
            if (_shellGrains.Count == 0 || BurrowBuried)
                return;

            Color sand = new Color(226, 200, 140) * 0.75f;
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
            Texture2D tex = texture ?? TextureAssets.Npc[Type].Value;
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
