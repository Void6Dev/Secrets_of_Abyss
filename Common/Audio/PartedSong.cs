using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NVorbis;

namespace SoADev.Common.Audio
{
    // Песня босса одним файлом: внутри — части боя и связки между ними, карта — в тегах .ogg (PART_имя).
    // Здесь — чтение, петли, обрыв с эхом и мягкий потолок. Когда какая часть вступает, решает песня босса:
    // WandererScore, KingCrabScore. Время — в кадрах потока (44 100 в секунду). Об игре здесь ничего:
    // файл собирают и проверочные стенды (Docs/art_sources/*Music).
    internal abstract class PartedSong : IDisposable
    {
        internal const int Rate = 44100;
        protected const long Never = long.MaxValue;
        private const int FadeFrames = 160;             // 4 мс: чтобы срез не щёлкал
        private const float Bright = 16000f;            // Гц: отсюда глохнет уходящая часть
        private const float Knee = 0.9f;                // выше — мягкое ограничение: две части вместе громче одной

        // Часть песни внутри файла
        protected sealed class Part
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

            // Последняя доля не позже at
            internal long BeatBefore(long at) => At(Math.Floor((at - Start) / Beat + 1e-6));

            internal long Wrap(long at) => Loop >= 0 && at >= End ? Loop + (at - End) % (End - Loop) : at;
        }

        protected sealed class Voice
        {
            internal VorbisReader Reader;
            internal Part Part;
            internal long From;                         // кадр потока, с которого звучит
            internal long Cut = Never;                  // кадр потока, на котором обрывается
            internal long Pos;                          // кадр файла, который прочтёт следующим
            internal bool Link;                         // связка: отзвучит сама
            internal long Leave = Never;                // с этого кадра и до обрыва уходит под подводку связки
            internal float Rest = 1f, Muffle;           // какой громкости и какого верха (Гц) дойдёт до обрыва; Muffle 0 — не глохнет
            internal readonly float[] Low = new float[4];
        }

        private readonly byte[] _file;
        protected readonly Dictionary<string, Part> _parts;
        private readonly Stack<VorbisReader> _idle = new();
        protected readonly List<Voice> _voices = new();
        private readonly Echo _echo = new();
        private readonly float[] _scratch = new float[4096];
        private long _echoFrom = Never;
        protected long _settled;                          // до этого кадра идёт переход

        internal long Head { get; private set; }        // сколько кадров уже отдано
        internal bool Turning => Head < _settled;

        protected PartedSong(byte[] ogg)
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

        protected static Dictionary<string, Part> ReadParts(VorbisReader reader)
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

        internal virtual void Reset()
        {
            foreach (Voice voice in _voices)
                _idle.Push(voice.Reader);
            _voices.Clear();
            _echo.Clear();
            _echoFrom = Never;
            _settled = 0;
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

        protected Voice Start(Part part, long pos, long from)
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

        // Что звучит сейчас: часть, а если её нет — связка. Что ещё не началось — снимает
        protected Voice Sounding()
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
            return main;
        }

        // Обрывает всё, что звучит, в кадре cut; дальше слышно только эхо
        protected void CutAt(long cut)
        {
            foreach (Voice voice in _voices)
                voice.Cut = Math.Min(voice.Cut, cut);
            _echoFrom = cut;
        }

        // Всё, что звучит, за lead кадров до обрыва начинает уходить. Уже уходящее не трогает
        protected void LeaveBefore(long cut, long lead, float rest, float muffle)
        {
            foreach (Voice voice in _voices)
            {
                if (voice.Leave != Never || cut <= Head)
                    continue;
                voice.Leave = Math.Max(Head, cut - lead);
                voice.Rest = rest;
                voice.Muffle = muffle;
            }
        }

        // Уход: громкость и верх плавно опускаются к обрыву
        private void Fade(Voice voice, long t, ref float left, ref float right, ref float gain)
        {
            float u = Math.Clamp((t - voice.Leave) / (float)(voice.Cut - voice.Leave), 0f, 1f);
            gain *= 1f - (1f - voice.Rest) * u * u * (3f - 2f * u);
            if (voice.Muffle <= 0f)
                return;
            float open = MathF.Exp(-MathF.Tau * Bright * MathF.Pow(voice.Muffle / Bright, u) / Rate), wet = Math.Min(1f, u * 8f);
            float[] low = voice.Low;
            low[0] = left + (low[0] - left) * open;
            low[1] = right + (low[1] - right) * open;
            low[2] = low[0] + (low[2] - low[0]) * open;
            low[3] = low[1] + (low[3] - low[1]) * open;
            left += (low[2] - left) * wet;
            right += (low[3] - right) * wet;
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
                    float left = _scratch[i * 2], right = _scratch[i * 2 + 1];
                    if (t >= voice.Leave)
                        Fade(voice, t, ref left, ref right, ref gain);
                    buffer[at + i * 2] += left * gain;
                    buffer[at + i * 2 + 1] += right * gain;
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
