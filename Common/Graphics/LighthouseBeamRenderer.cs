using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.Graphics.Shaders;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Particles;
using SoADev.Common.Systems;
using SoADev.Content.Tiles.Lighthouse;

namespace SoADev.Common.Graphics
{
    // Лучи маяков. Рисуются из системы, а не из PreDraw лампы: отрисовка тайлов
    // кэшируется на несколько кадров, и вращающийся луч в ней дёргался бы.
    // Луч упирается в первый блок, который держит свет: стекло фонарной комнаты
    // он проходит, скалу — нет, блок под активатором — проходит. Вдоль луча ставится настоящий свет — он освещает
    // воду и берег, а не только рисуется поверх.
    //
    // Что видно:
    //   - сам луч (шейдер LighthouseBeam): конус, лучи-полосы в тумане, раз в несколько секунд
    //     от лампы к концу бежит сигнальная вспышка;
    //   - зажгли — луч выходит из линзы и разгорается, линза вспыхивает; погасили — меркнет
    //     (LighthouseLampEntity.Glow, только отрисовка);
    //   - на линзе — ванильная звезда-искра; кто стоит в луче, смотрит прямо в лампу: звезда больше;
    //   - где луч упёрся в скалу — светлое пятно и настоящий свет на ней;
    //   - пылинки, капли дождя и блики на воде в свете луча — LighthouseBeamRenderer.Air.cs
    public partial class LighthouseBeamRenderer : ModSystem
    {
        // Маяк виден через полкарты: луч должен доставать далеко в море
        private const float MaxBeamLengthPx = 240f * 16f;
        private const float RayStepPx = 8f;
        private const float LampClearancePx = 24f;    // свои тайлы лампы луч не проверяет
        private const float GreetingClearancePx = 11f * 16f;
        // Конус задан углом раскрытия, а не шириной на конце: короткий луч в стену
        // тогда такой же широкий у стены, как длинный на той же дистанции.
        // 0.42 px на px длины — около 23° полного раствора
        private const float StartWidthPx = 34f;       // у лампы — примерно ширина самой лампы
        private const float WidthPerLengthPx = 0.42f;
        private const float DisplayTurnLerp = 0.2f;

        private const float DayOpacity = 0.3f;
        private const float NightOpacity = 1f;
        private const float GlowSizePx = 70f;
        private const float HaloStrength = 0.45f;

        private const float LightStepPx = 48f;
        private const float LightStrength = 0.9f;
        private const float LightSideShare = 0.3f;     // боковые огни — на трети ширины от оси
        private const float LightSideStrength = 0.6f;
        private const float ScreenMarginPx = MaxBeamLengthPx;

        private static readonly SoundStyle LampLight = new("SoADev/Assets/Sounds/Lighthouse/LampLight") { Volume = 0.5f, PitchVariance = 0.06f, MaxInstances = 2 };

        // Разгорание и угасание
        private const int IgniteTicks = 40;            // от погашенной до полного света
        private const int ReachTicks = 34;             // за столько луч выходит из линзы до конца
        private const int FlashTicks = 26;             // вспышка линзы при зажигании
        private const int FlashRiseTicks = 3;
        private const int DouseTicks = 28;
        private const float FlashBeamBoost = 0.35f;
        private const int IgniteDust = 12;
        private const float TailPx = 48f;               // конец луча гаснет мягко
        private const float IgniteTailPx = 320f;        // фронт выходящего луча — ещё мягче, без «стенки»

        // Сигнальная вспышка вдоль луча
        private const int PulseEvery = 420;            // раз в 7 секунд
        private const float PulseSpeedPx = 40f;        // px за тик: до предела дальности за ~1.6 с
        private const float PulseWidthPx = 110f;
        private const float PulseStrength = 0.4f;
        private const float IgnitePulseStrength = 1.1f; // фронт выходящего луча
        private const float IgnitePulseBackPx = 44f;    // фронт чуть позади конца: сам конец гаснет в шейдере

        // Блик линзы — ванильная звезда-искра (Extra_98, как Main.DrawPrettyStarSparkle).
        // Горизонтальный луч звезды длиннее: линза светит вбок
        private const float StarArmLong = 1.25f;
        private const float StarArmShort = 0.7f;
        private const float StarFatness = 0.9f;
        private const float StarStrength = 0.7f;
        private const float StarCoreShare = 0.6f;
        private const float GlareBoost = 1.6f;          // игрок стоит в луче: смотрит прямо в лампу
        private const float FlashStarBoost = 3f;
        private const float FlashHaloBoost = 1.5f;

