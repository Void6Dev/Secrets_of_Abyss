using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NVorbis;

namespace SoA.Content.NPCs.Bosses
{
    // Песня Пустотного скитальца целиком: одна дорожка, внутри — части боя и связки между ними (карта — в тегах .ogg).
    // О смене узнаёт заранее, и босс сам начинает её на границе фразы (PhraseAfter). Смена части:
    //   1) старая доигрывает до ближайшей тактовой черты (вознесение — до половины такта, прощание — до доли);
    //   2) на черте — удар связки, а от старой остаётся только эхо (Echo);
    //   3) новая вступает исподтишка заранее, чтобы её сильная доля пришлась на событие сцены (Turn.Land).
    //      Дороге после мешка события не нужно: связка ровно в такт, и за ней сразу тема.
    // Время — в кадрах потока (44 100 в секунду). Об игре здесь ничего: файл собирает и проверочный стенд.
    // Ноты, сборка файла и стенд — Docs/art_sources/WandererMusic.
    internal sealed class WandererScore : IDisposable
    {
        internal enum Cue { None, Road, Sack, Ascent, Farewell }

        internal const int Rate = 44100;
        private const long Never = long.MaxValue;
        private const int FadeFrames = 160;             // 4 мс: чтобы срез не щёлкал
        private const int PhraseBars = 2;
        private const int Near = 20 * Rate / 60;        // черта на столько раньше события — ещё его черта (сервер считает песню по тикам)
        private const float Knee = 0.9f;                // выше — мягкое ограничение: две части вместе громче одной

        // Часть песни внутри файла
        private sealed class Part
        {
            internal long Start, Loop, End;             // Loop < 0 — без петли
            internal double Beat;                       // кадров в доле
            internal double LandBeat, EnterBeat;
            internal (double From, double Bar)[] Grid;

            internal long At(double beat) => Start + (long)Math.Round(beat * Beat);

            // Ближайшее место не раньше at, где её можно оборвать. step — долей; 0 — только на тактовой черте
            internal long CutFrom(long at, double step)
            {
                double now = (at - Start) / Beat - 1e-6;
                for (int i = Grid.Length - 1; i >= 0; i--)
                {
                    (double from, double bar) = Grid[i];
                    if (now < from && i > 0)
                        continue;
                    double till = i + 1 < Grid.Length ? Grid[i + 1].From : double.MaxValue;
                    double line = from + Math.Floor((now - from) / bar) * bar;
                    double cut = line + bar;
                    for (double b = line; step > 0 && b < cut; b += step)
                    {
                        if (b >= now)
                        {
                            cut = b;
                            break;
                        }
                    }
                    if (line >= now)
                        cut = line;
                    return Math.Min(At(Math.Min(cut, till)), End);
                }
                return End;
            }

            // Ближайшее начало фразы не раньше at; может лежать и за концом петли. Фразы идут от посадки, а после смены
            // размера — от неё; петля кратна фразе
            internal long PhraseFrom(long at, int bars)
            {
                double now = (at - Start) / Beat - 1e-6;
                int i = Grid.Length - 1;
                while (i > 0 && now < Grid[i].From)
                    i--;
                double from = i == 0 ? LandBeat : Grid[i].From, span = Grid[i].Bar * bars;
                double line = from + Math.Ceiling((now - from) / span) * span;
                return At(i + 1 < Grid.Length ? Math.Min(line, Grid[i + 1].From) : line);
            }

            internal long Wrap(long at) => Loop >= 0 && at >= End ? Loop + (at - End) % (End - Loop) : at;
        }

        // Карта песни без звука: где она будет через сколько-то кадров после смены части. По ней живут сервер и выключенная музыка
        internal sealed class Map
        {
            private readonly Dictionary<string, Part> _parts;

            internal Map(byte[] ogg)
            {
                using var reader = new VorbisReader(new MemoryStream(ogg, writable: false), true);
                _parts = ReadParts(reader);
            }

