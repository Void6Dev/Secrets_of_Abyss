using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.ID;

namespace SoADev.Common.Utils
{
    // Песня Подозрительно выглядящей флейты: «В пещере горного короля» Грига (1875, общественное достояние),
    // наше переложение в ля минор. Крадётся, с каждым тактом быстрее, под конец несётся сломя голову —
    // два удара, и все летят за борт.
    //
    // Каждая нота — снаряд SuspiciousNote с номером ноты, и под неё он же отстукивает бит и бас (Beat):
    // поэтому слышат все, и песня смолкает вместе с флейтой. Бас записан скриптом
    // (Docs/art_sources/SuspiciousFlute/song.py; он же сводит пробу, читая ноты прямо отсюда),
    // барабаны — ванильная ударная установка
    public static class SuspiciousSong
    {
        private const int BarBeats = 4;
        private const int BarEighths = 8;

        private const float BassVolume = 0.4f;
        private const float KickVolume = 0.36f;
        private const float SnareVolume = 0.34f;
        private const float HatVolume = 0.17f;

        // Полутон от ля первой октавы, длительность и начало от начала песни в тиках, основной тон аккорда
        public readonly record struct Note(int Semitone, int Ticks, int Start, int Root);

        // Такт темы: полутоны с длительностью в восьмых и основные тоны двух его половин
        private readonly record struct Bar((int Semitone, int Eighths)[] Tune, int Left, int Right);

        // Бит на такт. Группа — четверть: четыре знака — шестнадцатые, три — триоль
        private readonly record struct Groove(string Kick, string Snare, string Hat);

        // Четыре такта со своей скоростью: сколько тиков длится восьмая в каждом
        private readonly record struct Section(Bar[] Bars, int[] Eighth, Groove Groove);

        private static readonly Bar[] Minor =
        [
            new([(0, 1), (2, 1), (3, 1), (5, 1), (7, 1), (3, 1), (7, 2)], 0, 0),
            new([(6, 1), (2, 1), (6, 2), (5, 1), (1, 1), (5, 2)], 2, 1),
            new([(0, 1), (2, 1), (3, 1), (5, 1), (7, 1), (3, 1), (7, 1), (12, 1)], 0, 0),
            new([(10, 1), (7, 1), (3, 1), (7, 1), (10, 4)], 3, 3),
        ];

        private static readonly Bar[] Major =
        [
            new([(7, 1), (9, 1), (11, 1), (12, 1), (14, 1), (11, 1), (14, 2)], -5, -5),
            new([(15, 1), (11, 1), (15, 2), (14, 1), (11, 1), (14, 2)], -4, -5),
            new([(7, 1), (9, 1), (11, 1), (12, 1), (14, 1), (11, 1), (14, 2)], -5, -5),
            new([(15, 1), (11, 1), (15, 2), (14, 4)], -4, -5),
        ];

        private static readonly Bar[] Stabs =
        [
            new([(12, 1), (12, 3), (12, 1), (12, 3)], 0, 0),
            new([(12, 1), (12, 3), (11, 1), (11, 3)], 0, -5),
        ];

        private static readonly Bar[] Overboard =
        [
            new([(12, 1), (10, 1), (8, 1), (7, 1), (5, 1), (3, 1), (2, 1), (-1, 1)], -5, -5),
        ];

        private static readonly Bar[] Last =
        [
            new([(0, 8)], 0, 0),
        ];

        private static readonly Groove Sneak = new("x... .... x... ....", ".... .... .... ....", "..x. ..x. ..x. ..x.");
        private static readonly Groove Walk = new("x... ..x. ..x. ....", ".... .... x... ....", "x.x. x.x. x.x. xxx");
        private static readonly Groove March = new("x... ..x. x... ..x.", ".... x... .... x...", "x.x. x.x. x.x. xxx");
        private static readonly Groove Run = new("x... x... x... x...", ".... x... .... x.x.", "x.x. x.x. x.x. x.x.");
        private static readonly Groove Chase = new("x... x... x... x...", "..x. ..x. ..x. ..x.", "x.x. x.x. x.x. x.x.");
        private static readonly Groove Hits = new("x.x. .... x.x. ....", "x.x. .... x.x. ....", ".... .... .... ....");
        private static readonly Groove Roll = new("x... .... x... ....", "x.x. x.x. xxxx xxxx", ".... .... .... ....");
        private static readonly Groove Thud = new("x... .... .... ....", "x... .... .... ....", ".... .... .... ....");

