using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;

namespace SoADev.Common.UI
{
    // Речь: разметка, раскладка по строкам и печать по буквам.
    //
    // Разметка в Localization/*.hjson (в ванильном окне она убирается):
    //   *слово*   — выделено сиреневым и чуть качается;
    //   ~слова~   — тихо: бледнее и медленнее;
    //   |         — помолчать полсекунды;
    //   <down>    — с этого места другое лицо: calm, side (в сторону), down (вниз), wide (тревога),
    //               closed (глаза закрыты). Без метки лицо спокойное.
    // После запятой короткая пауза, после точки длиннее. Клик по окну — показать всё сразу
    public partial class KeeperDialogue
    {
        private const float CharsPerTick = 1.05f;
        private const float WhisperCharsPerTick = 0.6f;
        private const float CharFadeTicks = 5f;
        private const float CharRise = 5f;
        private const int CommaPause = 5;
        private const int DashPause = 8;
        private const int SentencePause = 13;
        private const int LongPause = 30;     // знак |
        private const int TickEveryLetters = 3;

        private static readonly Color WhisperColor = new(158, 160, 190);

        private struct Glyph
        {
            public string Ch;
            public Vector2 Pos;
            public Voice Voice;
        }

        private enum Voice : byte { Plain, Accent, Whisper }

        // Кусок слова с одним голосом: рисуется одной строкой, чтобы шрифт держал свой кернинг.
        // Поштучно рисуются только буквы, которые ещё проявляются
        private struct Run
        {
            public int Start, End;
            public string Text;
            public Voice Voice;
        }

        private static readonly List<Glyph> _glyphs = new();
        private static readonly List<Run> _runs = new();
        private static readonly List<(int at, int ticks)> _pauses = new();
        private static readonly List<(int at, Face face)> _faces = new();
        private static string _source;
        private static int _lines;
        private static float _reveal;
        private static int _pause;
        // такт (_time), на котором буква появилась: проявление идёт по своим часам буквы,
        // поэтому доигрывает и в паузе, и после конца текста
        private static readonly List<float> _born = new();
        private static int _sinceTick;

        private static bool Typing => _reveal < _glyphs.Count;

        // ---------- разметка ----------

        // В ванильном окне разметка не нужна
        public static string StripMarkup(string text)
        {
            if (string.IsNullOrEmpty(text) || text.AsSpan().IndexOfAny("*~|<") < 0)
                return text;
            var clean = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                if (TryFace(text, i, out _, out int end))
                    i = end;
                else if (text[i] is not ('*' or '~' or '|') && !DoubleSpace(text[i], clean.Length > 0 ? clean[^1] : ' '))
                    clean.Append(text[i]);
            }
            return clean.ToString();
        }

        // «слово | слово»: знак убрали, а пробел должен остаться один
        private static bool DoubleSpace(char c, char before) => c == ' ' && before == ' ';

        // <имя лица> с места start; end — где стоит закрывающая скобка
        private static bool TryFace(string text, int start, out Face face, out int end)
        {
            face = Face.Calm;
            end = start;
            if (text[start] != '<')
                return false;
            end = text.IndexOf('>', start);
            return end > start && Enum.TryParse(text.AsSpan(start + 1, end - start - 1), true, out face);
        }

        // ---------- раскладка ----------

        private static void Build(string text)
        {
            _glyphs.Clear();
            _runs.Clear();
            _pauses.Clear();
            _faces.Clear();
            DynamicSpriteFont font = FontAssets.MouseText.Value;
            float space = font.MeasureString(" ").X;

            // Сперва разметка: буквы со своим голосом, паузы и лица — по номеру видимой буквы
            var chars = new List<(char c, Voice voice)>(text.Length);
            var voice = Voice.Plain;
            int visible = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (TryFace(text, i, out Face face, out int end))
                {
                    _faces.Add((visible, face));
                    i = end;
                }
                else if (c == '*')
                    voice = voice == Voice.Accent ? Voice.Plain : Voice.Accent;
                else if (c == '~')
                    voice = voice == Voice.Whisper ? Voice.Plain : Voice.Whisper;
                else if (c == '|')
                    _pauses.Add((visible, LongPause));
                else if (!DoubleSpace(c, chars.Count > 0 ? chars[^1].c : ' '))
                {
                    chars.Add((c, voice));
                    if (c != ' ' && c != '\n')
                        visible++;
                }
            }

