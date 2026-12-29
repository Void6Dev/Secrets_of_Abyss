using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Content.Biomes;

namespace SoADev.Common.Graphics.Atmosphere
{
    // Редкие моменты: то, чего обычно нет. Фон (задники, частицы, петли звука) идёт всегда,
    // а место запоминается по исключениям. Раз в одну-две минуты, если игрок там, где моменту
    // есть место, случается один из них:
    //   • Чудовище — Ничей берег, порт: охота (DeepBeast). Это не фон, а сцена, в которой можно
    //                погибнуть. На персонажа их две, а пока у зверя не вырван глаз — изредка ещё
    //                (DeepBeastPlayer), у них свой счёт;
    //   • Колокол  — Ничей берег, порт: глухой удар колокола утонувшего города, один-три раза;
    //   • Испуг    — Ничей берег: все стаи в кадре разом бросаются прочь от чего-то снизу, и всё;
    //   • Затишье  — болото: насекомые и птицы разом смолкают на несколько секунд, потом
    //                тяжёлый плюх где-то в озере или крик вдали — и звук возвращается.
    // Мелочи — чаще и вне общей очереди: рыба выпрыгивает над морем или озером, над берегом
    // Ничьего берега днём кричат чайки.
    // Всё на клиенте, по сети ничего. Выключается «Живым миром» в конфиге (TideFishSchools.Enabled)
    public class AmbientMoments : ModSystem
    {
        public enum Moment { None, Beast, Bell, Panic, Hush }

        private const int RareMinTicks = 60 * 60, RareMaxTicks = 60 * 130;
        private const int FirstRareMinTicks = 60 * 25, FirstRareMaxTicks = 60 * 60;
        private const int RetryTicks = 60 * 5;          // момента нет — проверяем снова через столько

        // Чудовище: свой счёт. Между встречами — столько, чтобы о первой успеть забыть
        private const int BeastMinTicks = 60 * 60 * 12, BeastMaxTicks = 60 * 60 * 22;
        private const int FirstBeastMinTicks = 60 * 60 * 3, FirstBeastMaxTicks = 60 * 60 * 7;
        private const int LateBeastMinTicks = 60 * 60 * 20, LateBeastMaxTicks = 60 * 60 * 35;  // обе встречи прошли, Мунлорд убит, а глаз ещё при нём

        // Колокол
        private const float BellDistanceMinTiles = 30f, BellDistanceMaxTiles = 50f;
        private const int BellGapTicks = 170;

        // Затишье
        private const float HushLevel = 0.06f;          // во сколько раз тише насекомые
        private const float HushFadePerTick = 1f / 60f;
        private const float HushRecoverPerTick = 1f / 200f;

        // Мелочи
        private const int TideJumpMinTicks = 60 * 7, TideJumpMaxTicks = 60 * 18;
        private const int SwampJumpMinTicks = 60 * 9, SwampJumpMaxTicks = 60 * 22;
        private const int GullMinTicks = 60 * 18, GullMaxTicks = 60 * 50;
        private const float GullNearWaterTiles = 45f;

        private static readonly SoundStyle Bell = new("SoADev/Assets/Sounds/Tide/DrownedBell")
        {
            Type = SoundType.Ambient, Volume = 0.75f, PitchVariance = 0.04f, MaxInstances = 3,
        };

        private static int _rareTimer, _beastTimer;
        private static int _tideJumpTimer, _swampJumpTimer, _gullTimer;

        // Затишье: 1 — болото звучит, меньше — смолкло. Читает AmbientSoundscape
        public static float SwampHush { get; private set; } = 1f;
        private static int _hushHold;
        private static bool _hushEnded;

        private static int _bellStrikes, _bellTimer;
        private static Vector2 _bellAt;

        private static int _gullCries, _gullTimer2;
        private static Vector2 _gullAt;

        public override void OnWorldLoad()
        {
            _rareTimer = Main.rand.Next(FirstRareMinTicks, FirstRareMaxTicks);
            _beastTimer = !Main.dedServ && DeepBeastPlayer.Sated(Main.LocalPlayer)
                ? Main.rand.Next(LateBeastMinTicks, LateBeastMaxTicks) : Main.rand.Next(FirstBeastMinTicks, FirstBeastMaxTicks);
            _tideJumpTimer = Main.rand.Next(TideJumpMinTicks, TideJumpMaxTicks);
            _swampJumpTimer = Main.rand.Next(SwampJumpMinTicks, SwampJumpMaxTicks);
            _gullTimer = Main.rand.Next(GullMinTicks, GullMaxTicks);
            SwampHush = 1f;
            _hushHold = 0;
            _bellStrikes = 0;
            _gullCries = 0;
        }