        // Пятно, где луч упёрся в скалу
        private const float HitGlowAcross = 0.8f;       // доля ширины луча у стены
        private const float HitGlowAlong = 0.3f;
        private const float HitGlowStrength = 0.5f;
        private const float HitBackPx = 6f;
        private const float HitLight = 1.1f;

        private static readonly Color BeamColor = new(255, 228, 165);
        private static readonly Vector3 BeamLight = new(1f, 0.88f, 0.6f);

        // Лампы у экрана, которые светят (или ещё догорают), и длины их лучей: собираются раз за тик
        // в обновлении, отрисовка берёт готовое — без обхода всех TileEntity мира и повторной трассировки
        private static readonly List<LighthouseLampEntity> _visible = new();
        private static readonly List<float> _lengths = new();

        public override void Load()
        {
            if (!Main.dedServ)
                On_Main.DrawInfernoRings += DrawAfterWater;
        }

        public override void OnWorldUnload()
        {
            _visible.Clear();
            _lengths.Clear();
            ClearAir();
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            _visible.Clear();
            _lengths.Clear();
            foreach (TileEntity entity in TileEntity.ByID.Values)
            {
                if (entity is not LighthouseLampEntity lamp)
                    continue;

                bool lit = lamp.ShowsLit;
                if (!NearScreen(lamp))
                {
                    // Вдали разгорания не видно: на экран лампа придёт уже в своём состоянии
                    lamp.Glow = lit ? 1f : 0f;
                    lamp.IgniteAge = -1;
                    continue;
                }

                UpdateGlow(lamp, lit);
                if (lamp.Glow <= 0f)
                    continue;

                // Сцена первой встречи ведёт луч сама
                if (KeeperGreetingSystem.TryGetAngle(lamp, out float scripted))
                    lamp.DisplayAngle = scripted;
                else
                    lamp.DisplayAngle = float.IsNaN(lamp.DisplayAngle)
                        ? lamp.BeamAngle
                        : Terraria.Utils.AngleLerp(lamp.DisplayAngle, lamp.BeamAngle, DisplayTurnLerp);

                // В сцене первой встречи луч бьёт вниз на игрока и сразу упёрся бы в кирпич под
                // фонарной комнатой — свою башню он в ней проходит насквозь
                float clearance = KeeperGreetingSystem.Forces(lamp) ? GreetingClearancePx : LampClearancePx;
                float length = BeamLength(lamp.Center, lamp.DisplayAngle, clearance);
                _visible.Add(lamp);
                _lengths.Add(length);

                float reach = Reach(lamp);
                LightAlongBeam(lamp, length * reach);
                if (Hits(length) && reach >= 1f)
                    LightHitSpot(lamp, length);
            }

            UpdateAir();
        }

        #region Разгорание

        private static void UpdateGlow(LighthouseLampEntity lamp, bool lit)
        {
            if (float.IsNaN(lamp.Glow))
            {
                // Мир только загрузился (или лампу только поставили): без вспышки
                lamp.Glow = lit ? 1f : 0f;
                lamp.IgniteAge = -1;
                return;
            }

            if (lit)
            {
                lamp.FadeOpacity = LitOpacity(lamp);
                if (lamp.Glow <= 0f)
                {
                    lamp.IgniteAge = 0;
                    IgniteBurst(lamp);
                }
                lamp.Glow = Math.Min(1f, lamp.Glow + 1f / IgniteTicks);
            }
            else
                lamp.Glow = Math.Max(0f, lamp.Glow - 1f / DouseTicks);

            if (lamp.IgniteAge >= 0 && ++lamp.IgniteAge > Math.Max(ReachTicks, FlashTicks) + 10)
                lamp.IgniteAge = -1;
        }

        // Огонь занялся: искры из линзы и вспышка света на комнату
        private static void IgniteBurst(LighthouseLampEntity lamp)
        {
            for (int i = 0; i < IgniteDust; i++)
            {
                Dust d = Dust.NewDustPerfect(lamp.Center, DustID.Torch, Main.rand.NextVector2Circular(2.6f, 2.2f), 0, default, 1.4f);
                d.noGravity = true;
            }
            SoAParticles.AddLight(lamp.Center, BeamColor, 1.6f, FlashTicks);
            SoundEngine.PlaySound(LampLight, lamp.Center);
        }