            // Кадров от from до начала фразы; from — кадров с начала части cue, again — дорога после мешка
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

        private sealed class Voice
        {
            internal VorbisReader Reader;
            internal Part Part;
            internal long From;                         // кадр потока, с которого звучит
            internal long Cut = Never;                  // кадр потока, на котором обрывается
            internal long Pos;                          // кадр файла, который прочтёт следующим
            internal bool Link;                         // связка: отзвучит сама
        }

        private readonly record struct Turn(string Link, double Step, int Land);

        private static Turn To(Cue cue) => cue switch
        {
            Cue.Sack => new("TOSACK", 0, 248),          // мешок раскрылся изнутри
            Cue.Ascent => new("TOASCENT", 2, 160),      // первая ступень (LadderStart)
            Cue.Farewell => new("TOFAREWELL", 1, 170),  // врата (FarewellGate)
            _ => new("TOROAD", 0, -1),
        };

        private readonly byte[] _file;
        private readonly Dictionary<string, Part> _parts;
        private readonly Stack<VorbisReader> _idle = new();
        private readonly List<Voice> _voices = new();
        private readonly Echo _echo = new();
        private readonly float[] _scratch = new float[4096];
        private long _echoFrom = Never;
        private long _settled;                          // до этого кадра идёт переход

        internal Cue Now { get; private set; }
        internal long Head { get; private set; }        // сколько кадров уже отдано
        internal bool Turning => Head < _settled;

        internal WandererScore(byte[] ogg)
        {
            _file = ogg;
            VorbisReader reader = Open();
            _parts = ReadParts(reader);
            // Первая перемотка листает файл до самого места, 40 мс: пусть это случится при загрузке, а не посреди боя.
            // Читателей — сколько звучит вместе, даже если часть сменилась, не закончив прошлый переход
            long last = 0;
            foreach (Part part in _parts.Values)
                last = Math.Max(last, part.Start);
            _idle.Push(reader);
            while (_idle.Count < 6)
                _idle.Push(Open());
            foreach (VorbisReader idle in _idle)
                idle.DecodedPosition = last;
        }

        private static Dictionary<string, Part> ReadParts(VorbisReader reader)
        {
            var parts = new Dictionary<string, Part>();
            foreach ((string key, IList<string> value) in reader.Tags.All)
            {
                if (!key.StartsWith("PART_", StringComparison.OrdinalIgnoreCase))
                    continue;
                string[] w = value[0].Split(' ');
                double Num(string s) => double.Parse(s, CultureInfo.InvariantCulture);
                var part = new Part
                {
                    Start = long.Parse(w[0]), Loop = long.Parse(w[1]), End = long.Parse(w[2]),
                    Beat = 60.0 * Rate / Num(w[3]), LandBeat = Num(w[4]), EnterBeat = Num(w[5]),
                    Grid = new (double, double)[w.Length - 6],
                };
                for (int i = 6; i < w.Length; i++)
                {
                    string[] g = w[i].Split(':');
                    part.Grid[i - 6] = (Num(g[0]), Num(g[1]));
                }
                parts[key[5..].ToUpperInvariant()] = part;
            }
            return parts;
        }

        private VorbisReader Open() => new(new MemoryStream(_file, writable: false), true);

        internal void Reset()
        {
            foreach (Voice voice in _voices)
                _idle.Push(voice.Reader);
            _voices.Clear();
            _echo.Clear();
            _echoFrom = Never;
            _settled = 0;
            Now = Cue.None;
            Head = 0;
        }

        public void Dispose()
        {
            Reset();
            while (_idle.Count > 0)
                _idle.Pop().Dispose();
        }

