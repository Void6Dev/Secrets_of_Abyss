using System;
using Terraria;
using Terraria.Audio;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Common.Systems.Verses;

namespace SoADev.Common.Players
{
    // Проснувшаяся раковина Чёрного леса даёт воздух: рядом с ней дыхание быстро восстанавливается. Молчунья,
    // пока змей осаждает её укрытие, пускает пузыри и захлопнутая. Остальной воздух леса — большие пузыри пузырниц
    // (AirBubbles). Дышит только свой игрок: запас воздуха ведёт его клиент
    public class VerseAirPlayer : ModPlayer
    {
        private const float RangePx = 9f * 16f, BesiegedRangePx = 17f * 16f;    // в осаду — на всё укрытие
        private const int BreathPerTick = 2;           // полный запас — за полторы-две секунды
        private const int SoundEvery = 26;

        private int _soundTimer;

        public override void PostUpdate()
        {
            _soundTimer = Math.Max(0, _soundTimer - 1);
            if (Player.whoAmI != Main.myPlayer || Player.dead || !Player.wet || Player.breath >= Player.breathMax || !NearAiryShell())
                return;

            PlayerAir.Give(Player, BreathPerTick);
            if (_soundTimer > 0)
                return;
            _soundTimer = SoundEvery;
            SoundEngine.PlaySound(SoundID.Item85 with { Pitch = 0.2f, Volume = 0.35f }, Player.Center);
        }

        private bool NearAiryShell()
        {
            for (int i = 0; i < VerseSystem.Shells.Count; i++)
            {
                bool besieged = SilenceTrial.Besieged && VerseSystem.Shells[i].Trial == VerseTrial.Silence;
                if ((besieged || VerseSystem.IsAwake(i)) && Player.WithinRange(VerseSystem.Shells[i].Center, besieged ? BesiegedRangePx : RangePx))
                    return true;
            }
            return false;
        }
    }
}
