using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;

namespace SoADev.Common.Utils
{
    // Голоса флейт: Тростниковой у игрока (Pipe) и той, которой отвечает Смотрительница (Reply). Ею же, октавой
    // ниже, поют раковины Чёрного леса. Записаны ноты через пять полутонов, остальные — ближайшая
    // из них со сдвигом (Docs/art_sources/KeeperShop/sound.py: Pipe, Reply)
    public static class FluteVoice
    {
        public const string Pipe = "FlutePipe";
        public const string Reply = "FluteReply";
        public const int Octave = 12;

        // Полутоны записей от ля первой октавы
        private static readonly int[] Recorded = { -4, 1, 6, 11 };

        // tune — имя мелодии: её ноты сменяют друг друга, звучат не больше двух сразу. Без имени тянутся свободно
        public static void Play(string voice, int semitone, float volume, Vector2 position, string tune = null)
        {
            if (Main.dedServ)
                return;

            int nearest = 0;
            for (int i = 1; i < Recorded.Length; i++)
            {
                if (Math.Abs(Recorded[i] - semitone) < Math.Abs(Recorded[nearest] - semitone))
                    nearest = i;
            }
            SoundEngine.PlaySound(new SoundStyle("SoADev/Assets/Sounds/Keeper/" + voice + (nearest + 1))
            {
                Volume = volume,
                Pitch = (semitone - Recorded[nearest]) / (float)Octave,
                Identifier = tune,
                MaxInstances = tune == null ? 4 : 2,
            }, position);
        }
    }
}