        // Через сколько кадров потока после from начнётся фраза; меньше нуля — ничего не звучит. from — не раньше Head
        internal long PhraseAfter(long from, int bars)
        {
            for (int i = _voices.Count - 1; i >= 0; i--)
            {
                Voice voice = _voices[i];
                if (voice.Link)
                    continue;
                long at = voice.Part.Wrap(voice.Pos + from - Math.Max(Head, voice.From));
                return voice.Part.PhraseFrom(at, bars) - at;
            }
            return -1;
        }

        // Часть боя сменилась since кадров назад (меньше нуля — сменится); queued кадров отдано, но ещё не прозвучало
        internal void Play(Cue cue, long since, long queued)
        {
            if (cue == Now || cue == Cue.None)
                return;
            bool first = Now == Cue.None, again = Now == Cue.Farewell;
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
            Part link = _parts[turn.Link];
            long cut = CutAll(turn.Step, due);
            Voice hit = Start(link, link.Start, cut);
            hit.Link = true;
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

        private Voice Start(Part part, long pos, long from)
        {
            VorbisReader reader = _idle.Count > 0 ? _idle.Pop() : Open();
            reader.DecodedPosition = part.Start;
            var voice = new Voice { Reader = reader, Part = part, Pos = part.Start, From = from };
            if (pos == part.Loop || pos == part.At(part.EnterBeat))
            {
                reader.DecodedPosition = pos;           // в файле перематывать только в эти точки: они проверены стендом
                voice.Pos = pos;
            }
            while (voice.Pos < pos)
            {
                int got = reader.ReadSamples(_scratch, 0, (int)Math.Min(_scratch.Length, (pos - voice.Pos) * 2));
                if (got <= 0)
                    break;
                voice.Pos += got / 2;
            }
            _voices.Add(voice);
            return voice;
        }

        // Обрывает всё, что звучит, на черте у события due (оно прошло — на ближайшей); что ещё не началось — снимает
        private long CutAll(double step, long due)
        {
            Voice main = null;
            for (int i = _voices.Count - 1; i >= 0; i--)
            {
                Voice voice = _voices[i];
                if (voice.From > Head)
                {
                    _idle.Push(voice.Reader);
                    _voices.RemoveAt(i);
                }
                else if (main == null || main.Link && !voice.Link)
                    main = voice;
            }
            if (main == null)
                return Head;
            long cut = main.Cut;
            if (cut == Never)
            {
                long from = Math.Max(Head, due - Near), at = main.Part.Wrap(main.Pos + from - Head);
                cut = from + main.Part.CutFrom(at, step) - at;
            }
            foreach (Voice voice in _voices)
                voice.Cut = Math.Min(voice.Cut, cut);
            _echoFrom = cut;
            return cut;
        }

        // Следующие кадры: buffer — левый, правый, левый...
        internal void Read(float[] buffer)
        {
            Array.Clear(buffer);
            int frames = buffer.Length / 2;
            for (int i = _voices.Count - 1; i >= 0; i--)
            {
                Voice voice = _voices[i];
                if (Mix(voice, buffer, frames))
                    continue;
                _idle.Push(voice.Reader);
                _voices.RemoveAt(i);
            }
            _echo.Run(buffer, Head, _echoFrom);
            if (_echoFrom != Never && Head > _echoFrom + Echo.Length)
            {
                _echoFrom = Never;
                _echo.Clear();
            }
            Head += frames;
            for (int i = 0; i < buffer.Length; i++)
            {
                float x = buffer[i], a = MathF.Abs(x);
                if (a > Knee)
                    buffer[i] = MathF.Sign(x) * (Knee + (0.99f - Knee) * MathF.Tanh((a - Knee) / (0.99f - Knee)));
            }
        }

        // false — отзвучал
        private bool Mix(Voice voice, float[] buffer, int frames)
        {
            long from = Math.Max(Head, voice.From), till = Math.Min(Head + frames, voice.Cut);
            while (from < till)
            {
                if (voice.Pos >= voice.Part.End)
                {
                    if (voice.Part.Loop < 0)
                        return false;
                    voice.Reader.DecodedPosition = voice.Part.Loop;
                    voice.Pos = voice.Part.Loop;
                }
                int want = (int)Math.Min(Math.Min(till - from, voice.Part.End - voice.Pos), _scratch.Length / 2);
                int got = voice.Reader.ReadSamples(_scratch, 0, want * 2) / 2;
                if (got <= 0)
                    return false;
                int at = (int)(from - Head) * 2;
                for (int i = 0; i < got; i++)
                {
                    long t = from + i;
                    float gain = Math.Min(1f, Math.Min((t - voice.From + 1) / (float)FadeFrames, (voice.Cut - t) / (float)FadeFrames));
                    buffer[at + i * 2] += _scratch[i * 2] * gain;
                    buffer[at + i * 2 + 1] += _scratch[i * 2 + 1] * gain;
                }
                voice.Pos += got;
                from += got;
            }
            return Head + frames < voice.Cut;
        }

        // Зал, в котором отзвучивает оборванная часть: слушает её всё время, а слышно его только после обрыва
        private sealed class Echo
        {
            internal const int Length = Rate * 3;
            private const float Wet = 0.5f, Damp = 0.32f, Hold = 0.86f, In = 0.06f;
            private static readonly int[] Combs = { 1557, 1617, 1491, 1422, 1277, 1356 }, Passes = { 556, 441, 341 };
            private const int Spread = 23;

            private readonly float[][] _comb = new float[Combs.Length * 2][], _pass = new float[Passes.Length * 2][];
            private readonly int[] _combAt = new int[Combs.Length * 2], _passAt = new int[Passes.Length * 2];
            private readonly float[] _low = new float[Combs.Length * 2], _rumble = new float[2];

            internal Echo()
            {
                for (int i = 0; i < _comb.Length; i++)
                    _comb[i] = new float[Combs[i / 2] + i % 2 * Spread];
                for (int i = 0; i < _pass.Length; i++)
                    _pass[i] = new float[Passes[i / 2] + i % 2 * Spread];
            }

            internal void Clear()
            {
                foreach (float[] line in _comb)
                    Array.Clear(line);
                foreach (float[] line in _pass)
                    Array.Clear(line);
                Array.Clear(_low);
                Array.Clear(_rumble);
            }

            internal void Run(float[] buffer, long head, long from)
            {
                for (int i = 0; i < buffer.Length; i += 2)
                {
                    long t = head + i / 2 - from;       // меньше нуля — обрыва ещё не было
                    bool heard = from != Never && t >= 0;
                    float dry = heard ? 0f : (buffer[i] + buffer[i + 1]) * In;
                    float fade = heard ? Wet * Math.Min(1f, t / 300f) * Math.Max(0f, 1f - t / (float)Length) : 0f;
                    for (int side = 0; side < 2; side++)
                    {
                        float sum = 0f;
                        for (int c = side; c < _comb.Length; c += 2)
                        {
                            float[] line = _comb[c];
                            ref int at = ref _combAt[c];
                            float y = line[at];
                            sum += y;
                            _low[c] = y * (1f - Damp) + _low[c] * Damp + 1e-20f;
                            line[at] = dry + _low[c] * Hold;
                            if (++at >= line.Length)
                                at = 0;
                        }
                        for (int p = side; p < _pass.Length; p += 2)
                        {
                            float[] line = _pass[p];
                            ref int at = ref _passAt[p];
                            float y = line[at];
                            line[at] = sum + y * 0.5f;
                            sum = y - sum;
                            if (++at >= line.Length)
                                at = 0;
                        }
                        _rumble[side] += (sum - _rumble[side]) * 0.025f;        // низ в эхе гудел бы: ниже ~180 Гц не пускает
                        if (heard)
                            buffer[i + side] += (sum - _rumble[side]) * fade;
                    }
                }
            }
        }
    }
}
