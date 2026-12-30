using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Kelp;
using SoADev.Common.Systems.BlackForest;
using SoADev.Common.Utils;
using SoADev.Content.Biomes;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Великаны Чёрного леса: сцены на заднике, рядом с которыми игрок — песчинка. Не враги и не змей (DeepBeast):
    // урона нет, до них не доплыть. Раз в две-четыре минуты, пока игрок в лесу и вокруг есть открытая вода:
    //   • Far   — кит-холм проходит вдали целиком, на спине у него такой же лес, как вокруг;
    //   • Near  — он же вплотную: мимо полминуты тянется один бок, глаз косит на игрока;
    //   • Above — он же над головой: видно брюхо, под ним гаснут плоды;
    //   • Step  — чёрный ствол у камеры оказывается ногой: поднимается, шагает и уходит;
    //   • Gulp  — плывёт рыба с дом, а за ней пасть, в которой она пропадает.
    // Здесь ход сцен; рисует их KelpForestRenderer.Giants внутри дальнего леса. Места — в пикселях слоя задника
    // (KelpForestRenderer.ToLayer). Всё на клиенте, по сети ничего. Выключается «Живым миром» в настройках
    public sealed class ForestGiants : ModSystem
    {
        public enum Scene { None, Far, Near, Above, Step, Gulp }

        private const int FirstMinTicks = 50 * 60, FirstMaxTicks = 100 * 60;
        private const int MinTicks = 110 * 60, MaxTicks = 220 * 60;
        private const int RetryTicks = 10 * 60;
        private const float NeedsOpenWater = 0.22f;     // доля кадра, где виден дальний лес
        private const float LairQuietTiles = 90f;       // у логова сцена одна — змей

        // Кит в базовых единицах листа (giant.py): лист нарисован под каждый размер
        internal const float BodyWidth = 1180f, BodyTop = 20f, BodyMiddle = 235f, EyeY = 272f, BellyBottom = 356f;
        private const int Pixel = 2;

        internal readonly record struct Pass(float Size, float Parallax, float ParallaxY, float Speed, float Glow, float Shade, float Wake);
        private static readonly Pass FarPass = new(0.75f, 0.22f, 0.075f, 2.4f, 0.85f, 0f, 0.12f);
        private static readonly Pass NearPass = new(2.5f, 0.42f, 0.12f, 5.2f, 0.75f, 0.8f, 0.8f);
        private static readonly Pass AbovePass = new(2.5f, 0.42f, 0.12f, 6.2f, 0.60f, 0.95f, 0.6f);
        private static readonly Pass GulpPass = new(1.25f, 0.24f, 0.08f, 4.2f, 0.85f, 0f, 0.35f);
        private const int LeadTicks = 110;              // вода светлеет раньше, чем он входит в кадр
        private const float WakeReach = 500f;           // вода идёт за тушей ещё столько px
        private const float GlowPerTick = 1f / 150f, FadePerTick = 1f / 45f;

        // Рыба покрупнее: счёт от мгновения, когда пасть смыкается
        private const int CatchTick = 470, PanicTicks = 110;
        private const float FishSpeed = 2.4f, PanicSpeed = 4.6f, LungeSpeed = 8.5f;
        private const float MouthX = 1030f, MouthY = 268f, CatchAt = 0.58f;
        private const int LungeSlowTicks = 60;
        internal const float JawOpen = 0.55f;

        // Шаги
        internal const float LegParallax = 0.80f, LegParallaxY = 0.70f;
        private const int TrembleTicks = 100, FirstThud = 250, SecondThud = 440, LeaveTick = 500, SecondLeaveTick = 700, StepEnd = 1100;
        private static readonly int[] FarThuds = { 900, 1030 };
        private const float StepLength = 0.30f, GroundAt = 0.90f, HipAt = -0.55f;    // доли экрана

        internal struct Leg
        {
            public bool Shown;
            public Vector2 Foot, Hip;       // px слоя
            public float Bow;               // выгиб колена, px
            public float Awake;             // 0 — ещё ствол, 1 — уже нога
        }

        private static readonly SoundStyle Call = new("SoADev/Assets/Sounds/Weapons/HornFull")
        {
            Type = SoundType.Ambient, Volume = 0.30f, Pitch = -1f, PitchVariance = 0.08f, MaxInstances = 2,
        };

        private static Scene _scene, _last;
        private static int _tick, _timer;
        private static bool _leaving;
        private static bool _called;                    // вплотную зовёт один раз
        private static float _swimming;                 // фаза волны тела
        private static Vector2 _corner;                 // левый верхний угол тела, px слоя
        private static float _shownFrom, _shownTo;      // где тело в кадре, px экрана
        private static Vector2 _catchPoint;
        private static float _trunkX, _groundY, _footRest;
        private static Vector2 _view;                   // видимая часть кадра: зум срезает края
        private static readonly Leg[] _legs = new Leg[2];
        private static float _gust, _gustX;             // толчок воды от шага и от пасти: сила и место
        private static int _gustAge;
        private const float GustRise = 14f, GustDecay = 45f;

        public static bool Active => _scene != Scene.None;
        internal static Scene Current => _scene;
        internal static int Tick => _tick;
        internal static float Direction { get; private set; } = 1f;
        internal static float Glow { get; private set; }        // свечение потревоженного планктона за тушей
        internal static float Fade { get; private set; } = 1f;
        internal static Vector2 GlowCenter { get; private set; }    // px экрана
        internal static float Swimming => _swimming;
        internal static Vector2 Corner => _corner;
        internal static int Trunk { get; private set; }         // место ствола, который шагает
        internal static ReadOnlySpan<Leg> Legs => _legs;
        internal static float FootRest => _footRest;            // где стопа пряталась в иле, px слоя
        internal static Pass Way => _scene switch { Scene.Near => NearPass, Scene.Above => AbovePass, Scene.Gulp => GulpPass, _ => FarPass };

        public override void OnWorldLoad() => Forget();

        public override void OnWorldUnload() => Forget();

        private static void Forget()
        {
            Stop();
            _last = Scene.None;
            Glow = _gust = 0f;
            _timer = Main.rand.Next(FirstMinTicks, FirstMaxTicks);
        }

        private static void Stop()
        {
            _scene = Scene.None;
            _tick = 0;
            _leaving = false;
            _called = false;
            Fade = 1f;
            _legs[0] = _legs[1] = default;
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || Main.gameMenu || Main.gamePaused)
                return;

            Player player = Main.LocalPlayer;
            _gustAge++;
            if (_scene == Scene.None)
            {
                Glow = Math.Max(Glow - GlowPerTick, 0f);
                if (!Fits(player))
                    return;
                KelpForestRenderer.RequestGiants();
                if (--_timer > 0)
                    return;
                _timer = Start(Pick(), player) ? Main.rand.Next(MinTicks, MaxTicks) : RetryTicks;
                return;
            }

            // Змей вышел на охоту или игрок ушёл — великан растворяется в темноте
            if (DeepBeast.Active || DeepBeast.Dread > 0f || !InWoods(player))
                _leaving = true;
            if (_leaving)
            {
                Fade -= FadePerTick;
                Glow = Math.Max(Glow - FadePerTick, 0f);
                if (Fade <= 0f)
                    Stop();
                return;
            }

            _tick++;
            if (_scene == Scene.Step)
                UpdateStep(player);
            else
                UpdateSwim(player);
        }

        #region Когда и где

        private static bool InWoods(Player player)
            => player.active && !player.dead && TideAtmosphere.Presence > 0.5f && TideAtmosphere.DepthLevel is > 0.95f and < 2.1f;

        private static bool Fits(Player player)
            => InWoods(player) && TideFishSchools.Enabled && !DeepBeast.Active && DeepBeast.Dread <= 0f && !Main.CurrentFrameFlags.AnyActiveBossNPC
                && BlackForestSystem.LairNearness((int)(player.Center.X / 16f), LairQuietTiles) <= 0f;

        // Первым всегда проходит вдали: сначала видно, какой он, и только потом он рядом
        private static Scene Pick()
        {
            if (_last == Scene.None)
                return Scene.Far;
            ReadOnlySpan<(Scene Scene, int Weight)> bag = [(Scene.Far, 4), (Scene.Near, 3), (Scene.Above, 2), (Scene.Step, 3), (Scene.Gulp, 2)];
            int total = 0;
            foreach ((Scene scene, int weight) in bag)
                total += scene == _last ? 0 : weight;
            int roll = Main.rand.Next(total);
            foreach ((Scene scene, int weight) in bag)
            {
                if (scene != _last && (roll -= weight) < 0)
                    return scene;
            }
            return Scene.Far;
        }

        // Начать сцену (и для отладочной команды). false — здесь ей не место
        internal static bool Start(Scene scene, Player player)
        {
            if (scene == Scene.None || Active || !Fits(player) || !KelpForestRenderer.RequestGiants()
                || KelpForestRenderer.WaterInView(out float middle) < NeedsOpenWater)
                return false;

            Direction = Main.rand.NextBool() ? 1f : -1f;
            if (scene == Scene.Step && !FindTrunk(player))
                return false;

            Stop();
            _scene = _last = scene;
            if (scene == Scene.Step)
            {
                UpdateStep(player);     // ствол уже спрятан: нога стоит на его месте с первого кадра
                return true;
            }

            Pass way = Way;
            float height = scene switch { Scene.Above => BellyBottom, Scene.Gulp => MouthY, Scene.Near => EyeY, _ => BodyMiddle };
            if (scene == Scene.Above)
                middle -= Main.screenHeight * 0.14f;
            float top = middle - (height - BodyTop) * way.Size * Pixel;
            float left = Direction > 0f ? -Width(way) - way.Speed * LeadTicks : Main.screenWidth + way.Speed * LeadTicks;
            _corner = KelpForestRenderer.ToLayer(new Vector2(left, top), way.Parallax, way.ParallaxY);
            (_shownFrom, _shownTo) = (left, left + Width(way));
            _catchPoint = KelpForestRenderer.ToLayer(new Vector2(Main.screenWidth * (Direction > 0f ? CatchAt : 1f - CatchAt), middle), way.Parallax, way.ParallaxY);
            _swimming = Main.rand.NextFloat(MathF.Tau);
            TideFishSchools.Scare(player.Center + new Vector2(-Direction * 1200f, 0f), 4000f);
            SoundEngine.PlaySound(Call with { Volume = scene == Scene.Far ? 0.22f : 0.32f }, player.Center + new Vector2(-Direction * 900f, -100f));
            return true;
        }

        private static float Width(in Pass way) => BodyWidth * way.Size * Pixel;

        #endregion

        #region Кит

        private static void UpdateSwim(Player player)
        {
            Pass way = Way;
            float width = Width(way), speed = way.Speed;
            if (_scene == Scene.Gulp)
            {
                float mouth = _catchPoint.X - Direction * WhaleBehind();
                _corner.X = mouth - (Direction > 0f ? MouthX : BodyWidth - MouthX) * way.Size * Pixel;
                speed = _tick < CatchTick ? LungeSpeed : way.Speed;
                if (_tick == CatchTick)
                    Snap(player);
            }
            else
            {
                _corner.X += Direction * speed;
            }
            _swimming += 0.012f + 0.0035f * speed / way.Size;

            float left = KelpForestRenderer.FromLayer(_corner, way.Parallax, way.ParallaxY).X;
            (_shownFrom, _shownTo) = (left, left + width);
            // Просвет держится у середины кадра и лишь немного тянется за тушей
            GlowCenter = new Vector2(Main.screenWidth * 0.5f + Math.Clamp((left + width * 0.5f - Main.screenWidth * 0.5f) * 0.3f, -0.25f * Main.screenWidth, 0.25f * Main.screenWidth),
                KelpForestRenderer.FromLayer(_catchPoint, way.Parallax, way.ParallaxY).Y);
            // Уходит вместе со своим следом: иначе роща у края выпрямилась бы рывком
            bool gone = Direction > 0f ? left > Main.screenWidth + WakeReach : left + width < -WakeReach;
            // Хвост ещё в кадре, а свечение уже гаснет: он уплывает в темноту
            float ahead = Direction > 0f ? Main.screenWidth - left : left + width;
            float target = ahead < Main.screenWidth * 0.35f ? 0f : way.Glow;
            Glow += Math.Clamp(target - Glow, -GlowPerTick, GlowPerTick);

            if (_scene == Scene.Near && !_called && (HeadAt() - Main.screenWidth * 0.5f) * Direction >= 0f)
            {
                _called = true;
                ScreenShake.Punch(player.Center, Vector2.UnitY, 1.6f, 2.5f, 100, uniqueIdentity: "SoA_ForestGiant");
                SoundEngine.PlaySound(Call with { Pitch = -0.9f, Volume = 0.42f }, player.Center + new Vector2(Direction * 200f, 0f));
            }
            if (gone && Glow <= 0f)
                Stop();
        }

        private static float HeadAt() => Direction > 0f ? _shownTo : _shownFrom;

        // Сколько px пасти до места, где она сомкнётся (меньше нуля — уже дальше)
        private static float WhaleBehind()
        {
            int left = CatchTick - _tick;
            if (left >= 0)
                return left * LungeSpeed;
            float slowed = Math.Min(-left / (float)LungeSlowTicks, 1f);
            return left * GulpPass.Speed - (LungeSpeed - GulpPass.Speed) * LungeSlowTicks * 0.5f * SoAEasing.QuadOut(slowed);
        }

        // Рыба перед пастью, px слоя. false — её уже нет
        internal static bool TryFish(out Vector2 at, out bool panics)
        {
            int left = CatchTick - _tick;
            panics = left < PanicTicks;
            float behind = panics ? left * PanicSpeed : PanicTicks * PanicSpeed + (left - PanicTicks) * FishSpeed;
            at = _catchPoint + new Vector2(-Direction * behind, panics ? 0f : 9f * MathF.Sin(_tick * 0.03f));
            return _scene == Scene.Gulp && left > -4;       // пока челюсть не сомкнулась
        }

        // Челюсть: 0 — сомкнута. Swell — горло раздуто проглоченной водой
        internal static float Jaw
        {
            get
            {
                if (_scene != Scene.Gulp)
                    return 0f;
                float opened = SoAEasing.SmoothStep(Math.Clamp((_tick - CatchTick + 170f) / 120f, 0f, 1f));
                return JawOpen * opened * (1f - SoAEasing.CubicIn(Math.Clamp((_tick - CatchTick + 10f) / 14f, 0f, 1f)));
            }
        }

        internal static float Swell
        {
            get
            {
                float after = _tick - CatchTick;
                return _scene != Scene.Gulp || after < 0f ? 0f : SoAEasing.QuadOut(Math.Min(after / 16f, 1f)) * (1f - SoAEasing.SmoothStep(Math.Clamp((after - 40f) / 220f, 0f, 1f)));
            }
        }

        private static void Snap(Player player)
        {
            Vector2 at = Main.screenPosition + KelpForestRenderer.FromLayer(_catchPoint, GulpPass.Parallax, GulpPass.ParallaxY);
            Burst(at.X, 1f);
            ScreenShake.Punch(player.Center, Vector2.UnitY, 4f, 7f, 30, uniqueIdentity: "SoA_ForestGiant");
            SoundEngine.PlaySound(SoundID.DeerclopsRubbleAttack with { Pitch = -0.9f, Volume = 0.55f, Type = SoundType.Ambient }, at);
            SoundEngine.PlaySound(SoundID.Splash with { Pitch = -1f, Volume = 0.8f, Type = SoundType.Ambient }, at);
            TideFishSchools.Scare(at, 3000f);
        }

        #endregion

        #region Шаги

        // Ствол в кадре, который пойдёт в сторону игрока
        private static bool FindTrunk(Player player)
        {
            if (!KelpForestRenderer.TryFindTrunk(out int slot, out float x))
                return false;
            Trunk = slot;
            float shownX = KelpForestRenderer.FromLayer(new Vector2(x, 0f), LegParallax, LegParallaxY).X;
            Direction = shownX < player.Center.X - Main.screenPosition.X ? 1f : -1f;
            _trunkX = x;
            _view = Main.ScreenSize.ToVector2() / Main.GameViewMatrix.Zoom;
            _groundY = KelpForestRenderer.ToLayer(new Vector2(0f, Main.screenHeight * 0.5f + _view.Y * (GroundAt - 0.5f)), LegParallax, LegParallaxY).Y;
            _footRest = _groundY + Main.screenHeight * 0.45f;       // стоял по колено в иле: стопы не видно
            return true;
        }

        private static void UpdateStep(Player player)
        {
            float step = _view.X * StepLength * Direction, away = Main.screenHeight * 1.3f;
            float hipY = _groundY + Main.screenHeight * (HipAt - GroundAt);
            var rest = new Vector2(_trunkX, _footRest);
            var first = new Vector2(_trunkX + step, _groundY);
            var second = new Vector2(_trunkX + step * 2.1f, _groundY);
            float bodyX = _trunkX + step * 3.4f * SoAEasing.SmoothStep(Math.Clamp((_tick - TrembleTicks) / (float)(SecondLeaveTick + 160 - TrembleTicks), 0f, 1f));

            ref Leg tree = ref _legs[0];
            tree.Awake = SoAEasing.SmoothStep(Math.Clamp(_tick / (float)TrembleTicks, 0f, 1f));
            tree.Shown = _tick < LeaveTick + 190;
            if (_tick < TrembleTicks)
                tree.Foot = rest + new Vector2(2.2f * tree.Awake * MathF.Sin(_tick * 1.9f), 0f);
            else if (_tick < LeaveTick)
                tree.Foot = LiftedFoot(_tick - TrembleTicks);
            else
                tree.Foot = Vector2.Lerp(first, first + new Vector2(step * 1.6f, -away), SoAEasing.SmoothStep(Math.Clamp((_tick - LeaveTick) / 190f, 0f, 1f)));

            ref Leg other = ref _legs[1];
            other.Awake = 1f;
            other.Shown = _tick > FirstThud + 40 && _tick < SecondLeaveTick + 190;
            float down = Math.Clamp((_tick - FirstThud - 40) / (float)(SecondThud - FirstThud - 40), 0f, 1f);
            other.Foot = _tick < SecondLeaveTick
                ? new Vector2(MathHelper.Lerp(_trunkX + step * 0.8f, second.X, SoAEasing.SmoothStep(down)), second.Y - away * (1f - SoAEasing.QuadIn(down)))
                : Vector2.Lerp(second, second + new Vector2(step * 1.6f, -away), SoAEasing.SmoothStep(Math.Clamp((_tick - SecondLeaveTick) / 190f, 0f, 1f)));

            for (int i = 0; i < _legs.Length; i++)
            {
                ref Leg leg = ref _legs[i];
                leg.Hip = new Vector2(MathHelper.Lerp(leg.Foot.X, bodyX, 0.35f * leg.Awake), hipY);
                float lifted = Math.Clamp((_groundY - leg.Foot.Y) / (_view.Y * 0.3f), 0f, 1f);
                leg.Bow = Direction * leg.Awake * MathHelper.Lerp(40f, 230f, lifted);
            }

            GlowCenter = new Vector2(0.5f, 0.42f) * Main.ScreenSize.ToVector2();
            float target = _tick < SecondLeaveTick + 60 ? 0.55f : 0f;
            Glow += Math.Clamp(target - Glow, -GlowPerTick, GlowPerTick);

            if (_tick == 1)
                SoundEngine.PlaySound(SoundID.DD2_OgreGroundPound with { Pitch = -1f, Volume = 0.25f, Type = SoundType.Ambient }, player.Center);
            if (_tick == FirstThud)
                Thud(player, first, 1f);
            if (_tick == SecondThud)
                Thud(player, second, 1f);
            foreach (int far in FarThuds)
            {
                if (_tick == far)
                    Thud(player, second + new Vector2(step * (far == FarThuds[0] ? 2f : 4f), 0f), far == FarThuds[0] ? 0.4f : 0.2f);
            }
            if (_tick > StepEnd && Glow <= 0f)
                Stop();
        }

        // Нога поднимается, переносится и падает: опускается втрое быстрее, чем поднималась
        private static Vector2 Swing(Vector2 from, Vector2 to, float t, float lift)
        {
            t = Math.Clamp(t, 0f, 1f);
            const float Top = 0.76f;
            float peak = to.Y - lift;
            float y = t < Top ? MathHelper.Lerp(from.Y, peak, SoAEasing.SmoothStep(t / Top)) : MathHelper.Lerp(peak, to.Y, SoAEasing.QuadIn((t - Top) / (1f - Top)));
            return new Vector2(MathHelper.Lerp(from.X, to.X, SoAEasing.SmoothStep(Math.Clamp((t - 0.18f) / 0.76f, 0f, 1f))), y);
        }

        // Стопа первой ноги через ticks после отрыва от дна
        internal static Vector2 LiftedFoot(int ticks) => Swing(new Vector2(_trunkX, _footRest), ThudPoint(0), ticks / (float)(FirstThud - TrembleTicks), _view.Y * 0.34f);

        internal static float SinceLift => _tick - TrembleTicks;

        internal static float SinceThud(int leg) => _scene != Scene.Step ? -1f : _tick - (leg == 0 ? FirstThud : SecondThud);

        internal static Vector2 ThudPoint(int leg) => new(_trunkX + _view.X * StepLength * Direction * (leg == 0 ? 1f : 2.1f), _groundY);

        private static void Thud(Player player, Vector2 layer, float strength)
        {
            Vector2 at = Main.screenPosition + KelpForestRenderer.FromLayer(layer, LegParallax, LegParallaxY);
            Burst(at.X, strength);
            ScreenShake.Punch(player.Center, Vector2.UnitY, 7f * strength, 6f, 34, uniqueIdentity: "SoA_ForestGiant");
            SoundEngine.PlaySound(SoundID.DeerclopsStep with { Pitch = -0.7f, Volume = 0.9f * strength, Type = SoundType.Ambient }, at);
            SoundEngine.PlaySound(SoundID.DD2_OgreGroundPound with { Pitch = -1f, Volume = 0.55f * strength, Type = SoundType.Ambient }, at);
            if (strength >= 1f)
                TideFishSchools.Scare(at, 2500f);
        }

        #endregion

        #region Что чувствует лес

        private static void Burst(float worldX, float strength)
        {
            _gustX = worldX;
            _gust = strength;
            _gustAge = 0;
        }

        // На сколько гаснут плоды: тень туши, проходящей мимо. 0 — светят как обычно
        public static float ShadeAt(float worldX)
        {
            float shade = _scene is Scene.Near or Scene.Above ? Way.Shade : 0f;
            if (shade <= 0f)
                return 0f;
            const float Edge = 320f;
            float x = worldX - Main.screenPosition.X;
            float inside = Math.Min(x - _shownFrom, _shownTo - x) / Edge + 0.5f;
            return shade * Fade * SoAEasing.SmoothStep(Math.Clamp(inside, 0f, 1f));
        }

        // Куда клонит водоросли, -1..1: туша тащит воду за собой, шаг расталкивает её в стороны
        public static float WakeAt(float worldX)
        {
            float wake = 0f;
            if (_scene is not (Scene.None or Scene.Step))
            {
                float x = worldX - Main.screenPosition.X;
                float inside = Math.Min(x - _shownFrom, _shownTo - x) / WakeReach + 1f;
                // Far начинает ближе WakeReach от края: без разгона роща там дёрнулась бы
                wake = Direction * Way.Wake * Fade * Math.Min(_tick / 60f, 1f) * SoAEasing.SmoothStep(Math.Clamp(inside, 0f, 1f));
            }
            float gust = _gust * SoAEasing.QuadOut(Math.Min(_gustAge / GustRise, 1f)) * MathF.Exp(-_gustAge / GustDecay);
            if (gust > 0.01f)
            {
                float from = worldX - _gustX;
                wake += Math.Clamp(from / 60f, -1f, 1f) * gust * 1.6f / (1f + Math.Abs(from) / 420f);
            }
            return wake;
        }

        #endregion
    }
}