        // Какая доля луча уже вышла из линзы
        private static float Reach(LighthouseLampEntity lamp)
        {
            if (lamp.IgniteAge < 0 || lamp.IgniteAge >= ReachTicks)
                return 1f;
            float t = lamp.IgniteAge / (float)ReachTicks;
            return 1f - MathF.Pow(1f - t, 3f);
        }

        // Вспышка линзы при зажигании: 0..1, быстро вверх и медленно вниз
        private static float Flash(LighthouseLampEntity lamp)
        {
            int age = lamp.IgniteAge;
            if (age < 0 || age >= FlashTicks)
                return 0f;
            if (age < FlashRiseTicks)
                return (age + 1f) / FlashRiseTicks;
            float t = 1f - (age - FlashRiseTicks) / (float)(FlashTicks - FlashRiseTicks);
            return t * t;
        }

        // Где бежит вспышка вдоль луча и насколько она яркая
        private static void Pulse(LighthouseLampEntity lamp, float length, out float at, out float strength)
        {
            if (lamp.IgniteAge >= 0 && lamp.IgniteAge < ReachTicks + 4)
            {
                at = Math.Max(0f, length - IgnitePulseBackPx);
                strength = IgnitePulseStrength;
                return;
            }

            // У каждой лампы своя фаза, чтобы два маяка рядом не мигали разом
            uint phase = (Main.GameUpdateCount + (uint)(lamp.ID * 131)) % PulseEvery;
            at = phase * PulseSpeedPx;
            strength = PulseStrength;
        }

        #endregion

        #region Отрисовка: луч, пятно, линза