        public override void PostUpdateEverything()
        {
            if (Main.dedServ || Main.gameMenu || Main.gamePaused)
                return;

            Player player = Main.LocalPlayer;
            if (!player.active || player.dead || !TideFishSchools.Enabled)
            {
                SwampHush = Math.Min(SwampHush + HushRecoverPerTick, 1f);
                return;
            }

            UpdateHush(player);
            UpdateBell();
            UpdateGulls();
            UpdateSmallThings(player);

            // Пока оно рядом, другого не случается
            if (DeepBeast.Active || DeepBeast.Dread > 0f)
                return;

            // Счёт идёт только на Ничьём берегу: иначе оно являлось бы сразу на входе. Приходит лишь к тому,
            // кто в открытой воде: встреч мало, и с берега их не растратить
            if (TideAtmosphere.Presence > 0.7f && DeepBeastPlayer.Awaits(player) && --_beastTimer <= 0)
            {
                bool came = DeepBeast.CanHunt(player) && Start(Moment.Beast, player, counted: true);
                // Встреча засчитается позже, когда оно войдёт в кадр, поэтому эта ещё не в счёте
                bool late = DeepBeastPlayer.Sated(player, 1);
                _beastTimer = !came ? RetryTicks : late ? Main.rand.Next(LateBeastMinTicks, LateBeastMaxTicks)
                    : Main.rand.Next(BeastMinTicks, BeastMaxTicks);
                if (came)
                    return;
            }

            if (--_rareTimer <= 0)
            {
                Moment moment = PickRare(player);
                _rareTimer = moment == Moment.None ? RetryTicks : Main.rand.Next(RareMinTicks, RareMaxTicks);
                if (moment != Moment.None)
                    Start(moment, player);
            }
        }

        #region Выбор

        private static Moment PickRare(Player player)
        {
            Span<Moment> options = stackalloc Moment[3];
            Span<int> weights = stackalloc int[3];
            int count = 0, total = 0;

            void Add(Moment m, int w, Span<Moment> o, Span<int> ws)
            {
                o[count] = m;
                ws[count] = w;
                count++;
                total += w;
            }

            if (CanBell()) Add(Moment.Bell, 3, options, weights);
            if (CanPanic()) Add(Moment.Panic, 2, options, weights);
            if (CanHush()) Add(Moment.Hush, 4, options, weights);

            if (count == 0)
                return Moment.None;
            int roll = Main.rand.Next(total);
            for (int i = 0; i < count; i++)
            {
                roll -= weights[i];
                if (roll < 0)
                    return options[i];
            }
            return options[count - 1];
        }

        private static bool InTidePort => TideAtmosphere.Presence > 0.7f && TideAtmosphere.DepthLevel < 1.1f;

        private static bool CanBell() => InTidePort && _bellStrikes == 0;

        private static bool CanPanic()
            => TideAtmosphere.Presence > 0.7f && TideAtmosphere.Submersion > 0.5f && TideFishSchools.SchoolsAlive > 0;

        private static bool CanHush()
            => SwampAtmosphere.Presence > 0.7f && SwampAtmosphere.AboveWater > 0.5f && SwampAtmosphere.Rain < 0.3f
            && _hushHold == 0 && SwampHush > 0.99f;

        // Запустить момент (и для отладочной команды). false — здесь ему не место
        public static bool Start(Moment moment, Player player, bool counted = false)
        {
            switch (moment)
            {
                case Moment.Beast:
                    return DeepBeast.TryStart(player, counted);
                case Moment.Bell:
                    if (!InTidePort)
                        return false;
                    _bellStrikes = Main.rand.Next(10) switch { < 5 => 1, < 8 => 2, _ => 3 };
                    _bellTimer = 1;
                    float side = Main.rand.NextBool() ? 1f : -1f;
                    _bellAt = player.Center + new Vector2(side * Main.rand.NextFloat(BellDistanceMinTiles, BellDistanceMaxTiles) * 16f,
                        Main.rand.NextFloat(0f, 18f) * 16f);
                    return true;
                case Moment.Panic:
                    if (TideFishSchools.SchoolsAlive == 0)
                        return false;
                    // Что-то снизу и сбоку, за краем кадра
                    Vector2 from = player.Center + new Vector2(Main.rand.NextFloat(-500f, 500f), 700f);
                    TideFishSchools.Scare(from, 3000f);
                    return true;
                case Moment.Hush:
                    if (SwampAtmosphere.Presence < 0.5f)
                        return false;
                    _hushHold = Main.rand.Next(60 * 5, 60 * 8);
                    _hushEnded = false;
                    return true;
            }
            return false;
        }

