using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria.ModLoader;

namespace SoADev.Common.UI
{
    // Пиксельный шрифт заставки: читает атлас, сделанный Docs/tools/boss_intro_font.py.
    // Место буквы в атласе — розовая линия над ней, порядок букв — Chars. Таблицы расстояний нет:
    // соседние буквы сдвигаются, пока между их краями не останется Gap пикселей
    public sealed class BossIntroFont
    {
        public const string Chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ" + "abcdefghijklmnopqrstuvwxyz"
            + "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ" + "абвгдеёжзийклмнопрстуфхцчшщъыьэюя"
            + "0123456789" + "-'’.,!?&";

        private const int MaxTighten = 7;     // на сколько буквы могут зайти друг под друга
        private const byte BodyInk = 100;     // краски светлее — сама буква, темнее — обводка и толщина

        private static readonly Dictionary<string, BossIntroFont> Loaded = new();

        private readonly Dictionary<char, Glyph> _glyphs = new();
        private int _cellHeight;

        public Texture2D Texture { get; private set; }
        public int CapHeight { get; private set; }   // высота заглавной
        public int Baseline { get; private set; }    // от верха клетки до базовой линии

        public readonly record struct Placed(Rectangle Source, int X);

        private sealed class Glyph
        {
            public Rectangle Source;
            public int[] Left;   // от левого края клетки до буквы, по строкам; -1 — строка пуста
            public int[] Right;  // от буквы до правого края
        }

        public static BossIntroFont Get(string path)
        {
            if (!Loaded.TryGetValue(path, out BossIntroFont font))
                Loaded[path] = font = Read(ModContent.Request<Texture2D>(path, AssetRequestMode.ImmediateLoad).Value);
            return font;
        }

        public static void Clear() => Loaded.Clear();

        public bool Has(string text)
        {
            foreach (char c in text)
                if (c != ' ' && !_glyphs.ContainsKey(c))
                    return false;
            return text.Length > 0;
        }

        // Раскладывает строку от нуля; возвращает ширину. gap — просвет между буквами
        public int Layout(string text, int gap, List<Placed> into)
        {
            into.Clear();
            int x = 0;
            Glyph previous = null;
            foreach (char c in text)
            {
                if (c == ' ')
                {
                    x += CapHeight * 2 / 5;
                    previous = null;
                    continue;
                }
                Glyph glyph = _glyphs[c];
                if (previous != null)
                    x += gap - Math.Min(FreeSpace(previous, glyph), MaxTighten);
                into.Add(new Placed(glyph.Source, x));
                x += glyph.Source.Width;
                previous = glyph;
            }
            return x;
        }

        // Самый узкий просвет между двумя буквами, стоящими клетка к клетке. Соседние строки тоже
        // считаются: иначе буквы сойдутся уголками
        private static int FreeSpace(Glyph a, Glyph b)
        {
            int best = int.MaxValue;
            for (int y = 0; y < a.Right.Length; y++)
            {
                if (a.Right[y] < 0)
                    continue;
                for (int n = Math.Max(0, y - 2); n <= Math.Min(b.Left.Length - 1, y + 2); n++)
                    if (b.Left[n] >= 0)
                        best = Math.Min(best, a.Right[y] + b.Left[n]);
            }
            return best == int.MaxValue ? 0 : best;
        }

        private static BossIntroFont Read(Texture2D texture)
        {
            int width = texture.Width, height = texture.Height;
            Color[] pixels = new Color[width * height];
            texture.GetData(pixels);
            bool Mark(int x, int y) => pixels[y * width + x] is { R: 255, G: 0, B: 255, A: 255 };

            BossIntroFont font = new() { Texture = texture };
            List<int> rows = new();
            for (int y = 0; y < height; y++)
                if (pixels[y * width] is { R: 0, G: 255, B: 255, A: 255 })
                    rows.Add(y);
            font._cellHeight = (rows.Count > 1 ? rows[1] - rows[0] : height) - 2;

            int next = 0;
            foreach (int row in rows)
            {
                for (int x = 1; x < width && next < Chars.Length; x++)
                {
                    if (!Mark(x, row))
                        continue;
                    int end = x;
                    while (end < width && Mark(end, row))
                        end++;
                    font._glyphs[Chars[next++]] = ReadGlyph(pixels, width,
                        new Rectangle(x, row + 1, end - x, font._cellHeight));
                    x = end;
                }
            }

            // Заглавная «H» стоит на базовой линии без выносов — по ней и меряем
            int[] ink = font._glyphs['H'].Left;
            int top = Array.FindIndex(ink, left => left >= 0);
            int bottom = Array.FindLastIndex(ink, left => left >= 0);
            font.CapHeight = bottom - top + 1;
            font.Baseline = bottom + 1;
            return font;
        }

        private static Glyph ReadGlyph(Color[] pixels, int width, Rectangle cell)
        {
            Glyph glyph = new() { Source = cell, Left = new int[cell.Height], Right = new int[cell.Height] };
            for (int y = 0; y < cell.Height; y++)
            {
                glyph.Left[y] = glyph.Right[y] = -1;
                for (int x = 0; x < cell.Width; x++)
                {
                    Color pixel = pixels[(cell.Y + y) * width + cell.X + x];
                    if (pixel.A == 0 || pixel.R < BodyInk)
                        continue;
                    if (glyph.Left[y] < 0)
                        glyph.Left[y] = x;
                    glyph.Right[y] = cell.Width - 1 - x;
                }
            }
            return glyph;
        }
    }
}