        private static readonly Section[] Form =
        [
            new(Minor, [14, 14, 14, 14], Sneak),
            new(Major, [13, 13, 12, 12], Walk),
            new(Minor, [11, 11, 10, 10], March),
            new(Major, [9, 9, 8, 8], Run),
            new(Minor, [7, 7, 6, 6], Chase),
            new(Stabs, [8, 8], Hits),
            new(Overboard, [6], Roll),
            new(Last, [12], Thud),
        ];

        private static readonly Note[] Score;
        private static readonly bool[] Kick, Snare, Hat;
        private static readonly int[] Roots;   // основной тон на каждый тик
        private static readonly int[] Steps;   // которая по счёту восьмая идёт на каждый тик

        public static ReadOnlySpan<Note> Notes => Score;

        static SuspiciousSong()
        {
            int length = 0, count = 0;
            foreach (Section section in Form)
            {
                for (int bar = 0; bar < section.Bars.Length; bar++)
                {
                    length += section.Eighth[bar] * BarEighths;
                    count += section.Bars[bar].Tune.Length;
                }
            }

            Score = new Note[count];
            Kick = new bool[length];
            Snare = new bool[length];
            Hat = new bool[length];
            Roots = new int[length];
            Steps = new int[length];

            int start = 0, note = 0, eighths = 0;
            foreach (Section section in Form)
            {
                for (int bar = 0; bar < section.Bars.Length; bar++)
                {
                    Bar line = section.Bars[bar];
                    int eighth = section.Eighth[bar];
                    int ticks = eighth * BarEighths;
                    for (int t = 0; t < ticks; t++)
                    {
                        Roots[start + t] = t < ticks / 2 ? line.Left : line.Right;
                        Steps[start + t] = eighths + t / eighth;
                    }
                    Mark(Kick, section.Groove.Kick, start, eighth);
                    Mark(Snare, section.Groove.Snare, start, eighth);
                    Mark(Hat, section.Groove.Hat, start, eighth);

                    int at = start;
                    foreach ((int semitone, int eighthsLong) in line.Tune)
                    {
                        Score[note++] = new Note(semitone, eighthsLong * eighth, at, Roots[at]);
                        at += eighthsLong * eighth;
                    }
                    start += ticks;
                    eighths += BarEighths;
                }
            }
        }

        private static void Mark(bool[] hits, string pattern, int start, int eighth)
        {
            string[] beats = pattern.Split(' ');
            int beatTicks = eighth * BarEighths / BarBeats;
            for (int beat = 0; beat < beats.Length; beat++)
            {
                for (int i = 0; i < beats[beat].Length; i++)
                {
                    if (beats[beat][i] == 'x')
                        hits[start + beat * beatTicks + i * beatTicks / beats[beat].Length] = true;
                }
            }
        }

        // Шаг амогусов: по восьмым, быстрее вместе с песней
        public static int StepAt(int tick) => Steps[tick % Steps.Length];

        // Удары на этот тик песни; зовёт нота, пока она длится
        public static void Beat(int tick, Vector2 position)
        {
            if (Main.dedServ)
                return;

            if (Kick[tick])
            {
                Hit(SoundID.DrumKick, KickVolume, position);
                // Голос у баса один: новая нота обрывает прошлую
                SoundEngine.PlaySound(new SoundStyle("SoADev/Assets/Sounds/Keeper/SuspiciousBass")
                {
                    Volume = BassVolume,
                    Pitch = Roots[tick] / 12f,
                }, position);
            }
            if (Snare[tick])
                Hit(SoundID.DrumTamaSnare, SnareVolume, position);
            if (Hat[tick])
                Hit(SoundID.DrumClosedHiHat, HatVolume, position);
        }

        // У ванильных барабанов общий счёт голосов на всю установку: тарелка обрывала бы бочку
        private static void Hit(SoundStyle drum, float volume, Vector2 position)
            => SoundEngine.PlaySound(drum with { Identifier = null, MaxInstances = 3, Volume = volume }, position);
    }
}
