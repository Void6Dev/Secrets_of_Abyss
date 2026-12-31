using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.Localization;
using Terraria.UI.Chat;

namespace SoADev.Common.Systems.Telescope
{
    // Что сейчас в середине стекла и подпись к нему: имя и пара строк внизу окуляра. Тексты — Telescope в Localization.
    public partial class TelescopeView
    {
        private const float CaptionIn = 1f / 22f, CaptionOut = 1f / 12f;
        private const float CaptionWait = -0.7f;        // мимоходом подпись не вспыхивает
        private const float HillsFrom = 285f;           // ниже — холмы

        private readonly record struct Sight(string Key, Vector2 At, float Reach, bool Small);

        private static readonly List<Sight> _sights = new();
        private static string _caption;
        private static float _captionShow = CaptionWait;

        private static readonly Color CaptionName = new(236, 242, 255), CaptionText = new(206, 218, 248);

        private static void FindSights()
        {
            _sights.Clear();
            float glass = _lens > 0f ? _lens / _zoom : 240f;            // радиус стекла в точках неба
            void Add(string key, Vector2 at, float reach, bool small)
            {
                if (at.Y < HillsFrom)
                    _sights.Add(new Sight(key, at, reach, small));
            }

            if (!Main.dayTime && _blood <= 0f && _overcast < 0.6f)
                Add("Moon", MoonAt, MoonRadius + 6f, true);
            if (StarsShown < 0.4f)
                return;
            foreach (Figure figure in Figures)
                Add(figure.Key, figure.At, figure.Polar ? MathF.Min(52f, glass * 0.75f) : MathF.Min(105f, 45f + glass), figure.Polar);
            foreach (Planet planet in Planets)
                Add(planet.Key, planet.At, MathF.Min(42f, glass * 0.75f), true);
            if (CometShown > 0f)
                Add("Comet", CometAt, MathF.Min(55f, 10f + glass * 0.75f), true);
            if (WandererShown > 0.5f)
                Add("Wanderer", WandererAt, MathF.Min(90f, 40f + glass), true);
        }

        private static Sight? Nearest(float within, bool small)
        {
            Sight? best = null;
            foreach (Sight sight in _sights)
            {
                float far = Vector2.Distance(sight.At, _aim);
                if (far < within && (sight.Small || !small))
                {
                    within = far;
                    best = sight;
                }
            }
            return best;
        }

        private static void UpdateCaption()
        {
            FindSights();
            string key = null;
            float best = 1f;
            foreach (Sight sight in _sights)
            {
                float far = Vector2.Distance(sight.At, _aim) / sight.Reach;
                if (far < best)
                {
                    best = far;
                    key = sight.Key;
                }
            }
            if (!_open || _show < 1f || _scene >= 0)
                key = null;
            if (key != null && key == _caption)
            {
                _captionShow = MathF.Min(_captionShow + CaptionIn, 1f);
                return;
            }
            _captionShow -= CaptionOut;
            if (_captionShow <= 0f)
            {
                _caption = key;
                _captionShow = CaptionWait;
            }
        }

        private static string CaptionLine(string key)
        {
            string line = key switch
            {
                "Mars" when NPC.downedMartians => "TextAfter",
                "Wanderer" when Spared => "TextAfter",
                _ => "Text",
            };
            return Language.GetTextValue($"Mods.SoADev.Telescope.{key}.{line}");
        }

        // Батч открыт в точках экрана, с гладкими буквами
        private static void DrawCaption(SpriteBatch sb, float picture)
        {
            float shown = Ease(MathHelper.Clamp(_captionShow, 0f, 1f)) * picture;
            if (_caption == null || shown <= 0f)
                return;
            float lens = _lens * _px, scale = MathF.Max(lens / 488f, 0.72f);
            Vector2 middle = _middle * _px;
            DynamicSpriteFont big = FontAssets.DeathText.Value, small = FontAssets.MouseText.Value;
            float bigScale = 0.52f * scale, step = small.LineSpacing * scale * 0.94f;

            string name = Language.GetTextValue($"Mods.SoADev.Telescope.{_caption}.Name");
            float top = lens * 0.52f, bottom = top + big.LineSpacing * bigScale + step * 2f;
            float wide = 2f * MathF.Sqrt(MathF.Max(lens * lens - bottom * bottom, lens * lens * 0.2f)) * 0.93f;
            string[] lines = Balanced(small, CaptionLine(_caption), wide / scale);

            void Put(DynamicSpriteFont font, string text, float y, float size, Color color)
            {
                // Не через ChatManager: его DrawColorCodedString для строки съедает двоеточия
                Vector2 at = Rounded(middle + new Vector2(-font.MeasureString(text).X * size / 2f, y));
                foreach (Vector2 side in ChatManager.ShadowDirections)
                    sb.DrawString(font, text, at + side * 2f * scale, new Color(6, 8, 24) * (shown * 0.9f), 0f, Vector2.Zero, size, SpriteEffects.None, 0f);
                sb.DrawString(font, text, at, color * shown, 0f, Vector2.Zero, size, SpriteEffects.None, 0f);
            }

            Put(big, name, top, bigScale, CaptionName);
            float down = top + big.LineSpacing * bigScale * 0.86f;
            foreach (string line in lines)
            {
                Put(small, line.Trim(), down, scale, CaptionText);
                down += step;
            }
        }

        private static (string Text, float Wide, string[] Lines) _wrapped;

        // Строки поровну: чтобы на последней не висело одно слово
        private static string[] Balanced(DynamicSpriteFont font, string text, float wide)
        {
            if (_wrapped.Text == text && _wrapped.Wide == wide)
                return _wrapped.Lines;
            string[] Wrap(float width) => font.CreateWrappedText(text, width).Trim().Split('\n');
            string[] lines = Wrap(wide);
            for (float width = wide * 0.96f; lines.Length > 1 && width > wide * 0.4f; width *= 0.96f)
            {
                string[] closer = Wrap(width);
                if (closer.Length > lines.Length)
                    break;
                lines = closer;
            }
            _wrapped = (text, wide, lines);
            return lines;
        }

        private static Vector2 Rounded(Vector2 v) => new(MathF.Round(v.X), MathF.Round(v.Y));
    }
}