            float x = 0f, y = 0f;
            _lines = 1;
            var word = new StringBuilder();
            for (int i = 0; i < chars.Count;)
            {
                char c = chars[i].c;
                if (c == '\n')
                {
                    x = 0f;
                    y += LineHeight;
                    _lines++;
                    i++;
                    continue;
                }
                if (c == ' ')
                {
                    if (x > 0f)
                        x += space;
                    i++;
                    continue;
                }

                int j = i;
                word.Clear();
                while (j < chars.Count && chars[j].c != ' ' && chars[j].c != '\n')
                    word.Append(chars[j++].c);
                string w = word.ToString();
                float width = font.MeasureString(w).X;
                if (x > 0f && x + width > TextWidth)
                {
                    x = 0f;
                    y += LineHeight;
                    _lines++;
                }

                int runStart = _glyphs.Count, from = i;
                for (int k = i; k < j; k++)
                {
                    float off = k == i ? 0f : font.MeasureString(w.Substring(0, k - i)).X;
                    _glyphs.Add(new Glyph { Ch = chars[k].c.ToString(), Pos = new Vector2(x + off, y), Voice = chars[k].voice });
                    if (k == j - 1 || chars[k + 1].voice != chars[k].voice)
                    {
                        _runs.Add(new Run { Start = runStart, End = _glyphs.Count, Text = w.Substring(from - i, k + 1 - from), Voice = chars[k].voice });
                        runStart = _glyphs.Count;
                        from = k + 1;
                    }
                }
                x += width;
                i = j;
            }
        }

        private static void Restart(string text, bool opening)
        {
            _source = text;
            Build(text);
            _reveal = 0f;
            _born.Clear();
            _pause = opening ? OpenTicks / 2 : 2;
            _sinceTick = TickEveryLetters - 1;
        }

        // ---------- печать ----------

        private static void UpdateTyping()
        {
            if (_pause > 0)
            {
                _pause--;
                return;
            }
            if (!Typing)
                return;

            int from = (int)_reveal;
            float speed = _glyphs[from].Voice == Voice.Whisper ? WhisperCharsPerTick : CharsPerTick;
            _reveal = Math.Min(_glyphs.Count, _reveal + speed);
            for (int g = from; g < (int)_reveal; g++)
            {
                char c = _glyphs[g].Ch[0];
                if (char.IsLetterOrDigit(c))
                {
                    Pronounce(c);
                    if (++_sinceTick >= TickEveryLetters)
                    {
                        _sinceTick = 0;
                        SoundEngine.PlaySound(_glyphs[g].Voice == Voice.Whisper ? _tick with { Volume = 0.16f } : _tick);
                    }
                }
                int pause = PauseAfter(g);
                if (pause > 0)
                {
                    _reveal = g + 1;
                    _pause = pause;
                    break;
                }
            }
            StampBorn();
        }

        private static int PauseAfter(int g)
        {
            if (g == _glyphs.Count - 1)
                return 0;
            foreach ((int at, int ticks) in _pauses)
                if (at == g + 1)
                    return ticks;
            // многоточие и «?!» — одна пауза, после последнего знака
            if (_glyphs[g + 1].Ch[0] is '.' or '!' or '?' or '»' or '"')
                return 0;
            return _glyphs[g].Ch[0] switch
            {
                '.' or '!' or '?' or '…' => SentencePause,
                '—' => DashPause,
                ',' or ';' or ':' => CommaPause,
                _ => 0
            };
        }

        private static void RevealAll()
        {
            _reveal = _glyphs.Count;
            _pause = 0;
            StampBorn();
        }

        // отметить время появления у букв, которые только что открылись
        private static void StampBorn()
        {
            while (_born.Count < _glyphs.Count && _born.Count < _reveal)
                _born.Add(_time - (_reveal - _born.Count) / CharsPerTick);
        }

        private static float Age(int i) => i < _born.Count ? _time - _born[i] : -1f;

        // ---------- отрисовка ----------

        // Устоявшаяся часть куска — одной строкой, проявляющиеся буквы — поштучно
        private static void DrawSpeech(SpriteBatch sb, DynamicSpriteFont font, Vector2 origin, float a)
        {
            for (int r = 0; r < _runs.Count; r++)
            {
                Run run = _runs[r];
                if (Age(run.Start) < 0f)
                    break;
                Color col = run.Voice switch { Voice.Accent => AccentColor, Voice.Whisper => WhisperColor, _ => TextColor };
                float wave = run.Voice == Voice.Accent ? MathF.Sin(_time * 0.09f + r * 1.3f) * 1.5f : 0f;
                int settled = run.Start;
                while (settled < run.End && Age(settled) >= CharFadeTicks)
                    settled++;
                if (settled > run.Start)
                {
                    Vector2 pos = Snap(origin + _glyphs[run.Start].Pos + new Vector2(0f, wave));
                    Terraria.Utils.DrawBorderStringFourWay(sb, font, run.Text.Substring(0, settled - run.Start), pos.X, pos.Y,
                        col * a, Border * a, Vector2.Zero, 1f);
                }
                for (int i = settled; i < run.End; i++)
                {
                    float age = Age(i);
                    if (age < 0f)
                        break;
                    float t = Math.Min(1f, age / CharFadeTicks);
                    Vector2 pos = Snap(origin + _glyphs[i].Pos + new Vector2(0f, wave + (1f - t) * CharRise));
                    Terraria.Utils.DrawBorderStringFourWay(sb, font, _glyphs[i].Ch, pos.X, pos.Y, col * (t * a), Border * (t * a), Vector2.Zero, 1f);
                }
            }

            // Договорила: ромбик мигает, а если по теме есть ещё — сиреневая стрелка зовёт нажать
            if (Typing || _glyphs.Count == 0)
                return;
            Glyph last = _glyphs[^1];
            Vector2 end = origin + last.Pos + new Vector2(font.MeasureString(last.Ch).X + 8f, 7f);
            if (HasMore)
                sb.Draw(_sheet.Value, Snap(end + new Vector2(_time / 16 % 2 * 2, 0f)), More, Color.White * a);
            else if (_time / 30 % 2 == 0)
                sb.Draw(_sheet.Value, Snap(end), Diamond, Color.White * a);
        }
    }
}
