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
using ReLogic.Content;
using SoA.Content.Projectiles;
using SoA.Common.Config;
using SoA.Common.Graphics;
using SoA.Common.Graphics.Particles;
using SoA.Content.Biomes;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    // Шторм над ареной Короля-краба: бой нарастает — портится и небо.
    //   фаза 1 — ясно; фаза 2 — тучи, ветер, дождь; агония — шторм с молниями над морем;
    //   борьба за корону — пик: за морем встаёт стена воды (Swell), ветер то тянет к морю, то
    //   гонит на берег, молнии бьют прямо в гребень и в короля (StrikeAt);
    //   смерть — тучи расходятся, на Ключ Врат падает солнечный луч, над морем встаёт радуга.
    //
    // ТОЛЬКО КАРТИНКА: погоду мира (Main.raining, ветер) не трогаем, после боя ничего не остаётся.
    // Правило босса «бой идёт на неизменно светлом экране» соблюдено: темнеют небо и задники
    // (backgroundColor), а грунт, сущности и снаряды освещены как раньше.
    //
    // Король заявляет нужную силу каждый тик (Request); запроса нет — шторм сам стихает.
    public class KingCrabStorm : ModSystem
    {
        public const string SkyKey = "SoA:KingCrabStorm";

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

        // ---------- ЛУЧ ----------
        // Один широкий столб сквозь тучи прямо на ключ (CrabFinale.fx, RaysPass)
        private static readonly Color SunbeamColor = new(255, 228, 170);
        private const float SunbeamLength = 1500f;       // от туч до ключа, по вертикали — всегда выше кадра
        private const float SunbeamSlant = 0.28f;        // наклон: свет падает сверху-сбоку, а не отвесной палкой
        private const float SunbeamHalfTop = 60f;
        private const float SunbeamHalfBottom = 105f;
        private const float SunbeamOpacity = 0.6f;
        private const float KeySearchRange = 500f;     // где искать выпавший ключ вокруг места смерти
        private const int KeyWatchTicks = 900;         // сколько луч ждёт, пока ключ подберут (15 с)
        private const float SunbeamOvercast = 0.45f;     // пока светит луч, тучи держатся: на чистом небе пробиваться не через что
        private const float SunbeamBloom = 0.16f;        // мягкое свечение вокруг пиксельного столба
        private const float SunbeamWarmGrade = 0.55f;    // пока светит луч, кадр теплеет (FinaleScreenFx)
        private const float SunbeamPoolPad = 4f;         // квад шире пятна света на столько полуширин столба
        private const float SunbeamPoolBelow = 150f;     // и ниже конца столба: пятно гаснет внутри

        // ---------- СТЕНА НА ГОРИЗОНТЕ ----------
        // Силуэт той же волны (KingCrabTidalWall.png), огромный и далёкий: встаёт из-за моря за задниками.
        // Высота — запрос короля (RequestSwell), 0 — не видно, 1 — стена выше неба
        private const float SwellRiseRate = 1f / 150f;
        private const float SwellFallRate = 1f / 420f;
        private const float SwellScreenHeight = 0.8f;   // высота стены на пике в долях экрана
        private const float SwellHorizon = 0.6f;        // где у задника горизонт моря (доля высоты экрана)
        private const int SwellFrameTicks = 9;          // далёкая — колышется медленнее ближней
        private static readonly Color SwellShade = new(60, 78, 102);   // толща в тени туч
        private static readonly Color SwellFog = new(74, 86, 104);     // дымка расстояния — цвет низа туч
        private const float SwellFogAmount = 0.42f;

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

        // ---------- РАДУГА ----------
        // Шторм кончился вместе с королём: над морем встаёт радуга (CrabFinale.fx, RainbowPass)
        private const int RainbowTicks = 60 * 40;
        private const float RainbowFadeIn = 1f / 300f;
        private const float RainbowFadeOut = 1f / 240f;
        private const float RainbowClearSky = 0.6f;     // при шторме сильнее этого радуги нет
        private const float RainbowOpacity = 0.62f;

        public static float Intensity { get; private set; }
        public static float Flash { get; private set; }

        private static float _request;
        private static float _sunbeam;
        private static float _sunbeamRequest;
        private static Vector2 _sunbeamPoint;
        private static Vector2 _sunbeamEnd;   // где столб упирается в грунт: над ключом в пещере — на крышу, а не сквозь скалу
        private static bool _sunbeamLatched;  // точка взята один раз: хитбокс короля в конце сжимается, низ туши прыгает
        private static int _keyWatch;       // король ушёл — луч следует за выпавшим ключом

        private static float _swell, _swellRequest;
        private static float _wind = 1f, _windRequest = float.NaN;
        private static Vector2 _strikeFrom, _strikeTo;
        private static int _strikeLife, _strikeSeed;
        private static float _rainbow;
        private static int _rainbowTimer;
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
            SoundEngine.PlaySound(SoundID.Thunder with { Volume = 1f, Pitch = -0.1f }, _strikeTo);
            SoundEngine.PlaySound(SoundID.Item122 with { Volume = 0.7f, Pitch = -0.3f }, _strikeTo);
            ScreenShake.Punch(_strikeTo, Vector2.UnitY, 7f * _strikeSize, 8f, 24, 2400f, "SoA_KingCrabStrike");
            SoAParticles.SpawnGlint(_strikeTo, new Color(200, 230, 255), 34f * _strikeSize, 14);
            SoAParticles.AddLight(_strikeTo, new Color(170, 210, 255), 3f * _strikeSize, 10);
            for (int i = 0; i < (int)(26 * _strikeSize); i++)
            {
                Vector2 velocity = Main.rand.NextVector2Unit() * Main.rand.NextFloat(3f, 11f) * _strikeSize;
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

        // Ветер дождя на этот тик: множитель силы, минус — к морю
        public static void RequestWind(float factor) => _windRequest = factor;

        // Радуга над морем после шторма — когда тучи разойдутся
        public static void ShowRainbow()
        {
            if (!Main.dedServ)
                _rainbowTimer = RainbowTicks;
        }

        internal static float SwellHeight => _swell;
        internal const float SwellScreenHeightShare = SwellScreenHeight;
        internal const float SwellHorizonShare = SwellHorizon;
        internal const int SwellFrameTicksShared = SwellFrameTicks;
        internal const float SwellFogShare = SwellFogAmount;
        internal const float RainbowOpacityShared = RainbowOpacity;
        internal static Color SwellShadeColor => SwellShade;
        internal static Color SwellFogColor => SwellFog;
        internal static float RainbowStrength => _rainbow;
        internal static bool DrawingFromFrame => _inDrawBG;

        // Луч сквозь тучи на точку в мире (ключ в сцене смерти). Звать каждый тик
        public static void ShineSunbeam(Vector2 groundPoint)
        {
            _sunbeamRequest = 1f;
            if (!_sunbeamLatched)
                _sunbeamPoint = groundPoint;
            _sunbeamLatched = true;
            _keyWatch = KeyWatchTicks;
        }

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
            Intensity = Flash = _request = _sunbeam = _sunbeamRequest = 0f;
            _swell = _swellRequest = _rainbow = 0f;
            _mood = _moodRequest = 0f;
            _wind = 1f;
            _windRequest = float.NaN;
            _strikeLife = _rainbowTimer = 0;
            _sunbeamLatched = false;
            _keyWatch = 0;
            _dropCount = 0;
            _boltLife = 0;
            _thunderDelay = -1;
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ)
                return;

            float target = Enabled ? MathHelper.Clamp(_request, 0f, 1f) : 0f;
            if (_sunbeam > 0.02f || _sunbeamRequest > 0f)
                target = Math.Max(target, SunbeamOvercast);
            _request = 0f;
            Intensity = target > Intensity
                ? Math.Min(target, Intensity + RiseRate)
                : Math.Max(target, Intensity - ClearRate);

            FollowKey();
            _sunbeam = MathHelper.Lerp(_sunbeam, Enabled ? _sunbeamRequest : 0f, _sunbeamRequest > _sunbeam ? 0.02f : 0.012f);
            _sunbeamRequest = 0f;
            if (_sunbeam < 0.01f && _keyWatch <= 0)
                _sunbeamLatched = false;

            UpdateSwellWindRainbow();

            float moodTarget = Enabled ? MathHelper.Clamp(_moodRequest, 0f, 1f) : 0f;
            if (_moodRequest > 0f)
                _moodShown = _mood < 0.02f ? _moodTint : Color.Lerp(_moodShown, _moodTint, 0.03f);
            _moodRequest = 0f;
            _mood = moodTarget > _mood ? Math.Min(moodTarget, _mood + MoodEase) : Math.Max(moodTarget, _mood - MoodEase);

            var sky = SkyManager.Instance[SkyKey];
            bool visible = Intensity > 0.002f || _sunbeam > 0.01f || _swell > 0.005f || _rainbow > 0.005f;
            if (visible && !sky.IsActive())
                SkyManager.Instance.Activate(SkyKey, Main.LocalPlayer.Center);
            else if (!visible && sky.IsActive())
                SkyManager.Instance.Deactivate(SkyKey);

            UpdateRain();
            UpdateLightning();
            UpdateStrike();
            UpdateWhitecaps();
            UpdateSunbeamLight();

            // Луч пробился — кадр теплеет: шторм кончился
            if (_sunbeam > 0.02f)
                FinaleScreenFx.Warm(_sunbeam * SunbeamWarmGrade);
        }

        private static void UpdateSwellWindRainbow()
        {
            float swellTarget = Enabled ? MathHelper.Clamp(_swellRequest, 0f, 1f) : 0f;
            _swellRequest = 0f;
            _swell = swellTarget > _swell ? Math.Min(swellTarget, _swell + SwellRiseRate) : Math.Max(swellTarget, _swell - SwellFallRate);

            float windTarget = float.IsNaN(_windRequest) ? 1f : _windRequest;
            _windRequest = float.NaN;
            _wind = MathHelper.Lerp(_wind, windTarget, WindEase);

            if (_rainbowTimer > 0)
                _rainbowTimer--;
            bool rainbowWanted = Enabled && _rainbowTimer > 0 && Intensity < RainbowClearSky;
            _rainbow = rainbowWanted ? Math.Min(1f, _rainbow + RainbowFadeIn) : Math.Max(0f, _rainbow - RainbowFadeOut);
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
            if (Intensity <= 0f && Flash <= 0f)
                return;
            Color storm = new Color(
                (int)(StormBackground.R * backgroundColor.R / 255f + StormBackground.R) / 2,
                (int)(StormBackground.G * backgroundColor.G / 255f + StormBackground.G) / 2,
                (int)(StormBackground.B * backgroundColor.B / 255f + StormBackground.B) / 2);
            backgroundColor = Color.Lerp(backgroundColor, storm, Intensity * BackgroundDarken);
            backgroundColor = Color.Lerp(backgroundColor, Color.White, Flash * FlashBackground);
        }

        #region Дождь

        // Луч пробился — дождь стихает, хотя тучи ещё держатся
        private static float RainAmount => MathHelper.Clamp((Intensity - RainStart) / (1f - RainStart), 0f, 1f)
            * (1f - MathHelper.Clamp(_sunbeam * 2f, 0f, 1f));

        // X оси луча на высоте worldY: просвет в тучах должен стоять ровно там, где луч входит в кадр
        internal static float SunbeamAxisX(float worldY)
        {
            float v = MathHelper.Clamp((worldY - (_sunbeamPoint.Y - SunbeamLength)) / SunbeamLength, 0f, 1f);
            return _sunbeamPoint.X + SunbeamSlant * SunbeamLength * (1f - v);
        }

        internal static float SunbeamStrength => _sunbeam;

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
            if (Intensity < LightningStart || !Enabled || hold)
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
                DepthStencilState.None, RasterizerState.CullCounterClockwise, null,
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
            if (Intensity < 0.3f || !Main.rand.NextBool(Math.Max(1, (int)(4 - Intensity * 3f))))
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
                        new Vector2(WindX * Main.rand.NextFloat(0.3f, 0.8f), -Main.rand.NextFloat(1.5f, 4f) * Intensity));
                    d.scale = Main.rand.NextFloat(1f, 1.5f);
                    d.noGravity = Main.rand.NextBool(3);
                }
                return;
            }
        }

        #endregion

        #region Луч

        // Король рассыпался — ключ упал добычей. Луч ведёт его, пока лежит, и гаснет,
        // когда подобрали. Раньше на исчезновении короля луч просто гас, обрываясь в воздухе
        private static void FollowKey()
        {
            if (_sunbeamRequest > 0f || _keyWatch <= 0 || !_sunbeamLatched)
                return;
            _keyWatch--;

            // Ключ (у каждого игрока свой экземпляр), а за ним — мешок, если лежит рядом
            int key = ModContent.ItemType<Items.Consumables.Keys.GateKey>();
            int bag = ModContent.ItemType<Items.Consumables.KingCrabBag>();
            float best = KeySearchRange * KeySearchRange;
            Item found = null;
            foreach (Item item in Main.ActiveItems)
            {
                float dist = Vector2.DistanceSquared(item.Center, _sunbeamPoint);
                bool loot = item.type == key || (item.type == bag && found?.type != key);
                if (loot && dist < best)
                {
                    best = dist;
                    found = item;
                }
            }
            if (found == null)
            {
                // Ключа ещё нет (добыча выпадет через тик-другой) или уже подобрали
                if (_keyWatch < KeyWatchTicks - 30)
                    _keyWatch = 0;
                else
                    _sunbeamRequest = 1f;
                return;
            }
            // Ключ выше своего хитбокса: луч держится центра спрайта, как в сцене смерти
            Vector2 at = found.type == key ? Items.Consumables.Keys.GateKey.SpriteCenter(found) : found.Center;
            _sunbeamPoint = Vector2.Lerp(_sunbeamPoint, at, 0.25f);
            _sunbeamRequest = 1f;
        }

        // Свет сквозь скалу не проходит: идём по оси столба сверху вниз до первого сплошного блока.
        // Ключ под открытым небом — конец столба на нём; в пещере — на поверхности над ним
        private static Vector2 SunbeamEnd()
        {
            float top = _sunbeamPoint.Y - SunbeamLength;
            for (float y = top; y < _sunbeamPoint.Y - 8f; y += 8f)
            {
                float x = _sunbeamPoint.X + SunbeamSlant * (_sunbeamPoint.Y - y);
                int tx = (int)(x / 16f), ty = (int)(y / 16f);
                if (!WorldGen.InWorld(tx, ty, 2))
                    continue;
                Tile t = Main.tile[tx, ty];
                if (t.HasUnactuatedTile && Main.tileSolid[t.TileType] && !Main.tileSolidTop[t.TileType])
                    return new Vector2(x, ty * 16f);
            }
            return _sunbeamPoint;
        }

        private static void UpdateSunbeamLight()
        {
            if (_sunbeam < 0.01f)
                return;
            _sunbeamEnd = SunbeamEnd();
            if (_sunbeam < 0.05f)
                return;
            // Луч освещает настоящий мир, а не только рисуется поверх
            for (int i = 0; i < 6; i++)
            {
                Vector2 at = _sunbeamEnd + new Vector2(i * 90f * SunbeamSlant, -i * 90f);
                Lighting.AddLight(at, SunbeamColor.ToVector3() * 0.7f * _sunbeam);
            }
            if (Main.rand.NextFloat() < _sunbeam * 0.5f)
            {
                float up = Main.rand.NextFloat(500f);
                Vector2 at = _sunbeamEnd + new Vector2(up * SunbeamSlant + Main.rand.NextFloatDirection() * SunbeamHalfBottom * 0.6f, -up);
                Dust mote = Dust.NewDustPerfect(at, DustID.GoldFlame, new Vector2(0f, Main.rand.NextFloat(0.2f, 0.7f)));
                mote.noGravity = true;
                mote.scale = Main.rand.NextFloat(0.5f, 0.9f);
            }
        }

        #endregion

        #region Отрисовка

        // Дождь и луч — перед сущностями, сразу после ванильной пыли (как SoAParticles)
        private static void DrawAfterDust(On_Main.orig_DrawDust orig, Main self)
        {
            orig(self);
            if (_dropCount == 0 && _sunbeam < 0.01f && _strikeLife <= 0)
                return;

            SpriteBatch sb = Main.spriteBatch;
            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullCounterClockwise, null,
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

            if (_sunbeam > 0.01f)
                DrawSunbeam(sb);
        }

        private static void DrawSunbeam(SpriteBatch sb)
        {
            // Описанный прямоугольник наклонного столба + пятно света в конце. С запасом во все
            // стороны: пятно обязано погаснуть внутри квада, иначе его режет прямоугольником
            Vector2 end = _sunbeamEnd;
            float length = Math.Max(1f, end.Y - (_sunbeamPoint.Y - SunbeamLength));
            float topOffset = SunbeamSlant * length;
            float pad = SunbeamHalfBottom * SunbeamPoolPad;
            float left = Math.Min(topOffset - SunbeamHalfTop * 2f, -pad);
            float right = Math.Max(topOffset + SunbeamHalfTop * 2f, pad);
            Vector2 size = new(right - left, length + SunbeamPoolBelow);
            Vector2 topLeft = end + new Vector2(left, -length);

            sb.Begin(SpriteSortMode.Immediate, SoAVfx.GlowBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullCounterClockwise, null,
                Main.GameViewMatrix.TransformationMatrix);
            SoAVfx.BindNoise();
            MiscShaderData shader = GameShaders.Misc["SoA:CrabRays"];
            shader.UseOpacity(SunbeamOpacity * _sunbeam);
            shader.Shader.Parameters["uSizePx"]?.SetValue(size);
            shader.Shader.Parameters["uWave"]?.SetValue(new Vector4(length, 0f, 0f, 0f));
            shader.Shader.Parameters["uHole"]?.SetValue(new Vector4(topOffset - left, -left, SunbeamHalfTop, SunbeamHalfBottom));
            shader.Apply();
            Texture2D tex = SoAVfx.Quad;
            sb.Draw(tex, topLeft - Main.screenPosition, null, Color.White, 0f, Vector2.Zero,
                size / tex.Size(), SpriteEffects.None, 0f);
            sb.End();

            // Мягкое свечение под пиксельным столбом: свет рассеивается в воздухе за его край
            sb.Begin(SpriteSortMode.Deferred, SoAVfx.GlowBlend, SamplerState.LinearClamp,
                DepthStencilState.None, RasterizerState.CullCounterClockwise, null,
                Main.GameViewMatrix.TransformationMatrix);
            Vector2 top = end + new Vector2(topOffset, -length);
            Vector2 axis = end - top;
            Color bloom = SunbeamColor * (SunbeamBloom * _sunbeam);
            SoAVfx.DrawTintedQuad(sb, top + axis * 0.55f, new Vector2(axis.Length() * 0.9f, SunbeamHalfBottom * 4.5f), axis.ToRotation(), bloom);
            SoAVfx.DrawTintedGlow(sb, end - new Vector2(0f, 20f), new Vector2(SunbeamHalfBottom * 5f, 160f), bloom * 1.5f);
            sb.End();
        }

        #endregion
    }

    // Небо шторма: тучи затягивают дальний план, за задниками бьют молнии.
    // Свою силу берёт у KingCrabStorm — здесь только отрисовка
    public class KingCrabStormSky : CustomSky
    {
        private const float SwellDepth = 5f; // = Main.DrawSurfaceBG_BackMountainsStep1: DrawToDepth(5f) после дальнего слоя
        private Asset<Texture2D> _waveSheet;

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
            // из-за которого она встаёт, нет — не рисуем; тучи, молнии и радуга — небо, они остаются
            bool swellPass = Main.BackgroundEnabled && minDepth <= SwellDepth && maxDepth > SwellDepth;
            if (swellPass && KingCrabStorm.SwellHeight > 0.005f && KingCrabStorm.DrawingFromFrame)
            {
                Matrix swellMatrix = Main.CurrentFrameFlags.Hacks.CurrentBackgroundMatrixForCreditsRoll;
                spriteBatch.End();
                DrawSwell(spriteBatch, swellMatrix, KingCrabStorm.SwellHeight);
                spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                    DepthStencilState.None, Main.Rasterizer, null, swellMatrix);
            }

            // Остальное — только дальний план: горы, деревья и океан задника ложатся поверх туч
            if (!(maxDepth >= float.MaxValue && minDepth < float.MaxValue))
                return;

            float storm = KingCrabStorm.Intensity;
            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Rectangle src = new(0, 0, 1, 1);
            int bandHeight = (int)Math.Ceiling(Main.screenHeight / (float)Bands);
            for (int i = 0; i < Bands; i++)
            {
                Color c = Color.Lerp(CloudTop, CloudBottom, i / (float)(Bands - 1));
                c = Color.Lerp(c, Color.White, KingCrabStorm.Flash * 0.45f);
                spriteBatch.Draw(pixel, new Rectangle(0, i * bandHeight, Main.screenWidth, bandHeight), src,
                    c * (storm * CloudOpacity));
            }

            KingCrabStorm.DrawBolt();

            // Радуга — своим батчем (шейдер). Только из обычного кадра: фоторежим рисует небо
            // другим батчем, его не трогаем
            float rainbow = KingCrabStorm.RainbowStrength;
            if (KingCrabStorm.DrawingFromFrame && rainbow > 0.005f)
            {
                Matrix matrix = Main.CurrentFrameFlags.Hacks.CurrentBackgroundMatrixForCreditsRoll;
                spriteBatch.End();
                DrawRainbow(spriteBatch, matrix, rainbow);
                // Как поднял ваниль перед задниками (Main.DoDraw → DrawBG)
                spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                    DepthStencilState.None, Main.Rasterizer, null, matrix);
            }

            // Просвет в тучах там, где луч входит в кадр
            float beam = KingCrabStorm.SunbeamStrength;
            if (beam > 0.01f)
            {
                float x = KingCrabStorm.SunbeamAxisX(Main.screenPosition.Y) - Main.screenPosition.X;
                Color warm = new Color(255, 226, 170) * (0.55f * beam);
                warm.A = 0;
                Texture2D glow = SoAVfx.SoftGlow;
                spriteBatch.Draw(glow, new Vector2(x, 0f), null, warm, 0f, glow.Size() / 2f,
                    new Vector2(520f / glow.Width, 360f / glow.Height), SpriteEffects.None, 0f);
                spriteBatch.Draw(glow, new Vector2(x, 0f), null, warm * 0.8f, 0f, glow.Size() / 2f,
                    new Vector2(220f / glow.Width, 160f / glow.Height), SpriteEffects.None, 0f);
            }
        }

        // Стена воды за морем: та же волна, что идёт на берег, только огромная и далёкая.
        // Встаёт из-за горизонта (низ тает в дымке), колышется медленно, вспышка молнии высвечивает её
        private void DrawSwell(SpriteBatch sb, Matrix matrix, float swell)
        {
            Texture2D tex = (_waveSheet ??= ModContent.Request<Texture2D>(KingCrabTidalWall.SheetPath, AssetRequestMode.ImmediateLoad)).Value;
            Texture2D silhouette = SilhouetteCache.Get(tex);
            const int columns = KingCrabTidalWall.SheetColumns;
            int frameWidth = tex.Width / columns;
            int frameHeight = tex.Height * columns / KingCrabTidalWall.Frames;
            int scale = Math.Max(2, (int)Math.Round(Main.screenHeight * KingCrabStorm.SwellScreenHeightShare / frameHeight));
            float height = frameHeight * scale;
            float width = frameWidth * scale;
            float horizon = Main.screenHeight * KingCrabStorm.SwellHorizonShare;

            float eased = swell * swell * (3f - 2f * swell);
            float bottom = horizon + (1f - eased) * height * 0.9f + MathF.Sin(Main.GlobalTimeWrappedHourly * 0.8f) * scale;
            int sea = KingCrabStorm.SeaDirection(Main.LocalPlayer.Center.X);
            // Завиток смотрит на берег, хвост уходит за край экрана в море
            float front = Main.screenWidth * (0.5f - sea * 0.04f);
            float left = sea > 0 ? front : front - width;
            SpriteEffects flip = sea > 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
            int frame = (int)(Main.GameUpdateCount / KingCrabStorm.SwellFrameTicksShared) % KingCrabTidalWall.Frames;

            // Темнеет и светлеет вместе с небом; вспышка молнии высвечивает силуэт
            Vector3 sky = Main.ColorOfTheSkies.ToVector3();
            float daylight = MathHelper.Clamp(0.35f + (sky.X * 0.3f + sky.Y * 0.59f + sky.Z * 0.11f) * 1.1f, 0.35f, 1.2f);
            float flash = KingCrabStorm.Flash;
            Color shade = Color.Lerp(KingCrabStorm.SwellShadeColor * daylight, new Color(170, 192, 220), flash * 0.5f);
            Color fog = Color.Lerp(KingCrabStorm.SwellFogColor * daylight, new Color(200, 214, 235), flash * 0.35f);
            float opacity = MathHelper.Clamp(swell * 6f, 0f, 1f);

            sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, Main.Rasterizer, null, matrix);
            for (int row = 0; row < frameHeight; row++)
            {
                float y = MathF.Round(bottom - height + row * scale);
                if (y > Main.screenHeight || y + scale < 0f)
                    continue;
                // К горизонту стена плавно тает в дымке над морем — без черты, где она кончается
                float fade = 1f - MathHelper.Clamp((y - (horizon - 160f)) / 260f, 0f, 1f);
                fade *= fade * (3f - 2f * fade);
                float a = opacity * fade;
                if (a <= 0.01f)
                    continue;
                Rectangle src = new(frame % columns * frameWidth, frame / columns * frameHeight + row, frameWidth, 1);
                Vector2 at = new(MathF.Round(left), y);
                sb.Draw(tex, at, src, shade * a, 0f, Vector2.Zero, scale, flip, 0f);
                sb.Draw(silhouette, at, src, fog * (a * KingCrabStorm.SwellFogShare), 0f, Vector2.Zero, scale, flip, 0f);
            }
            sb.End();
        }

        // Радуга над морем: одна дуга, шесть ровных полос, концы тают к горизонту (CrabFinale.fx, RainbowPass)
        private const float RainbowRadiusShare = 0.36f;  // радиус дуги — доля ширины экрана
        private const float RainbowBandShare = 0.016f;   // ширина одной полосы — доля радиуса (~10 px при 1080p)

        private static void DrawRainbow(SpriteBatch sb, Matrix matrix, float strength)
        {
            int sea = KingCrabStorm.SeaDirection(Main.LocalPlayer.Center.X);
            float horizon = Main.screenHeight * KingCrabStorm.SwellHorizonShare;
            float radius = Main.screenWidth * RainbowRadiusShare;
            float band = MathF.Max(8f, MathF.Floor(radius * RainbowBandShare / 2f) * 2f);
            Vector2 center = new(Main.screenWidth * (0.5f + sea * 0.14f), horizon + radius * 0.3f);
            Vector2 topLeft = new(MathF.Floor((center.X - radius - 4f) / 2f) * 2f, MathF.Floor((center.Y - radius - 4f) / 2f) * 2f);
            Vector2 size = new(radius * 2f + 8f, horizon - topLeft.Y + 4f);
            if (size.Y <= 4f)
                return;

            // Обычное наложение: сложение с ярким небом выцветало в белую полосу
            sb.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, Main.Rasterizer, null, matrix);
            MiscShaderData shader = GameShaders.Misc["SoA:CrabRainbow"];
            // Ночью — бледная лунная радуга
            shader.UseOpacity(strength * KingCrabStorm.RainbowOpacityShared * (Main.dayTime ? 1f : 0.35f));
            shader.Shader.Parameters["uSizePx"]?.SetValue(size);
            shader.Shader.Parameters["uArc"]?.SetValue(new Vector4(center - topLeft, radius, band));
            shader.Shader.Parameters["uHorizonPx"]?.SetValue(horizon - topLeft.Y);
            shader.Apply();
            Texture2D quad = SoAVfx.Quad;
            sb.Draw(quad, topLeft, null, Color.White, 0f, Vector2.Zero, size / quad.Size(), SpriteEffects.None, 0f);
            sb.End();
        }

        // Белые ванильные облачка в шторм не вяжутся — гасим их вместе с силой
        public override float GetCloudAlpha() => 1f - KingCrabStorm.Intensity * 0.7f;

        public override bool IsActive() => _active;

        public override void Activate(Vector2 position, params object[] args) => _active = true;

        public override void Deactivate(params object[] args) => _active = false;

        public override void Reset() => _active = false;
    }
}