        #endregion

        #region Затишье, колокол, чайки, мелочи

        private static void UpdateHush(Player player)
        {
            if (_hushHold > 0)
            {
                SwampHush = Math.Max(SwampHush - HushFadePerTick, HushLevel);
                if (--_hushHold == 0)
                    EndHush(player);
                return;
            }
            SwampHush = Math.Min(SwampHush + HushRecoverPerTick, 1f);
        }

        // Тишину обрывает плюх в озере или крик вдали — а иногда ничто, звук просто возвращается
        private static void EndHush(Player player)
        {
            if (_hushEnded)
                return;
            _hushEnded = true;

            int roll = Main.rand.Next(5);
            if (roll < 3)
            {
                TideFishSchools.UnseenSwampSplash(player.Center, 25f, 45f);
            }
            else if (roll == 3)
            {
                Vector2 far = player.Center + new Vector2(Main.rand.NextFloat(-700f, 700f), Main.rand.NextFloat(-400f, -150f));
                SoundStyle cry = (Main.dayTime ? SoundID.Bird : SoundID.Owl) with { Volume = 0.55f, Pitch = -0.2f, Type = SoundType.Ambient };
                SoundEngine.PlaySound(cry, far);
            }
        }

        private static void UpdateBell()
        {
            if (_bellStrikes <= 0 || --_bellTimer > 0)
                return;
            SoundEngine.PlaySound(Bell, _bellAt);
            _bellStrikes--;
            _bellTimer = BellGapTicks + Main.rand.Next(-10, 10);
        }

        private static void UpdateGulls()
        {
            if (_gullCries <= 0 || --_gullTimer2 > 0)
                return;
            SoundEngine.PlaySound(SoundID.Seagull with { Volume = 0.35f, PitchVariance = 0.15f, Type = SoundType.Ambient },
                _gullAt + Main.rand.NextVector2Circular(60f, 30f));
            _gullCries--;
            _gullTimer2 = Main.rand.Next(20, 70);
        }

        private static void UpdateSmallThings(Player player)
        {
            // При чудовище ни рыбы, ни чаек
            bool tide = TideAtmosphere.Presence > 0.5f && DeepBeast.Dread < 0.1f;
            bool swamp = SwampAtmosphere.Presence > 0.5f && SwampAtmosphere.AboveWater > 0.5f;

            if (tide && --_tideJumpTimer <= 0)
            {
                _tideJumpTimer = Main.rand.Next(TideJumpMinTicks, TideJumpMaxTicks) * (Main.dayTime ? 1 : 2);
                TideFishSchools.TryJumpTide();
            }

            // В затишье рыба не прыгает: тишина должна быть тишиной
            if (swamp && _hushHold == 0 && --_swampJumpTimer <= 0)
            {
                _swampJumpTimer = Main.rand.Next(SwampJumpMinTicks, SwampJumpMaxTicks);
                TideFishSchools.TryJumpSwamp();
            }

            // Чайки: днём, без дождя, над берегом и морем биома
            float aboveSea = NobodysShoreWorldData.WaterTopY - player.Center.Y / 16f;
            bool shore = tide && TideAtmosphere.Submersion < 0.5f && aboveSea > -2f && aboveSea < GullNearWaterTiles;
            if (shore && Main.dayTime && !Main.raining && --_gullTimer <= 0)
            {
                _gullTimer = Main.rand.Next(GullMinTicks, GullMaxTicks);
                _gullCries = Main.rand.Next(1, 4);
                _gullTimer2 = 1;
                float seaward = -NobodysShoreWorldData.InlandDir;
                _gullAt = new Vector2(player.Center.X + seaward * Main.rand.NextFloat(200f, 700f),
                    (NobodysShoreWorldData.WaterTopY - Main.rand.NextFloat(12f, 26f)) * 16f);
            }
        }

        #endregion
    }
}
