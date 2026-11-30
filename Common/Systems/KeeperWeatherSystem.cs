using System;
using System.Collections.Generic;
using System.IO;
using Terraria;
using Terraria.GameContent.Creative;
using Terraria.GameContent.Events;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;

namespace SoA.Common.Systems
{
    // Прогноз Смотрительницы (тема «Погода» в «Расспросить»).
    //
    // Ванильный дождь начинается случайно в любой тик, предсказать его нельзя. Поэтому у неё
    // свой план: на каждую половину суток (день / ночь) сервер заранее бросает, пойдёт ли
    // дождь и когда, и в это время сам его начинает. Планов два — на текущую половину и на
    // следующую, так что вечером она знает про ночь, а ночью про утро. Ванильный случайный дождь
    // остаётся как был, поэтому «дождя не вижу» иногда не сбывается — она так и говорит.
    //
    // Остальное она читает с того, что есть: сколько осталось идти дождю (Main.rainTime),
    // ветер (Main.windSpeedTarget, с моря или с берега), фазу луны на эту ночь.
    public class KeeperWeatherSystem : ModSystem
    {
        private const double DayLength = 54000.0;
        private const double NightLength = 32400.0;
        private const double Hour = 3600.0;
        private const float DayRainChance = 0.15f;
        private const float NightRainChance = 0.12f;
        private const float CalmWind = 0.12f;
        private const float StrongWind = 0.4f;   // с этого ваниль включает музыку ветреного дня

        private const string Loc = "Mods.SoA.NPCs.LighthouseKeeper.Weather.";

        // Время начала дождя в своей половине суток (в единицах Main.time), -1 — без дождя
        private static double _currentRainAt = -1;
        private static double _nextRainAt = -1;
        private static bool _planned;
        private static bool _wasDay;

        public override void ClearWorld()
        {
            _currentRainAt = _nextRainAt = -1;
            _planned = false;
            _wasDay = Main.dayTime;
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.Write(_currentRainAt);
            writer.Write(_nextRainAt);
        }

        public override void NetReceive(BinaryReader reader)
        {
            _currentRainAt = reader.ReadDouble();
            _nextRainAt = reader.ReadDouble();
        }

        public override void PostUpdateWorld()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            bool changed = false;
            if (!_planned)
            {
                // Мир только загружен: текущая половина — от «сейчас» до её конца
                _planned = true;
                _wasDay = Main.dayTime;
                _currentRainAt = Roll(Main.dayTime, Main.time);
                _nextRainAt = Roll(!Main.dayTime, 0);
                changed = true;
            }
            else if (Main.dayTime != _wasDay)
            {
                _wasDay = Main.dayTime;
                _currentRainAt = _nextRainAt;
                _nextRainAt = Roll(!Main.dayTime, 0);
                changed = true;
            }

            if (_currentRainAt >= 0 && Main.time >= _currentRainAt)
            {
                _currentRainAt = -1;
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

        private static double Roll(bool day, double from)
        {
            double length = day ? DayLength : NightLength;
            if (Main.rand.NextFloat() >= (day ? DayRainChance : NightRainChance))
                return -1;
            double start = Math.Max(from + Hour * 0.5, length * 0.1);
            double end = length * 0.9;
            return start < end ? start + Main.rand.NextDouble() * (end - start) : -1;
        }

        private static bool RainAllowed() =>
            !Main.slimeRain && !LanternNight.LanternsUp && !LanternNight.NextNightIsLanternNight
            && !CreativePowerManager.Instance.GetPower<CreativePowers.FreezeRainPower>().Enabled;

        // ---------- прогноз ----------

        private static string Line(string key) => Language.GetTextValue(Loc + key);

        // Час суток (0..24) для момента «секунд от начала текущего дня» — дня, начавшегося в 4:30
        private static double ClockAt(double sinceDawn) => (4.5 + sinceDawn / Hour) % 24.0;

        private static double NowSinceDawn => Main.dayTime ? Main.time : DayLength + Main.time;

        private static string Bucket(double clock) => clock switch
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

            var parts = new List<string>();
            float wind = Main.windSpeedTarget;
            bool strong = Math.Abs(wind) >= StrongWind;

            if (Main.raining)
            {
                double left = Main.rainTime;
                if (strong)
                    parts.Add(Line("Storm"));
                if (left > 86400.0)
                    parts.Add(Line("RainEnds.Long"));
                else if (left < Hour * 0.5)
                    parts.Add(Line("RainEnds.Soon"));
                else
                    parts.Add(Line("RainEnds." + Bucket(ClockAt(NowSinceDawn + left))));
            }
            else
            {
                double startSinceDawn = -1;
                if (_currentRainAt >= 0)
                    startSinceDawn = (Main.dayTime ? 0 : DayLength) + _currentRainAt;
                else if (_nextRainAt >= 0)
                    startSinceDawn = (Main.dayTime ? DayLength : DayLength + NightLength) + _nextRainAt;

                if (startSinceDawn < 0)
                    parts.Add(Line("NoRain"));
                else if (startSinceDawn - NowSinceDawn < Hour)
                    parts.Add(Line("RainStarts.Soon"));
                else
                    parts.Add(Line("RainStarts." + Bucket(ClockAt(startSinceDawn))));
            }

            if (!Main.raining || !strong)
            {
                if (Math.Abs(wind) < CalmWind)
                    parts.Add(Line("Wind.Calm"));
                else
                {
                    bool fromSea = Math.Sign(wind) == -seaSide;
                    parts.Add(Line("Wind." + (strong ? "Strong" : "") + (fromSea ? "FromSea" : "FromShore")));
                }
            }

            // Про луну — к вечеру и ночью. Фаза меняется на рассвете, так что днём это уже фаза грядущей ночи
            bool evening = !Main.dayTime || Main.time > DayLength - Hour * 4;
            if (evening && Main.moonPhase == 0)
                parts.Add(Line("Moon.Full"));
            else if (evening && Main.moonPhase == 4)
                parts.Add(Line("Moon.New"));

            if (Main.raining || _currentRainAt >= 0)
                parts.Add(Line("FishRain"));

            return string.Join(" ", parts);
        }
    }
}
