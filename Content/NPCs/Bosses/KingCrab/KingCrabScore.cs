using System;
using System.Collections.Generic;
using System.IO;
using NVorbis;
using SoADev.Common.Audio;

namespace SoADev.Content.NPCs.Bosses.KingCrab
{
    // Песня Короля-краба, «Погоня»: одна дорожка, внутри — петли фаз и связки между ними (карта — в тегах .ogg).
    // Каждая смена привязана к событию сцены (Play): связка бьёт ровно в него, новая часть вступает сразу за связкой.
    //   Старая часть обрывается на последней доле перед событием, от неё остаётся эхо. Смену фазы и борьбу за корону
    //   король сам придерживает до тактовой черты (King_crab.Song.cs), поэтому там зазора нет вовсе.
    //   Узнала поздно (мультиплеер, вход посреди боя) — обрывает сразу и подхватывает новое с того места, где идёт сцена.
    // Чтение, петли и эхо — PartedSong; об игре здесь ничего. Ноты, сборка файла и стенд — Docs/art_sources/KingCrabMusic.
    internal sealed class KingCrabScore : PartedSong
    {
        internal enum Cue { None, Crawl, Arrive, Shore, Court, Storm, CrownWar, Death }

        private const int Tick = Rate / 60;
        private const int Slack = 6 * Tick;             // доля чуть позже события — тоже его доля: клиент и сервер считают по-своему
        private const int Late = 2 * Tick;

        // Где песня по тикам, без звука: этим живут сервер и выключенная музыка
        internal sealed class Map
        {
            private readonly Dictionary<string, Part> _parts;

            internal Map(byte[] ogg)
            {
                using var reader = new VorbisReader(new MemoryStream(ogg, writable: false), true);
                _parts = ReadParts(reader);
            }

            // Кадров до тактовой черты; since — сколько прошло с события, на котором началась часть cue
            internal long ToBar(Cue cue, long since, int bars)
            {
                Part part = _parts[Name(cue)], link = Link(_parts, cue);
                long at = part.Wrap(part.At(part.LandBeat) + since - (link == null ? 0 : Length(link)));
                return part.PhraseFrom(at, bars) - at;
            }
        }

        internal Cue Now { get; private set; }

        internal KingCrabScore(byte[] ogg) : base(ogg)
        {
        }

        internal override void Reset()
        {
            base.Reset();
            Now = Cue.None;
        }

        private static string Name(Cue cue) => cue.ToString().ToUpperInvariant();

        private static Part Link(Dictionary<string, Part> parts, Cue cue) => cue switch
        {
            Cue.Shore => parts["TOSHORE"],              // рёв
            Cue.Court => parts["TOCOURT"],              // смена фазы, 130 тиков
            Cue.Storm => parts["TOSTORM"],              // король вырвался из-под песка
            Cue.CrownWar => parts["CROWNCALL"],         // 210 тиков до молнии
            _ => null,
        };

        private static long Length(Part link) => link.At(link.LandBeat) - link.Start;

        // Событие, с которого начинается часть, случилось since кадров назад (меньше нуля — случится);
        // queued кадров отдано, но ещё не прозвучало
        internal void Play(Cue cue, long since, long queued)
        {
            if (cue == Now || cue == Cue.None)
                return;
            Now = cue;
            Part part = _parts[Name(cue)], link = Link(_parts, cue);
            long due = Head - queued - since;
            // Ход под песком — просто с начала; подъём короны — сразу: на событие приходится не первая его доля, а выход наружу
            long cut = Cut(cue is Cue.Crawl or Cue.Arrive ? Head : due);
            if (cue == Cue.Crawl)
            {
                Start(part, part.Start, cut);
                _settled = cut;
                return;
            }

            long land = due;
            if (link != null)
            {
                Enter(link, due, due, true);
                land += Length(link);
            }
            else if (cue == Cue.Death && due < Head - Late)
                Enter(_parts["TODEATH"], cut, cut, true);   // не предупредили: удар всё равно слышен
            Enter(part, land - (part.At(part.LandBeat) - part.Start), land, false);
            _settled = Math.Max(land, cut);
        }

        // Часть, начало которой приходится на кадр from: опоздавшая вступает с середины
        private void Enter(Part part, long from, long land, bool isLink)
        {
            Voice voice = null;
            long pos = part.Start + Math.Max(0, Head - from);
            if (part.Loop >= 0 && pos >= part.Loop)
            {
                // Вошёл в игру посреди части: с петли, но по той же сетке тактов
                double bar = part.Beat * part.Grid[0].Bar;
                voice = Start(part, part.Loop, land + (long)Math.Round(Math.Ceiling((Head - land) / bar) * bar));
            }
            else if (pos < part.End)
                voice = Start(part, pos, Math.Max(Head, from));
            if (voice != null)
                voice.Link = isLink;
        }

        // Обрывает всё, что звучит, на последней доле перед событием due
        private long Cut(long due)
        {
            Voice main = Sounding();
            long cut = Math.Max(Head, due);
            if (main != null && due > Head)
            {
                long at = main.Part.Wrap(main.Pos + due + Slack - Head);
                cut = Math.Clamp(due + Slack - (at - main.Part.BeatBefore(at)), Head, due);
            }
            CutAt(cut);
            return cut;
        }
    }
}
