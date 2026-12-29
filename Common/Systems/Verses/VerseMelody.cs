using System;

namespace SoADev.Common.Systems.Verses
{
    // Куплет, который в Чёрном лесу разобрали на строки четыре раковины: продолжение колыбельной,
    // начало которой помнит Смотрительница (KeeperLullabySystem). Тот же ля минор: полутон от ля
    // первой октавы и длительность в тиках. Ниже -4 писать нельзя: раковины поют октавой ниже,
    // а записи флейты (FluteVoice) дальше вниз не тянутся
    public static class VerseMelody
    {
        public readonly record struct Note(int Semitone, int Ticks);

        // Строка раковины — номер её испытания (VerseTrial)
        private static readonly Note[][] Lines =
        [
            [new(7, 24), new(8, 24), new(10, 48), new(7, 24), new(5, 24), new(3, 60)],
            [new(5, 24), new(7, 24), new(8, 48), new(5, 24), new(2, 72)],
            [new(3, 24), new(5, 24), new(7, 24), new(10, 24), new(8, 48), new(7, 24), new(5, 60)],
            [new(3, 24), new(2, 24), new(-2, 48), new(2, 24), new(0, 96)],
        ];

        private static readonly Note[] Verse = [.. Lines[0], .. Lines[1], .. Lines[2], .. Lines[3]];

        public static ReadOnlySpan<Note> Line(VerseTrial trial) => Lines[(int)trial];

        // Весь куплет подряд: его играют на флейте у алтаря
        public static ReadOnlySpan<Note> Whole => Verse;
    }
}