        public override void PostDrawTiles()
        {
            if (_visible.Count == 0)
                return;

            SpriteBatch sb = Main.spriteBatch;
            bool began = false;
            var shader = GameShaders.Misc["SoADev:LighthouseBeam"];
            Texture2D quad = SoAVfx.Quad;
            for (int i = 0; i < _visible.Count; i++)
            {
                LighthouseLampEntity lamp = _visible[i];
                // Лампу могли сломать между тиком и кадром
                if (lamp.Glow <= 0f || float.IsNaN(lamp.DisplayAngle))
                    continue;

                float length = _lengths[i] * Reach(lamp);
                if (length < 4f)
                    continue;

                if (!began)
                {
                    sb.Begin(SpriteSortMode.Immediate, BlendState.Additive, SamplerState.LinearClamp,
                        DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
                    began = true;
                }

                float opacity = Opacity(lamp) * (1f + FlashBeamBoost * Flash(lamp));
                float endWidth = StartWidthPx + length * WidthPerLengthPx;
                Pulse(lamp, length, out float pulseAt, out float pulseStrength);

                shader.UseColor(BeamColor).UseOpacity(opacity);
                Effect fx = shader.Shader;
                fx.Parameters["uLength"]?.SetValue(length);
                fx.Parameters["uMaxLength"]?.SetValue(MaxBeamLengthPx);
                fx.Parameters["uStartWidth"]?.SetValue(StartWidthPx / endWidth);
                fx.Parameters["uSeed"]?.SetValue(lamp.ID * 0.618f % 1f);
                fx.Parameters["uPulse"]?.SetValue(pulseAt);
                fx.Parameters["uPulseWidth"]?.SetValue(PulseWidthPx);
                fx.Parameters["uPulseStrength"]?.SetValue(pulseStrength);
                fx.Parameters["uTailPx"]?.SetValue(Reach(lamp) < 1f ? IgniteTailPx : TailPx);
                shader.Apply();

                Main.graphics.GraphicsDevice.Textures[1] = FogNoise;
                Main.graphics.GraphicsDevice.SamplerStates[1] = SamplerState.LinearWrap;

                sb.Draw(quad, lamp.Center - Main.screenPosition, null, Color.White,
                    lamp.DisplayAngle - MathHelper.PiOver2, new Vector2(quad.Width / 2f, 0f),
                    new Vector2(endWidth / quad.Width, length / quad.Height), SpriteEffects.None, 0f);
            }

            if (!began)
                return;

            sb.End();

            // Пятно на скале, ореол и звезда линзы — отдельным батчем, без шейдера луча
            sb.Begin(SpriteSortMode.Deferred, SoAVfx.GlowBlend, SamplerState.LinearClamp,
                DepthStencilState.None, RasterizerState.CullNone, null, Main.GameViewMatrix.TransformationMatrix);
            for (int i = 0; i < _visible.Count; i++)
            {
                LighthouseLampEntity lamp = _visible[i];
                if (lamp.Glow <= 0f || float.IsNaN(lamp.DisplayAngle))
                    continue;

                float opacity = Opacity(lamp);
                if (Hits(_lengths[i]))
                    DrawHitSpot(sb, lamp, _lengths[i], opacity);
                DrawLens(sb, lamp, _lengths[i] * Reach(lamp), opacity);
            }
            sb.End();
        }

        private static void DrawLens(SpriteBatch sb, LighthouseLampEntity lamp, float length, float opacity)
        {
            float time = Main.GlobalTimeWrappedHourly;
            float flash = Flash(lamp);
            float glare = Glare(lamp, length);
            Vector2 at = lamp.Center - Main.screenPosition;

            Texture2D glow = SoAVfx.SoftGlow;
            float pulse = 0.9f + 0.1f * MathF.Sin(time * 2.5f);
            float haloSize = GlowSizePx * (1f + 0.6f * glare + FlashHaloBoost * flash);
            sb.Draw(glow, at, null, BeamColor * (HaloStrength * pulse * opacity * (1f + flash)),
                0f, glow.Size() / 2f, haloSize / glow.Width, SpriteEffects.None, 0f);

            // Звезда мерцает медленно, у каждой лампы со своей фазой
            float twinkle = 0.92f + 0.08f * MathF.Sin(time * 2.7f + lamp.ID);
            float size = twinkle * (1f + GlareBoost * glare + FlashStarBoost * flash);
            float strength = StarStrength * opacity * (1f + 0.5f * glare + flash);
            DrawStar(sb, at, BeamColor * strength, size);
        }

        // Как ванильная Main.DrawPrettyStarSparkle: два луча крестом цветом и белая серединка поменьше
        private static void DrawStar(SpriteBatch sb, Vector2 screen, Color color, float size)
        {
            Texture2D tex = TextureAssets.Extra[ExtrasID.SharpTears].Value;
            Vector2 origin = tex.Size() / 2f;
            var across = new Vector2(StarFatness, StarArmLong) * size;
            var up = new Vector2(StarFatness, StarArmShort) * size;
            Color core = Color.White * (color.A / 255f * StarCoreShare);
            sb.Draw(tex, screen, null, color, MathHelper.PiOver2, origin, across, SpriteEffects.None, 0f);
            sb.Draw(tex, screen, null, color, 0f, origin, up, SpriteEffects.None, 0f);
            sb.Draw(tex, screen, null, core, MathHelper.PiOver2, origin, across * StarCoreShare, SpriteEffects.None, 0f);
            sb.Draw(tex, screen, null, core, 0f, origin, up * StarCoreShare, SpriteEffects.None, 0f);
        }

        private static void DrawHitSpot(SpriteBatch sb, LighthouseLampEntity lamp, float length, float opacity)
        {
            // Пятно появляется, когда луч при зажигании дошёл до стены
            float reach = Reach(lamp);
            if (reach < 0.97f)
                return;

            Vector2 dir = lamp.DisplayAngle.ToRotationVector2();
            Vector2 at = lamp.Center + dir * (length - HitBackPx) - Main.screenPosition;
            float width = StartWidthPx + length * WidthPerLengthPx;
            float strength = HitGlowStrength * opacity * Falloff(length) * ((reach - 0.97f) / 0.03f);

            Texture2D glow = SoAVfx.SoftGlow;
            var scale = new Vector2(width * HitGlowAlong, width * HitGlowAcross) / glow.Width;
            sb.Draw(glow, at, null, BeamColor * strength, lamp.DisplayAngle, glow.Size() / 2f, scale, SpriteEffects.None, 0f);
            // Яркая середина пятна
            sb.Draw(glow, at, null, BeamColor * (strength * 0.8f), lamp.DisplayAngle, glow.Size() / 2f, scale * 0.4f, SpriteEffects.None, 0f);
        }

        #endregion

        #region Свет на мир

        // Шаг по лучу до первого блока, который держит свет
        private static float BeamLength(Vector2 origin, float angle, float clearance)
        {
            Vector2 direction = angle.ToRotationVector2();
            for (float distance = clearance; distance < MaxBeamLengthPx; distance += RayStepPx)
            {
                Point tilePos = (origin + direction * distance).ToTileCoordinates();
                if (!WorldGen.InWorld(tilePos.X, tilePos.Y, 2))
                    return distance;

                // Блок, выключенный активатором, проходим и света не держит — луч идёт сквозь
                Tile tile = Main.tile[tilePos.X, tilePos.Y];
                if (tile.HasTile && !tile.IsActuated && Main.tileSolid[tile.TileType] && !Main.tileSolidTop[tile.TileType]
                    && Main.tileBlockLight[tile.TileType])
                    return distance;
            }
            return MaxBeamLengthPx;
        }

        // Луч упёрся в блок, а не кончился сам
        private static bool Hits(float length) => length < MaxBeamLengthPx - RayStepPx;

        private static float Falloff(float distance) => MathF.Pow(Math.Max(0f, 1f - distance / MaxBeamLengthPx), 1.2f);

        private static void LightAlongBeam(LighthouseLampEntity lamp, float length)
        {
            Vector2 direction = lamp.DisplayAngle.ToRotationVector2();
            float opacity = Opacity(lamp);

            Vector2 across = direction.RotatedBy(MathHelper.PiOver2);

            for (float distance = LightStepPx; distance < length; distance += LightStepPx)
            {
                float falloff = 1f - distance / MaxBeamLengthPx;
                Vector3 light = BeamLight * (LightStrength * falloff * opacity);
                Vector2 center = lamp.Center + direction * distance;
                Lighting.AddLight(center, light);

                // Луч широкий: одной цепочки огней по оси мало, по краям конуса
                // берег оставался тёмным
                float sideOffset = (StartWidthPx + distance * WidthPerLengthPx) * LightSideShare;
                if (sideOffset > LightStepPx)
                {
                    Lighting.AddLight(center + across * sideOffset, light * LightSideStrength);
                    Lighting.AddLight(center - across * sideOffset, light * LightSideStrength);
                }
            }
        }

        // Пятно на скале светит по-настоящему: камень вокруг него видно
        private static void LightHitSpot(LighthouseLampEntity lamp, float length)
        {
            Vector2 dir = lamp.DisplayAngle.ToRotationVector2();
            Vector2 across = dir.RotatedBy(MathHelper.PiOver2);
            Vector2 at = lamp.Center + dir * (length - 12f);
            float width = StartWidthPx + length * WidthPerLengthPx;
            Vector3 light = BeamLight * (HitLight * Falloff(length) * Opacity(lamp));
            Lighting.AddLight(at, light);
            Lighting.AddLight(at + across * width * 0.3f, light * 0.6f);
            Lighting.AddLight(at - across * width * 0.3f, light * 0.6f);
        }

        #endregion

        #region Яркость

        // Сцена первой встречи: луч ярче (днём — заметно), погашенная лампа разгорается из нуля
        private const float GreetingOpacity = 0.9f;

        // Горит — яркость по времени суток (и сцене); погашена — меркнет от той, с которой горела.
        // Так и конец сцены встречи (там яркость уже ушла в ноль) не вспыхивает заново
        private static float Opacity(LighthouseLampEntity lamp)
        {
            float glow = float.IsNaN(lamp.Glow) ? 1f : lamp.Glow;
            return (lamp.ShowsLit ? LitOpacity(lamp) : lamp.FadeOpacity) * glow;
        }

        private static float LitOpacity(LighthouseLampEntity lamp)
        {
            // Сцена держит лампу горящей, даже если в мире она погашена: тогда яркость задаёт сцена
            float normal = lamp.Lit ? TimeOfDayOpacity() : 0f;
            if (KeeperGreetingSystem.Forces(lamp))
                normal = MathHelper.Lerp(normal, Math.Max(normal, GreetingOpacity), KeeperGreetingSystem.Boost);
            return normal;
        }

        // Днём луч бледный, ночью в полную силу; на рассвете и закате переход плавный
        private static float TimeOfDayOpacity()
        {
            if (!Main.dayTime)
                return NightOpacity;

            float dayProgress = (float)(Main.time / Main.dayLength);
            float daylight = MathHelper.Clamp(MathF.Sin(dayProgress * MathHelper.Pi) * 3f, 0f, 1f);
            return MathHelper.Lerp(NightOpacity, DayOpacity, daylight);
        }

        // Игрок стоит в луче — смотрит в лампу: 1 на оси, 0 у края и за стеной
        private static float Glare(LighthouseLampEntity lamp, float length)
        {
            Player player = Main.LocalPlayer;
            if (player == null || !player.active || player.dead)
                return 0f;

            Vector2 dir = lamp.DisplayAngle.ToRotationVector2();
            Vector2 v = player.Center - lamp.Center;
            float along = Vector2.Dot(v, dir);
            if (along <= 0f || along >= length)
                return 0f;
            float halfWidth = (StartWidthPx + along * WidthPerLengthPx) * 0.5f;
            float d = Math.Abs(v.X * dir.Y - v.Y * dir.X) / halfWidth;
            return d >= 1f ? 0f : 1f - d * d;
        }

        // Сколько света луча в точке мира, 0..1: тот же конус, что в шейдере, с затуханием по дальности.
        // length — уже вышедшая часть луча
        private static float LightAt(LighthouseLampEntity lamp, float length, Vector2 world)
        {
            Vector2 dir = lamp.DisplayAngle.ToRotationVector2();
            Vector2 v = world - lamp.Center;
            float along = Vector2.Dot(v, dir);
            if (along <= 0f || along >= length)
                return 0f;
            float halfWidth = (StartWidthPx + along * WidthPerLengthPx) * 0.5f;
            float d = Math.Abs(v.X * dir.Y - v.Y * dir.X) / halfWidth;
            if (d >= 1f)
                return 0f;

            float cone = 1f - d;
            cone = cone * cone * (3f - 2f * cone);
            float core = MathF.Exp(-d * d * 9f);
            float tail = Math.Min(1f, (length - along) / 48f);
            return (cone * 0.55f + core * 0.45f) * Falloff(along) * tail;
        }

        // Мягкий бесшовный шум для тумана и лучей в шейдере: две октавы шума значений на решётке
        // 8 и 16 ячеек, 128 px. Общий WaveNoise ячеистый и мелкий — луч от него шёл штриховкой.
        // Создаётся кодом при первой отрисовке
        private const int FogNoiseSize = 128;
        private static Texture2D _fogNoise;

        private static Texture2D FogNoise
        {
            get
            {
                if (_fogNoise == null || _fogNoise.IsDisposed)
                    _fogNoise = BuildFogNoise();
                return _fogNoise;
            }
        }

        private static Texture2D BuildFogNoise()
        {
            var random = new Random(20261128);
            float[] Lattice(int cells)
            {
                float[] v = new float[cells * cells];
                for (int i = 0; i < v.Length; i++)
                    v[i] = (float)random.NextDouble();
                return v;
            }

            // Значение решётки в точке, гладко (smoothstep), с переносом через край — текстура бесшовна
            static float Sample(float[] lattice, int cells, float u, float v)
            {
                float x = u * cells, y = v * cells;
                int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
                float fx = x - x0, fy = y - y0;
                fx = fx * fx * (3f - 2f * fx);
                fy = fy * fy * (3f - 2f * fy);
                float At(int ix, int iy) => lattice[((iy % cells + cells) % cells) * cells + (ix % cells + cells) % cells];
                float top = MathHelper.Lerp(At(x0, y0), At(x0 + 1, y0), fx);
                float bottom = MathHelper.Lerp(At(x0, y0 + 1), At(x0 + 1, y0 + 1), fx);
                return MathHelper.Lerp(top, bottom, fy);
            }

            float[] coarse = Lattice(8), fine = Lattice(16);
            float[] values = new float[FogNoiseSize * FogNoiseSize];
            float min = 1f, max = 0f;
            for (int y = 0; y < FogNoiseSize; y++)
            {
                for (int x = 0; x < FogNoiseSize; x++)
                {
                    float u = x / (float)FogNoiseSize, v = y / (float)FogNoiseSize;
                    float n = Sample(coarse, 8, u, v) * 0.65f + Sample(fine, 16, u, v) * 0.35f;
                    values[y * FogNoiseSize + x] = n;
                    min = Math.Min(min, n);
                    max = Math.Max(max, n);
                }
            }

            var pixels = new Color[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                byte b = (byte)(255f * (values[i] - min) / Math.Max(0.001f, max - min));
                pixels[i] = new Color(b, b, b, (byte)255);
            }
            var texture = new Texture2D(Main.graphics.GraphicsDevice, FogNoiseSize, FogNoiseSize);
            texture.SetData(pixels);
            return texture;
        }

        private static bool NearScreen(LighthouseLampEntity lamp)
        {
            var area = new Rectangle((int)(Main.screenPosition.X - ScreenMarginPx), (int)(Main.screenPosition.Y - ScreenMarginPx),
                (int)(Main.screenWidth + ScreenMarginPx * 2), (int)(Main.screenHeight + ScreenMarginPx * 2));
            return area.Contains(lamp.Center.ToPoint());
        }

        #endregion
    }
}
