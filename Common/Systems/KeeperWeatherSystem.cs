using System;
using System.Collections.Generic;
using System.IO;
using Terraria;
using Terraria.GameContent.Creative;
using Terraria.GameContent.Events;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SoADev.Common.Systems
{
    // Прогноз Смотрительницы (тема «Прогноз погоды» в «Спросить»): говорит, что будет, а не что сейчас.
    //
    // Ванильная погода случайна в каждый тик, предсказать её нельзя. Поэтому сервер бросает её
    // заранее, на каждую половину суток (день / ночь): пойдёт ли дождь и когда, какой будет ветер, —
    // и в своё время сам это включает. Планов два, на текущую половину и на следующую: днём она
    // знает про ночь, ночью — про день. План лежит в мире, перезаход прогноза не меняет.
    //
    // Ветер распределён так же, как ванильный, но его большие смены приходятся на рассвет и закат.
    // Мелкие ванильные колебания остаются, пока не меняют сказанного (сила и сторона те же).
    // Ванильный случайный дождь тоже остаётся, поэтому «дождя не жду» иногда не сбывается.
    public class KeeperWeatherSystem : ModSystem
    {
        private const double DayLength = 54000.0;
        private const double NightLength = 32400.0;
        private const double Hour = 3600.0;
        private const double ShortestRain = Hour * 8;   // короче Main.StartRain не бывает
        private const float DayRainChance = 0.15f;
        private const float NightRainChance = 0.12f;
        private const float CalmWind = 0.12f;
        private const float StrongWindStays = 0.6f;
        private const float WindLimit = 0.8f;    // ванильный предел
        internal const float StrongWind = 0.4f;  // с этого ваниль включает музыку ветреного дня, а на море — шторм (TideStorm)

        private const string Loc = "Mods.SoADev.NPCs.LighthouseKeeper.Weather.";

        // Погода на половину суток
        private struct Plan
        {
            public double RainAt;   // начало дождя в единицах Main.time, -1 — без дождя
            public float Wind;      // Main.windSpeedTarget

            public static readonly Plan None = new() { RainAt = -1 };
        }

        private static Plan _current = Plan.None;
        private static Plan _next = Plan.None;
        private static bool _planned;
        private static bool _wasDay;

        // Ветер этой половины держим мы. Сменил кто-то другой (режим путешествия, чужой мод) — не спорим до следующей
        private static bool _windHeld;
        private static float _lastWind;
        private static int _lastWindCounter;

        public override void ClearWorld()
        {
            _current = _next = Plan.None;
            _planned = _windHeld = false;
            _wasDay = Main.dayTime;
        }

        public override void SaveWorldData(TagCompound tag)
        {
            if (!_planned)
                return;
            tag["day"] = _wasDay;
            tag["rain"] = _current.RainAt;
            tag["wind"] = _current.Wind;
            tag["nextRain"] = _next.RainAt;
            tag["nextWind"] = _next.Wind;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            if (!tag.ContainsKey("nextWind"))
                return;
            _wasDay = tag.GetBool("day");
            _current = new Plan { RainAt = tag.GetDouble("rain"), Wind = tag.GetFloat("wind") };
            _next = new Plan { RainAt = tag.GetDouble("nextRain"), Wind = tag.GetFloat("nextWind") };
            _planned = true;
            HoldWind(SameWind(Main.windSpeedTarget, _current.Wind) == Main.windSpeedTarget);
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.Write(_current.RainAt);
            writer.Write(_next.RainAt);
            writer.Write(_next.Wind);
            writer.Write(Main.rainTime);
        }

        public override void NetReceive(BinaryReader reader)
        {
            _current.RainAt = reader.ReadDouble();
            _next.RainAt = reader.ReadDouble();
            _next.Wind = reader.ReadSingle();
            Main.rainTime = reader.ReadDouble();   // ваниль длину дождя клиентам не шлёт
        }

        // Между пакетами клиент отсчитывает дождь сам, по тем же правилам, что сервер в Main.UpdateTime
        public override void PostUpdateTime()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient && Main.raining
                && !CreativePowerManager.Instance.GetPower<CreativePowers.FreezeRainPower>().Enabled)
                Main.rainTime = Math.Max(0.0, Main.rainTime - Main.desiredWorldEventsUpdateRate);
        }

        public override void PostUpdateWorld()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            bool changed = false;
            if (!_planned)
            {
                // Новый мир или мир без плана: дождь — от «сейчас» до конца половины, ветер — какой есть
                _planned = true;
                _wasDay = Main.dayTime;
                _current = new Plan { RainAt = RollRain(Main.dayTime, Main.time), Wind = Main.windSpeedTarget };
                _next = Roll(!Main.dayTime);
                HoldWind(true);
                changed = true;
            }
            else if (Main.dayTime != _wasDay)
            {
                _wasDay = Main.dayTime;
                _current = _next;
                _next = Roll(!Main.dayTime);
                if (WindAllowed())
                {
                    Main.windSpeedTarget = _current.Wind;
                    HoldWind(true);
                }
                changed = true;
            }
            else
                changed = KeepWind();

            if (_current.RainAt >= 0 && Main.time >= _current.RainAt)
            {
                _current.RainAt = -1;
                changed = true;
                if (!Main.raining && RainAllowed())
                {
                    Main.StartRain();
                    Main.SyncRain();
                }
            }

            if (changed && Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.WorldData);
        }

        // Погода на половину суток, которая придёт после текущей
        private static Plan Roll(bool day) => new() { RainAt = RollRain(day, 0), Wind = RollWind(_current.Wind) };

        private static double RollRain(bool day, double from)
        {
            double length = day ? DayLength : NightLength;
            if (Main.rand.NextFloat() >= (day ? DayRainChance : NightRainChance))
                return -1;
            double start = Math.Max(from + Hour * 0.5, length * 0.1);
            double end = length * 0.9;
            return start < end ? start + Main.rand.NextDouble() * (end - start) : -1;
        }

        // Броски те же, что у большой смены ветра в Main.UpdateWeather. Сильный ветер там держится дольше
        // обычного, поэтому и здесь он чаще остаётся на следующую половину: сильного столько же, сколько в ванили
        private static float RollWind(float before)
        {
            if (Math.Abs(before) >= StrongWind && Main.rand.NextFloat() < StrongWindStays)
                return before;
            int most = Main.rand.Next(30) < 13 ? (Main.rand.NextBool() ? 0 : 200) : Main.rand.Next(20) < 13 ? 400 : 850;
            return Math.Clamp(Main.rand.Next(-most, most + 1) * 0.001f, -WindLimit, WindLimit);
        }

        private static bool RainAllowed() =>
            !Main.slimeRain && !LanternNight.LanternsUp && !LanternNight.NextNightIsLanternNight
            && !CreativePowerManager.Instance.GetPower<CreativePowers.FreezeRainPower>().Enabled;

        private static bool WindAllowed() =>
            !LanternNight.LanternsUp
            && !CreativePowerManager.Instance.GetPower<CreativePowers.FreezeWindDirectionAndStrength>().Enabled;

        private static void HoldWind(bool held)
        {
            _windHeld = held;
            _lastWind = Main.windSpeedTarget;
            _lastWindCounter = Main.windCounter;
        }

        // Ваниль двигает ветер, когда дотикает windCounter, и тут же заводит его заново: по этому её шаг
        // и отличаем от чужого. Возвращает true, если ветер пришлось поправить
        private static bool KeepWind()
        {
            if (!_windHeld)
                return false;

            bool corrected = false;
            if (Main.windSpeedTarget != _lastWind)
            {
                bool vanillaStep = Main.windCounter > _lastWindCounter;
                if (vanillaStep)
                {
                    float wind = SameWind(Main.windSpeedTarget, _current.Wind);
                    corrected = wind != Main.windSpeedTarget;
                    Main.windSpeedTarget = wind;
                }
                _windHeld = vanillaStep;
            }

            // Большие смены ветра теперь наши: до ванильной счётчик не доходит
            if (_windHeld)
                Main.extremeWindCounter = Math.Max(Main.extremeWindCounter, 2);
            HoldWind(_windHeld);
            return corrected;
        }

        // Ветер wind, подогнанный под обещанный: та же сила (тихо / ветер / сильный) и та же сторона
        private static float SameWind(float wind, float promised)
        {
            float strength = Math.Abs(promised);
            if (strength < CalmWind)
                return Math.Clamp(wind, -CalmWind + 0.01f, CalmWind - 0.01f);
            float along = wind * Math.Sign(promised);
            return Math.Sign(promised) * (strength < StrongWind
                ? Math.Clamp(along, CalmWind, StrongWind - 0.01f)
                : Math.Clamp(along, StrongWind, WindLimit));
        }

        // ---------- прогноз ----------

        private static string Line(string key) => Language.GetTextValue(Loc + key);

        // Час суток (0..24) для момента «секунд от начала текущего дня» — дня, начавшегося в 4:30
        private static double ClockAt(double sinceDawn) => (4.5 + sinceDawn / Hour) % 24.0;

        private static string Bucket(double sinceDawn) => ClockAt(sinceDawn) switch
        {
            >= 4.5 and < 9 => "Morning",
            >= 9 and < 14 => "Midday",
            >= 14 and < 19.5 => "Evening",
            >= 19.5 => "Night",
            _ => "BeforeDawn"
        };

        // seaSide: -1 — море слева от маяка, 1 — справа
        public static string Forecast(int seaSide)
        {
            if (Main.bloodMoon)
                return Line("BloodMoon");

            // Всё в секундах от рассвета этих суток
            double now = Main.dayTime ? Main.time : DayLength + Main.time;
            double turn = Main.dayTime ? DayLength : DayLength + NightLength;   // смена половины, а с ней и ветра
            string When(double at) => at - now < Hour ? "Soon" : Bucket(at);

            double rainFrom = -1, rainTo = -1;
            if (Main.raining)
            {
                rainFrom = now;
                rainTo = now + Main.rainTime;
            }
            else if (_current.RainAt >= 0 || _next.RainAt >= 0)
            {
                rainFrom = _current.RainAt >= 0 ? now - Main.time + _current.RainAt : turn + _next.RainAt;
                rainTo = rainFrom + ShortestRain;
            }

            // Шторм — дождь и сильный ветер сразу (TideStorm). Тот, что уже идёт, не объявляем
            bool strongNow = Math.Abs(Main.windSpeedTarget) >= StrongWind;
            bool strongNext = Math.Abs(_next.Wind) >= StrongWind;
            bool stormNow = Main.raining && strongNow;
            double stormFrom = -1;
            if (!stormNow && rainFrom >= 0)
            {
                if (strongNow && rainFrom < turn)
                    stormFrom = rainFrom;
                else if (strongNext && rainTo > turn)
                    stormFrom = Math.Max(rainFrom, turn);
            }

            var parts = new List<string>();
            if (Main.raining)
                parts.Add(Line("RainEnds." + (Main.rainTime > 86400.0 ? "Long" : Main.rainTime < Hour * 0.5 ? "Soon" : Bucket(rainTo))));
            else if (rainFrom < 0)
                parts.Add(Line("NoRain"));
            else if (stormFrom < 0 || When(stormFrom) != When(rainFrom))
                parts.Add(Line("RainStarts." + When(rainFrom)));

            if (stormFrom >= 0)
                parts.Add(Line("Storm." + When(stormFrom)));

            // Шторм следующей половины уже сказал и про её ветер
            if (stormFrom < turn)
            {
                string half = Main.dayTime ? "Wind.Night." : "Wind.Day.";
                bool fromSea = Math.Sign(_next.Wind) == -seaSide;
                parts.Add(Line(half + (Math.Abs(_next.Wind) < CalmWind ? "Calm" : (strongNext ? "Strong" : "") + (fromSea ? "FromSea" : "FromShore"))));
            }

            // Фаза меняется на рассвете, так что днём это уже луна грядущей ночи
            if (Main.dayTime && Main.moonPhase == 0)
                parts.Add(Line("Moon.Full"));
            else if (Main.dayTime && Main.moonPhase == 4)
                parts.Add(Line("Moon.New"));

            // Не в шторм и не под самый конец дождя
            if (rainTo - now > Hour * 0.5 && !stormNow && stormFrom < 0)
                parts.Add(Line("FishRain"));

            return Join(parts);
        }

        // Строки в Localization могут быть и без точки на конце: между ними она всё равно нужна
        private static string Join(List<string> parts)
        {
            for (int i = 0; i < parts.Count - 1; i++)
                if (parts[i].Length > 0 && char.IsLetterOrDigit(parts[i][^1]))
                    parts[i] += ".";
            return string.Join(" ", parts);
        }
    }
}
