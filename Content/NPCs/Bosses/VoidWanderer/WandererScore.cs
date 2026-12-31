using System;
using System.Collections.Generic;
using System.IO;
using NVorbis;
using SoADev.Common.Audio;

namespace SoADev.Content.NPCs.Bosses
{
    // Песня Пустотного скитальца целиком: одна дорожка, внутри — части боя и связки между ними (карта — в тегах .ogg).
    // О смене узнаёт заранее, и босс сам начинает её на границе фразы (PhraseAfter). Смена части:
    //   1) старая доигрывает до ближайшей тактовой черты (вознесение — до половины такта, конец — до доли), а последний
    //      такт уходит под подводку связки: тише и глуше. Узнала поздно — подводка короче, без предупреждения — её нет;
    //   2) на черте — удар связки, а от старой остаётся только эхо (Echo);
    //   3) новая вступает исподтишка заранее, чтобы её сильная доля пришлась на событие сцены (Turn.Land).
    //      Дороге после вознесения события не нужно: связка ровно в такт, и за ней сразу тема.
    // Приговор (Slain, Spared) решает игрок, узнать о нём заранее нельзя: ожидание обрывается без связки, остаётся одно эхо.
    // Чтение, петли и эхо — PartedSong; об игре здесь ничего: файл собирает и проверочный стенд.
    // Ноты, сборка файла и стенд — Docs/art_sources/WandererMusic.
    internal sealed class WandererScore : PartedSong
    {
        internal enum Cue { None, Road, Sack, Ascent, Farewell, Slain, Spared }

        private const int PhraseBars = 2;
        private const int Near = 20 * Rate / 60;        // черта на столько раньше события — ещё его черта (сервер считает песню по тикам)

        // Карта песни без звука: где она будет через сколько-то кадров после смены части. По ней живут сервер и выключенная музыка
        internal sealed class Map
        {
            private readonly Dictionary<string, Part> _parts;

            internal Map(byte[] ogg)
            {
                using var reader = new VorbisReader(new MemoryStream(ogg, writable: false), true);
                _parts = ReadParts(reader);
            }

            // Кадров от from до начала фразы; from — кадров с начала части cue, again — дорога вторая, с темы
            internal long ToPhrase(Cue cue, bool again, long from, int bars)
            {
                Part part = _parts[cue.ToString().ToUpperInvariant()];
                Turn turn = To(cue);
                long at = part.Start + from;
                if (cue == Cue.Road && again)
                    at = part.At(part.EnterBeat) + from - (long)(_parts[turn.Link].LandBeat * _parts[turn.Link].Beat);
                else if (cue != Cue.Road)
                    at = part.At(part.LandBeat) + from - turn.Land * (Rate / 60);
                at = part.Wrap(at);
                return part.PhraseFrom(at, bars) - at;
            }
        }

        // Link — связка, null — без неё; Step — где можно оборвать старую; Land — тик события; Rest и Muffle — громкость и верх (Гц), с которыми она доходит до черты
        private readonly record struct Turn(string Link, double Step, int Land, float Rest, float Muffle);

        private static Turn To(Cue cue) => cue switch
        {
            Cue.Sack => new("TOSACK", 0, 248, 0.75f, 3000f),          // мешок раскрылся изнутри
            Cue.Ascent => new("TOASCENT", 2, 160, 0.95f, 12000f),      // первая ступень (LadderStart)
            Cue.Farewell => new("TOFAREWELL", 1, 170, 0.8f, 5000f),  // упал на землю (EndLand)
            Cue.Slain => new(null, 0.25, 0, 1f, 0f),
            Cue.Spared => new(null, 0.5, 40, 1f, 0f),                  // лицо на месте (SparedMeet)
            _ => new("TOROAD", 0, -1, 0.96f, 12000f),
        };

        internal Cue Now { get; private set; }

        internal WandererScore(byte[] ogg) : base(ogg)
        {
        }

        internal override void Reset()
        {
            base.Reset();
            Now = Cue.None;
        }

        // Часть боя сменилась since кадров назад (меньше нуля — сменится); queued кадров отдано, но ещё не прозвучало
        internal void Play(Cue cue, long since, long queued)
        {
            if (cue == Now || cue == Cue.None)
                return;
            bool first = Now == Cue.None, again = Now >= Cue.Farewell;
            Now = cue;
            Part part = _parts[cue.ToString().ToUpperInvariant()];
            long due = Head - queued - since;
            if (cue == Cue.Road && (first || again))    // новый бой — со вступления, даже если прошлый ещё доигрывает
            {
                _settled = CutAll(1, due);
                Start(part, part.Start, _settled);
                return;
            }

            Turn turn = To(cue);
            if (turn.Link == null)
            {
                _settled = CutAll(turn.Step, due);
                long at = Math.Min(part.Start + Math.Max(0, Head - due), part.End - 1);
                Start(part, at, Math.Max(Head, due));
                return;
            }
            Part link = _parts[turn.Link];
            long cut = CutAll(turn.Step, due);
            long lead = link.At(link.EnterBeat) - link.Start, late = Math.Max(0, Head - (cut - lead));
            LeaveBefore(cut, lead, turn.Rest, turn.Muffle);
            Start(link, link.Start + late, cut - lead + late).Link = true;
            if (turn.Land < 0)
            {
                long enter = cut + (long)Math.Round(link.LandBeat * link.Beat);
                Start(part, part.At(part.EnterBeat), enter);
                _settled = enter;
                return;
            }

            long land = due + turn.Land * (Rate / 60);
            long from = land - (part.At(part.LandBeat) - part.Start);
            if (land >= cut)
                Start(part, part.Start + Math.Max(0, Head - from), Math.Max(Head, from));
            else if (part.Loop < 0)
                Start(part, Math.Min(part.Start + cut - from, part.End - 1), cut);
            else
            {
                // Опоздал (вошёл в игру посреди части): сразу с петли, но по той же сетке тактов
                double phrase = part.Beat * part.Grid[0].Bar * PhraseBars;
                land += (long)Math.Round(Math.Ceiling((cut - land) / phrase) * phrase);
                Start(part, part.Loop, land);
            }
            _settled = Math.Max(land, cut);
        }

        // Обрывает всё, что звучит, на черте у события due (оно прошло — на ближайшей); что ещё не началось — снимает
        private long CutAll(double step, long due)
        {
            Voice main = Sounding();
            if (main == null)
                return Head;
            long cut = main.Cut;
            if (cut == Never)
            {
                long from = Math.Max(Head, due - Near), at = main.Part.Wrap(main.Pos + from - Head);
                cut = from + main.Part.CutFrom(at, step) - at;
            }
            CutAt(cut);
            return cut;
        }
    }
}
