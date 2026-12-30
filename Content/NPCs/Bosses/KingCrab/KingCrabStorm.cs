using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.Graphics.Effects;
using Terraria.Graphics.Shaders;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Config;
using SoADev.Common.Graphics;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Biomes;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Шторм над ареной Короля-краба: бой нарастает — портится и небо.
    //   фаза 1 — ясно; фаза 2 — тучи, ветер, дождь; агония — шторм с молниями над морем;
    //   борьба за корону — пик: за морем встаёт стена воды (Swell), ветер то тянет к морю, то
    //   гонит на берег, молнии бьют прямо в гребень и в короля (StrikeAt);
    //   смерть — тучи расходятся.
    //
    // ТОЛЬКО КАРТИНКА: погоду мира (Main.raining, ветер) не трогаем, после боя ничего не остаётся.
    // Правило босса «бой идёт на неизменно светлом экране» соблюдено: темнеют небо и задники
    // (backgroundColor), а грунт, сущности и снаряды освещены как раньше.
    //
    // Король заявляет нужную силу каждый тик (Request); запроса нет — шторм сам стихает.
    public class KingCrabStorm : ModSystem
    {
        public const string SkyKey = "SoADev:KingCrabStorm";

        private const float RiseRate = 1f / 240f;   // шторм набирается за ~4 с
        private const float ClearRate = 1f / 300f;  // и расходится за ~5 (сцена смерти ~6.7 с)

        // ---------- НЕБО ----------
        private static readonly Color StormBackground = new(46, 54, 72);
        private const float BackgroundDarken = 0.72f;   // насколько задники уходят в цвет туч на пике
        private const float FlashBackground = 0.55f;    // подсветка неба вспышкой молнии

        // ---------- ДОЖДЬ ----------
        private const int MaxDrops = 260;
        private const float RainStart = 0.25f;          // ниже этой силы дождя нет
        private static readonly Color RainColor = new(176, 198, 224);
        private const float RainFallMin = 13f, RainFallMax = 18f;
        private const float RainWind = 3.2f;            // косой дождь: дует с моря на берег

        // ---------- МОЛНИИ ----------
        private const float LightningStart = 0.55f;
        private const int LightningGapMax = 460;        // тиков между ударами на нижней границе
        private const int LightningGapMin = 170;        // и на пике
        private const int BoltLife = 12;
        private static readonly Color BoltCore = new(240, 248, 255);
        private static readonly Color BoltEdge = new(140, 190, 255);

        // ---------- СТЕНА НА ГОРИЗОНТЕ ----------
        // Высота — запрос короля (RequestSwell), 0 — у самой воды, 1 — большая волна пришла.
        // Вместе со стеной приходит небо финала: воронка туч и смерчи (рисует KingCrabMaelstrom)
        private const float SwellRiseRate = 1f / 150f;
        private const float SwellFallRate = 1f / 420f;
        private const float VortexRiseRate = 1f / 170f;
        private const float VortexFallRate = 1f / 300f;
        private const float SpoutsFrom = 0.3f;           // смерчи опускаются, когда стена доросла до этой высоты
        private const float SpoutsRate = 1f / 260f;
        private const float SwellLandRate = 1f / 70f;    // большая волна дошла до берега — за ней второй стены нет

        // ---------- ВЕТЕР ----------
        // Множитель ветра дождя: 1 — с моря на берег, меньше нуля — к морю. Без запроса возвращается к 1
        private const float WindEase = 0.025f;

        // ---------- МОЛНИЯ В МИР ----------
        // Удар в точку мира — в гребень, в короля. Рисуется перед сущностями, не за задниками.
        // Как настоящая: тусклый лидер прорастает от туч вниз, ветвясь (StrikeLeaderTicks), —
        // главный разряд по его каналу, толстый и белый, вспышка (StrikeMainTicks) — канал гаснет и
        // ещё дважды вспыхивает по тому же пути, слабее (StrikeRestrikes) — и остывает синей нитью.
        // Форма канала одна на весь удар; перескакивают только ответвления
        private const int StrikeLife = 34;
        private const int StrikeLeaderTicks = 3;
        private const int StrikeMainTicks = 5;
        private static readonly (int From, int To, float Power)[] StrikeRestrikes = { (10, 13, 0.75f), (16, 18, 0.45f) };
        private const float StrikeGlow = 180f;
        private const float StrikeRange = 2400f;
        private static readonly Color StrikeHalo = new(70, 110, 255, 150);
        private static readonly Color StrikeEmber = new(120, 120, 255);   // остывающий канал

        public static float Intensity { get; private set; }
        public static float Flash { get; private set; }

        private static float _request;
        private static float _fight;       // шторм боя: у него свой дождь и барашки
        private static float _overSea;     // шторм на море (TideStorm): дождь и ветер там настоящие
        private static float _swell, _swellRequest;
        private static bool _vortexAsked;
        private static float _vortex, _spouts;
        private static float _flashX;      // где сверкнуло, px мира
        private static float _wind = 1f, _windRequest = float.NaN;
        private static Vector2 _strikeFrom, _strikeTo;
        private static int _strikeLife, _strikeSeed;
        private static bool _inDrawBG;        // небо рисуется из обычного кадра, а не из фоторежима

        private struct Drop
        {
            public Vector2 Position;
            public float Fall;
            public float Length;
        }

        private static readonly Drop[] _drops = new Drop[MaxDrops];
        private static int _dropCount;

        private static Vector2 _boltFrom, _boltTo;
        private static int _boltLife;
        private static int _boltSeed;
        private static int _boltTimer = LightningGapMax;
        private static int _thunderDelay = -1;

        private static bool Enabled => SoAClientConfig.Instance.BossWeather;

        // Сила шторма на этот тик, 0..1. При нескольких запросах побеждает сильнейший
        public static void Request(float intensity) => _request = Math.Max(_request, intensity);

        // Тучи и молнии над морем без дождя и темноты: их уже даёт погода мира. Силу зовущий меняет плавно сам.
        // Настройка «погода босса» сюда не относится. Звать каждый тик
        public static void RequestSeaSky(float intensity) => _overSea = Math.Max(_overSea, intensity);

        // НАСТРОЕНИЕ НЕБА: оттенок задников по фазе боя — тёплая пыль, пока бьётся свита, красный
        // горизонт в агонии. Как и шторм, красит только небо и задники: игровое поле остаётся светлым.
        // Запрос на тик, сильнейший побеждает; без запроса оттенок сам уходит
        public static void RequestMood(Color tint, float amount)
        {
            if (amount <= _moodRequest)
                return;
            _moodRequest = amount;
            _moodTint = tint;
        }

        private const float MoodEase = 1f / 180f; // оттенок приходит и уходит за ~3 с
        private static float _mood, _moodRequest;
        private static Color _moodTint, _moodShown;

        // Удар молнии прямо сейчас — на ключевых моментах постановки. Над морем, в кадре
        public static void Strike(int thunderDelay = 18)
        {
            if (Main.dedServ || !Enabled)
                return;
            SpawnBolt();
            _thunderDelay = thunderDelay;
            _boltTimer = Math.Max(_boltTimer, LightningGapMin);
        }

        // Молния прямо в точку мира: в гребень волны, в короля. Гром без задержки — бьёт рядом.
        // Дальше полутора экранов от игрока не бьёт; два удара в один миг сливаются в один
        // Фоновые молнии над морем на этот тик не бьют (StrikeAt — бьёт). Звать каждый тик
        public static void HoldLightning() => _holdLightning = true;

        private static bool _holdLightning;
        private static float _strikeSize = 1f;

        // size — толщина и размах: 1 — обычный удар в бою, больше — добивание короля
        public static void StrikeAt(Vector2 world, float size = 1f)
        {
            if (Main.dedServ || !Enabled || _strikeLife > StrikeLife - 4
                || Vector2.DistanceSquared(world, Main.LocalPlayer.Center) > StrikeRange * StrikeRange)
                return;
            _strikeTo = world;
            _strikeSize = size;
            _strikeFrom = new Vector2(world.X + Main.rand.NextFloat(-220f, 220f), Main.screenPosition.Y - 120f);
            _strikeLife = StrikeLife;
            _strikeSeed = Main.rand.Next();
            _strikeBranchSeed = Main.rand.Next();
            _boltTimer = Math.Max(_boltTimer, LightningGapMin);
            SoundEngine.PlaySound(SoundID.Item94 with { Volume = 0.5f, Pitch = 0.4f }, world); // треск лидера
        }

        private static int _strikeBranchSeed;

        // Тиков с начала удара
        private static int StrikeAge => StrikeLife - _strikeLife;

        // Яркость канала на этот тик: 0 — не горит, 1 — главный разряд
        private static float StrikePower()
        {
            int age = StrikeAge;
            if (_strikeLife <= 0 || age < StrikeLeaderTicks)
                return 0f;
            if (age < StrikeLeaderTicks + StrikeMainTicks)
                return 1f - 0.12f * (age - StrikeLeaderTicks);
            foreach ((int from, int to, float power) in StrikeRestrikes)
            {
                if (age >= from && age < to)
                    return power;
            }
            return 0f;
        }

        // Главный разряд дошёл до цели: вспышка, гром рядом, разлёт искр — ванильные искры тока
        private static void OnStrikeHit()
        {
            Flash = SoAClientConfig.FlashScale;
            _flashX = _strikeTo.X;
            SoundEngine.PlaySound(SoundID.Thunder with { Volume = 1f, Pitch = -0.1f }, _strikeTo);
            SoundEngine.PlaySound(SoundID.Item122 with { Volume = 0.7f, Pitch = -0.3f }, _strikeTo);
            ScreenShake.Punch(_strikeTo, Vector2.UnitY, 7f * _strikeSize, 8f, 24, 2400f, "SoA_KingCrabStrike");
            SoAParticles.SpawnGlint(_strikeTo, new Color(200, 230, 255), 34f * _strikeSize, 14);
            SoAParticles.AddLight(_strikeTo, new Color(170, 210, 255), 3f * _strikeSize, 10);
            // Пыль сквозь блоки летит и светится в толще: от грунта искры идут только вверх
            bool grounded = Collision.SolidCollision(_strikeTo + new Vector2(-4f, 2f), 8, 16);
            for (int i = 0; i < (int)(26 * _strikeSize); i++)
            {
                Vector2 velocity = Main.rand.NextVector2Unit() * Main.rand.NextFloat(3f, 11f) * _strikeSize;
                if (grounded)
                    velocity.Y = -Math.Abs(velocity.Y);
                Dust d = Dust.NewDustPerfect(_strikeTo, DustID.Electric, velocity);
                d.noGravity = true;
                d.scale = Main.rand.NextFloat(0.8f, 1.5f);
            }
            for (int i = 0; i < (int)(10 * _strikeSize); i++)
            {
                Vector2 velocity = new Vector2(Main.rand.NextFloatDirection() * 7f, -Main.rand.NextFloat(2f, 9f)) * _strikeSize;
                SoAParticles.SpawnStreak(_strikeTo, velocity, BoltCore, 2f, gravity: 0.3f, life: Main.rand.Next(14, 26), lengthPerSpeed: 2.5f);
            }
        }

        // Стена на горизонте на этот тик: 0 — нет, 1 — выше неба. Побеждает сильнейший запрос
        public static void RequestSwell(float height) => _swellRequest = Math.Max(_swellRequest, height);

        // Небо финала (KingCrabMaelstrom): воронка туч и смерчи. Звать каждый тик, без запроса расходится само
        public static void RequestVortex() => _vortexAsked = true;

        // Стена с горизонта дошла до короля: силуэт быстро уходит, иначе за настоящей волной стоит вторая.
        // Звать каждый тик
        public static void LandSwell() => _swellLanded = true;

        private static bool _swellLanded;

        // Ветер дождя на этот тик: множитель силы, минус — к морю
        public static void RequestWind(float factor) => _windRequest = factor;

        internal static float SwellHeight => _swell;
        internal static float Vortex => _vortex;
        internal static float Spouts => _spouts;
        internal static float FlashX => _flashX;
        internal static bool DrawingFromFrame => _inDrawBG;

        // С какой стороны море: Ничей берег знает свой океан; без него — ближний край мира
        public static int SeaDirection(float worldX)
        {
            if (NobodysShoreWorldData.OceanSide != 0)
                return NobodysShoreWorldData.OceanSide;
            return worldX < Main.maxTilesX * 8f ? -1 : 1;
        }

        public override void Load()
        {
            if (Main.dedServ)
                return;
            SkyManager.Instance[SkyKey] = new KingCrabStormSky();
            On_Main.DrawDust += DrawAfterDust;
            On_Main.DrawBG += TrackDrawBG;
        }

        // Задники обычного кадра. Фоторежим рисует их другим батчем — свой батч там не поднимаем
        private static void TrackDrawBG(On_Main.orig_DrawBG orig, Main self)
        {
            _inDrawBG = true;
            try
            {
                orig(self);
            }
            finally
            {
                _inDrawBG = false;
            }
        }

        public override void OnWorldUnload()
        {
            Intensity = _fight = _overSea = Flash = _request = 0f;
            _swell = _swellRequest = _vortex = _spouts = 0f;
            _vortexAsked = _swellLanded = false;
            _mood = _moodRequest = 0f;
            _wind = 1f;
            _windRequest = float.NaN;
            _strikeLife = 0;
            _dropCount = 0;
            _boltLife = 0;
            _thunderDelay = -1;
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            float target = Enabled ? MathHelper.Clamp(_request, 0f, 1f) : 0f;
            _request = 0f;
            _fight = target > _fight
                ? Math.Min(target, _fight + RiseRate)
                : Math.Max(target, _fight - ClearRate);
            Intensity = Math.Max(_fight, MathHelper.Clamp(_overSea, 0f, 1f));
            _overSea = 0f;

            UpdateSwellWind();

            float moodTarget = Enabled ? MathHelper.Clamp(_moodRequest, 0f, 1f) : 0f;
            if (_moodRequest > 0f)
                _moodShown = _mood < 0.02f ? _moodTint : Color.Lerp(_moodShown, _moodTint, 0.03f);
            _moodRequest = 0f;
            _mood = moodTarget > _mood ? Math.Min(moodTarget, _mood + MoodEase) : Math.Max(moodTarget, _mood - MoodEase);

            var sky = SkyManager.Instance[SkyKey];
            bool visible = Intensity > 0.002f || _swell > 0.005f || _vortex > 0.002f;
            if (visible && !sky.IsActive())
                SkyManager.Instance.Activate(SkyKey, Main.LocalPlayer.Center);
            else if (!visible && sky.IsActive())
                SkyManager.Instance.Deactivate(SkyKey);

            UpdateRain();
            UpdateLightning();
            UpdateStrike();
            UpdateWhitecaps();
        }

        private static void UpdateSwellWind()
        {
            float swellTarget = Enabled ? MathHelper.Clamp(_swellRequest, 0f, 1f) : 0f;
            _swellRequest = 0f;
            _swell = swellTarget > _swell ? Math.Min(swellTarget, _swell + SwellRiseRate) : Math.Max(swellTarget, _swell - (_swellLanded ? SwellLandRate : SwellFallRate));

            bool finale = Enabled && _vortexAsked;
            _vortex = finale ? Math.Min(1f, _vortex + VortexRiseRate) : Math.Max(0f, _vortex - VortexFallRate);
            bool spouts = finale && (_spouts > 0f || _swell > SpoutsFrom);
            _spouts = spouts ? Math.Min(1f, _spouts + SpoutsRate) : Math.Max(0f, _spouts - SpoutsRate);
            _vortexAsked = _swellLanded = false;

            float windTarget = float.IsNaN(_windRequest) ? 1f : _windRequest;
            _windRequest = float.NaN;
            _wind = MathHelper.Lerp(_wind, windTarget, WindEase);
        }

        // Задники и небо — в цвет туч. Тайлы (tileColor) не трогаем: игровое поле светлое
        public override void ModifySunLightColor(ref Color tileColor, ref Color backgroundColor)
        {
            if (_mood > 0f)
            {
                // Оттенок умножается на яркость неба: ночью он тёмный, днём светлый
                float luma = (backgroundColor.R + backgroundColor.G + backgroundColor.B) / 765f;
                Color mood = _moodShown * (0.35f + 0.65f * luma);
                mood.A = 255;
                backgroundColor = Color.Lerp(backgroundColor, mood, _mood);
            }
            if (_fight <= 0f && Flash <= 0f)
                return;
            Color storm = new Color(
                (int)(StormBackground.R * backgroundColor.R / 255f + StormBackground.R) / 2,
                (int)(StormBackground.G * backgroundColor.G / 255f + StormBackground.G) / 2,
                (int)(StormBackground.B * backgroundColor.B / 255f + StormBackground.B) / 2);
            backgroundColor = Color.Lerp(backgroundColor, storm, _fight * BackgroundDarken);
            backgroundColor = Color.Lerp(backgroundColor, Color.White, Flash * FlashBackground);
        }

        #region Дождь

        private static float RainAmount => MathHelper.Clamp((_fight - RainStart) / (1f - RainStart), 0f, 1f);

        private static float WindX => -SeaDirection(Main.LocalPlayer.Center.X) * RainWind * _wind;

        private static void UpdateRain()
        {
            int wanted = (int)(MaxDrops * RainAmount);
            float wind = WindX;
            float top = Main.screenPosition.Y - 120f;
            float bottom = Main.screenPosition.Y + Main.screenHeight + 40f;
            float surface = (float)Main.worldSurface * 16f;

            // Лишние капли не обрываем на лету: долетают до низа и не возрождаются
            for (int i = 0; i < _dropCount; i++)
            {
                ref Drop d = ref _drops[i];
                d.Position += new Vector2(wind, d.Fall);

                bool landed = d.Position.Y > bottom || d.Position.Y > surface || HitsSomething(d.Position);
                bool offscreen = d.Position.X < Main.screenPosition.X - 200f
                              || d.Position.X > Main.screenPosition.X + Main.screenWidth + 200f;
                if (!landed && !offscreen)
                    continue;

                if (landed && d.Position.Y < bottom && Main.rand.NextBool(7))
                {
                    Dust splash = Dust.NewDustPerfect(d.Position, DustID.Water, new Vector2(wind * 0.2f, -Main.rand.NextFloat(0.5f, 1.5f)));
                    splash.scale = Main.rand.NextFloat(0.6f, 0.9f);
                }

                if (i >= wanted)
                {
                    _drops[i] = _drops[--_dropCount];
                    i--;
                    continue;
                }
                ResetDrop(ref d, top - Main.rand.NextFloat(0f, 140f));
            }

            while (_dropCount < wanted)
            {
                ref Drop d = ref _drops[_dropCount++];
                // Первые капли — по всей высоте экрана, иначе дождь «спускается» занавесом
                ResetDrop(ref d, Main.rand.NextFloat(top, bottom));
            }
        }

        private static void ResetDrop(ref Drop d, float y)
        {
            // Ветер сносит капли вбок — заводим их с наветренной стороны с запасом
            float margin = Math.Abs(WindX) * 40f;
            d.Position = new Vector2(
                Main.screenPosition.X + Main.rand.NextFloat(-margin, Main.screenWidth + margin) - WindX * 20f, y);
            d.Fall = Main.rand.NextFloat(RainFallMin, RainFallMax);
            d.Length = Main.rand.NextFloat(14f, 26f);
        }

        private static bool HitsSomething(Vector2 world)
        {
            int x = (int)(world.X / 16f), y = (int)(world.Y / 16f);
            if (!WorldGen.InWorld(x, y, 2))
                return true;
            Tile t = Main.tile[x, y];
            return t.LiquidAmount > 0 || (t.HasUnactuatedTile && Main.tileSolid[t.TileType]);
        }

        #endregion

        #region Молнии

        private static void UpdateLightning()
        {
            Flash *= 0.86f;
            if (_boltLife > 0)
            {
                _boltLife--;
                if (_boltLife % 3 == 0)
                    _boltSeed = Main.rand.Next(); // молния перескакивает, а не плывёт
            }

            if (_thunderDelay > 0 && --_thunderDelay == 0)
            {
                SoundEngine.PlaySound(SoundID.Thunder with { Volume = 0.55f + 0.3f * Intensity, Pitch = -0.2f });
                _thunderDelay = -1;
            }

            bool hold = _holdLightning;
            _holdLightning = false;
            if (Intensity < LightningStart || !Enabled && Intensity <= _fight || hold)
                return;
            if (--_boltTimer > 0)
                return;

            SpawnBolt();
            _thunderDelay = Main.rand.Next(14, 50); // гром догоняет вспышку
            float t = (Intensity - LightningStart) / (1f - LightningStart);
            _boltTimer = (int)MathHelper.Lerp(LightningGapMax, LightningGapMin, t) + Main.rand.Next(120);
        }

        private static void SpawnBolt()
        {
            int sea = SeaDirection(Main.LocalPlayer.Center.X);
            float x = Main.screenPosition.X + Main.screenWidth * (0.5f + sea * Main.rand.NextFloat(0.12f, 0.46f));
            _boltFrom = new Vector2(x, Main.screenPosition.Y - 40f);
            _boltTo = new Vector2(x + Main.rand.NextFloat(-160f, 160f),
                Main.screenPosition.Y + Main.screenHeight * Main.rand.NextFloat(0.3f, 0.55f));
            _boltLife = BoltLife;
            _boltSeed = Main.rand.Next();
            Flash = Main.rand.NextFloat(0.7f, 1f) * SoAClientConfig.FlashScale;
            _flashX = x;
        }

        // Удар в мир: свет вдоль ствола — по яркости канала на этот тик
        private static void UpdateStrike()
        {
            if (_strikeLife <= 0)
                return;
            _strikeLife--;
            int age = StrikeAge;
            if (age == StrikeLeaderTicks)
                OnStrikeHit();
            else if (age == StrikeRestrikes[0].From)
                Flash = Math.Max(Flash, 0.5f * SoAClientConfig.FlashScale);
            if (age % 2 == 0)
                _strikeBranchSeed = Main.rand.Next(); // ответвления перескакивают, канал стоит

            float power = StrikePower();
            float light = (power > 0f ? 1.8f * power : age < StrikeLeaderTicks ? 0.4f : 0.15f * _strikeLife / StrikeLife) * _strikeSize;
            for (int i = 0; i <= 8; i++)
                Lighting.AddLight(Vector2.Lerp(_strikeFrom, _strikeTo, i / 8f), new Vector3(0.7f, 0.85f, 1f) * light);
        }

        // Свечение вокруг ствола и в точке удара. Мягкие текстуры — в линейном батче
        private static void DrawStrikeGlow(SpriteBatch sb)
        {
            float power = StrikePower();
            float after = 0.25f * _strikeLife / StrikeLife; // остывающий канал ещё светит
            float glow = Math.Max(power, after);
            if (glow <= 0.01f)
                return;
            Vector2 axis = _strikeTo - _strikeFrom;
            Color halo = BoltEdge * (0.4f * glow);
            halo.A = 0;
            Color core = BoltCore * (0.5f * power);
            core.A = 0;
            sb.Begin(SpriteSortMode.Deferred, SoAVfx.GlowBlend, SamplerState.LinearClamp,
                DepthStencilState.None, Main.Rasterizer, null,
                Main.GameViewMatrix.TransformationMatrix);
            float k = _strikeSize;
            SoAVfx.DrawTintedQuad(sb, _strikeFrom + axis * 0.5f, new Vector2(axis.Length(), 90f * k), axis.ToRotation(), halo);
            SoAVfx.DrawTintedQuad(sb, _strikeFrom + axis * 0.5f, new Vector2(axis.Length(), 26f * k), axis.ToRotation(), core);
            SoAVfx.DrawTintedGlow(sb, _strikeTo, new Vector2(StrikeGlow * 2.4f, StrikeGlow * 1.4f) * k, halo * 1.8f);
            SoAVfx.DrawTintedGlow(sb, _strikeTo, new Vector2(StrikeGlow * 0.8f) * k, core * 1.6f);
            // Туча над ударом подсвечена изнутри
            SoAVfx.DrawTintedGlow(sb, _strikeFrom + new Vector2(0f, 60f), new Vector2(560f, 240f) * k, halo * 1.2f);
            sb.End();
        }

        // Ствол по пикселям — в точечном батче дождя. Толщина и размах изломов — от размера удара:
        // ядро главного разряда 3 арт-пикселя, у добивания короля — 5
        private static void DrawStrikeBolt()
        {
            if (_strikeLife <= 0)
                return;
            float k = _strikeSize;
            float segment = 34f * k, jag = 28f * k;
            int age = StrikeAge;
            if (age < StrikeLeaderTicks)
            {
                // Лидер: тусклый, весь в ветках, растёт от туч вниз
                float reach = (age + 1f) / (StrikeLeaderTicks + 0.4f);
                PixelLightning.Draw(_strikeFrom, _strikeTo, _strikeSeed, BoltEdge * 0.9f, StrikeHalo * 0.7f,
                    segment, jag, forkChance: 0.6f, width: Math.Max(1, (int)Math.Round(k)), reach: reach, branchSeed: _strikeBranchSeed,
                    branchReach: 0.8f, twigs: true);
                return;
            }

            float power = StrikePower();
            if (power > 0f)
            {
                // Разряд: белое ядро, голубая кайма, широкий синий ореол, толстые ветки с веточками
                int width = (int)Math.Round((power > 0.6f ? 3f : 2f) * k);
                PixelLightning.Draw(_strikeFrom, _strikeTo, _strikeSeed, Color.Lerp(BoltEdge, BoltCore, power), BoltEdge * Math.Min(1f, power * 1.3f),
                    segment, jag, forkChance: 0.5f * power, width: width, halo: StrikeHalo * power, haloWidth: (int)Math.Round(2f * k + 1f),
                    branchSeed: _strikeBranchSeed, twigs: power > 0.6f, branchWidth: Math.Max(1, width / 2));
                return;
            }

            // Между вспышками и после — канал остывает синей нитью
            float ember = _strikeLife / (float)StrikeLife;
            PixelLightning.Draw(_strikeFrom, _strikeTo, _strikeSeed, StrikeEmber * (0.75f * ember), StrikeHalo * (0.4f * ember),
                segment, jag, forkChance: 0f, width: Math.Max(1, (int)Math.Round(1.5f * k)), halo: StrikeHalo * (0.3f * ember));
        }

        // Зовётся из неба: молния бьёт ЗА задниками — далеко, над морем
        internal static void DrawBolt()
        {
            if (_boltLife <= 0)
                return;
            float fade = _boltLife / (float)BoltLife;
            PixelLightning.Draw(_boltFrom, _boltTo, _boltSeed, BoltCore * fade, BoltEdge * (0.8f * fade),
                segment: 26f, jag: 18f, forkChance: 0.3f);
        }

        #endregion

        #region Барашки

        // Шторм на воде: с гребней срывает брызги. Ищем зеркало воды в случайном столбце экрана
        private static void UpdateWhitecaps()
        {
            if (_fight < 0.3f || !Main.rand.NextBool(Math.Max(1, (int)(4 - _fight * 3f))))
                return;

            int x = (int)((Main.screenPosition.X + Main.rand.NextFloat(Main.screenWidth)) / 16f);
            int y0 = Math.Max(2, (int)(Main.screenPosition.Y / 16f));
            int y1 = Math.Min(Main.maxTilesY - 2, (int)((Main.screenPosition.Y + Main.screenHeight) / 16f));
            if (x < 2 || x >= Main.maxTilesX - 2)
                return;

            for (int y = y0; y <= y1; y++)
            {
                Tile t = Main.tile[x, y];
                if (t.HasUnactuatedTile && Main.tileSolid[t.TileType])
                    return;
                if (t.LiquidAmount < 200 || t.LiquidType != LiquidID.Water)
                    continue;

                Vector2 at = new Vector2(x * 16f + Main.rand.NextFloat(16f), y * 16f + (255 - t.LiquidAmount) / 16f);
                for (int k = 0; k < 3; k++)
                {
                    Dust d = Dust.NewDustPerfect(at, DustID.Water,
                        new Vector2(WindX * Main.rand.NextFloat(0.3f, 0.8f), -Main.rand.NextFloat(1.5f, 4f) * _fight));
                    d.scale = Main.rand.NextFloat(1f, 1.5f);
                    d.noGravity = Main.rand.NextBool(3);
                }
                return;
            }
        }

        #endregion

        #region Отрисовка

        // Дождь и удар молнии — перед сущностями, сразу после ванильной пыли (как SoAParticles)
        private static void DrawAfterDust(On_Main.orig_DrawDust orig, Main self)
        {
            orig(self);
            if (_dropCount == 0 && _strikeLife <= 0)
                return;

            SpriteBatch sb = Main.spriteBatch;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, Main.Rasterizer, null,
                Main.GameViewMatrix.TransformationMatrix);

            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Rectangle src = new(0, 0, 1, 1);
            float rain = RainAmount;
            float wind = WindX;
            for (int i = 0; i < _dropCount; i++)
            {
                Drop d = _drops[i];
                float rot = (float)Math.Atan2(d.Fall, wind) - MathHelper.PiOver2;
                // Капля темнеет в тени вместе с миром, но не гаснет совсем — дождь виден и ночью
                Color light = Lighting.GetColor((int)(d.Position.X / 16f), (int)(d.Position.Y / 16f));
                float bright = 0.45f + 0.55f * Math.Max(light.R, Math.Max(light.G, light.B)) / 255f;
                Color c = RainColor * (0.42f * rain * bright);
                // 2 px толщиной — один арт-пиксель
                sb.Draw(pixel, d.Position - Main.screenPosition, src, c, rot, new Vector2(0.5f, 1f),
                    new Vector2(2f, d.Length), SpriteEffects.None, 0f);
            }

            DrawStrikeBolt();
            sb.End();

            if (_strikeLife > 0)
                DrawStrikeGlow(sb);
        }

        #endregion
    }

    // Небо шторма: тучи затягивают дальний план, за задниками бьют молнии.
    // Свою силу берёт у KingCrabStorm — здесь только отрисовка
    public class KingCrabStormSky : CustomSky
    {
        private const float SwellDepth = 5f; // = Main.DrawSurfaceBG_BackMountainsStep1: DrawToDepth(5f) после дальнего слоя

        private static readonly Color CloudTop = new(24, 30, 42);
        private static readonly Color CloudBottom = new(70, 82, 100);
        private const int Bands = 24;
        private const float CloudOpacity = 0.6f;

        private bool _active;

        public override void Update(GameTime gameTime) { }

        public override void Draw(SpriteBatch spriteBatch, float minDepth, float maxDepth)
        {
            // Стена воды — между дальней грядой и морем задника: ваниль рисует дальний слой
            // (DrawFarTexture) и сразу зовёт небо до глубины 5, потом средний слой с морем.
            // Иначе гряда ложилась поверх стены и резала её зубцами. Без задников («Фон: выкл.») моря,
            // из-за которого она встаёт, нет — не рисуем; тучи и молнии — небо, они остаются
            bool swellPass = Main.BackgroundEnabled && minDepth <= SwellDepth && maxDepth > SwellDepth;
            if (swellPass && KingCrabStorm.SwellHeight > 0.005f && KingCrabStorm.DrawingFromFrame)
                KingCrabMaelstrom.DrawWall(spriteBatch);

            // Остальное — только дальний план: горы, деревья и океан задника ложатся поверх туч
            if (!(maxDepth >= float.MaxValue && minDepth < float.MaxValue))
                return;

            // Воронка пришла целиком — полосы туч под ней не видны
            float storm = KingCrabStorm.Vortex < 1f || !KingCrabStorm.DrawingFromFrame ? KingCrabStorm.Intensity : 0f;
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Rectangle src = new(0, 0, 1, 1);
            int bandHeight = (int)Math.Ceiling(Main.screenHeight / (float)Bands);
            for (int i = 0; i < Bands && storm > 0f; i++)
            {
                Color c = Color.Lerp(CloudTop, CloudBottom, i / (float)(Bands - 1));
                c = Color.Lerp(c, Color.White, KingCrabStorm.Flash * 0.45f);
                spriteBatch.Draw(pixel, new Rectangle(0, i * bandHeight, Main.screenWidth, bandHeight), src,
                    c * (storm * CloudOpacity));
            }

            if (KingCrabStorm.Vortex > 0.002f && KingCrabStorm.DrawingFromFrame)
                KingCrabMaelstrom.DrawSky(spriteBatch);
            KingCrabStorm.DrawBolt();
        }

        // Белые ванильные облачка в шторм не вяжутся — гасим их вместе с силой
        public override float GetCloudAlpha() => (1f - KingCrabStorm.Intensity * 0.7f) * (1f - KingCrabStorm.Vortex);

        public override bool IsActive() => _active;

        public override void Activate(Vector2 position, params object[] args) => _active = true;

        public override void Deactivate(params object[] args) => _active = false;

        public override void Reset() => _active = false;
    }
}
