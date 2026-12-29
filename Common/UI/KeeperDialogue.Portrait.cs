using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;

namespace SoADev.Common.UI
{
    // Она в иллюминаторе: бюст KeeperDialogBust.png, глаза и рот — отдельные клетки того же листа.
    //   - рот открывается по буквам: на гласных шире, в паузах закрыт;
    //   - лицо задаёт разметка реплики (<down>, <side> и т. д., KeeperDialogue.Text.cs), иногда она моргает;
    //   - дышит: раз в несколько секунд опускается на пиксель;
    //   - стрелки часов на шляпе стоят без пяти двенадцать, а в кровавую луну идут
    //     (Docs/Story.md, «Часы на шляпе»), вместе с ними искра по кольцу иллюминатора;
    //   - свет на ней по времени суток, когда луч маяка смотрит на нас — вспыхивает.
    // Рисует бюст Docs/art_refs/lighthouse_keeper/make_bust.py
    public partial class KeeperDialogue
    {
        private enum Face { Calm, Side, Down, Wide, Closed }

        private const int BustW = 112, BustH = 120;      // клетка листа, пиксели
        private const int EyesOpen = 1, EyesShut = 2, EyesSide = 3, EyesWide = 4, EyesDown = 5;
        private const int MouthShut = 6, MouthHalf = 7, MouthOpen = 8;
        private const int EyesTop = 56, EyesHeight = 22, MouthTop = 78, MouthHeight = 14;
        private const int VowelTicks = 6, ConsonantTicks = 4;
        private const int BlinkTicks = 6;
        private const int BreathPeriod = 210;
        private const int BloodClockStepTicks = 15;
        private const int StandingClockHour = 11;        // стоит без пяти полночь
        private const float BeadRadius = 58f;            // по тёмному жёлобу кольца
        private static readonly Point ClockFace = new(30, 14);   // середина часов на шляпе, арт-пиксели бюста
        private static readonly Color ClockHand = new(16, 44, 72);

        private static readonly Color NightLight = new(220, 222, 246);
        private static readonly Color DuskLight = new(255, 230, 212);
        private static readonly Color BloodLight = new(255, 200, 200);
        private static readonly Color BeamLight = new(255, 214, 150);

        private static Asset<Texture2D> _bust;
        private static int _mouth = MouthShut;
        private static int _mouthTicks;
        private static int _blink;
        private static int _nextBlink = 150;
        private static int _clockStep = StandingClockHour;
        private static int _clockTimer;

        private static void Pronounce(char c)
        {
            bool vowel = "аеёиоуыэюяaeiouy".Contains(char.ToLowerInvariant(c));
            if (!vowel && _mouthTicks > 0)
                return;
            _mouth = vowel ? MouthOpen : MouthHalf;
            _mouthTicks = vowel ? VowelTicks : ConsonantTicks;
        }

        private static void UpdatePortrait()
        {
            if (_mouthTicks > 0 && --_mouthTicks == 0)
                _mouth = MouthShut;

            if (_blink > 0)
                _blink--;
            else if (--_nextBlink <= 0)
            {
                _blink = BlinkTicks;
                _nextBlink = Main.rand.Next(150, 330);
            }

            if (!Main.bloodMoon)
            {
                _clockStep = StandingClockHour;
                _clockTimer = 0;
            }
            else if (++_clockTimer >= BloodClockStepTicks)
            {
                _clockTimer = 0;
                _clockStep = (_clockStep + 1) % (12 * 12);
            }
        }

        private static Face CurrentFace()
        {
            var face = Face.Calm;
            foreach ((int at, Face f) in _faces)
                if (at <= _reveal)
                    face = f;
            return face;
        }

        private static void DrawPortrait(SpriteBatch sb, Vector2 port, float a)
        {
            Texture2D tex = _bust.Value;
            float breath = MathF.Sin(_time * MathHelper.TwoPi / BreathPeriod);
            var at = port + new Vector2(SceneOffset, SceneOffset + (breath > 0.35f ? 2 : 0));
            Color light = PortraitLight() * a;

            DrawInGlass(sb, tex, at, port, light);

            int eyes = CurrentFace() switch
            {
                Face.Side => EyesSide,
                Face.Down => EyesDown,
                Face.Wide => EyesWide,
                Face.Closed => EyesShut,
                _ => EyesOpen
            };
            if (_blink > 0)
                eyes = EyesShut;
            sb.Draw(tex, at + new Vector2(0f, EyesTop), new Rectangle(eyes * BustW, EyesTop, BustW, EyesHeight), light);
            sb.Draw(tex, at + new Vector2(0f, MouthTop), new Rectangle(_mouth * BustW, MouthTop, BustW, MouthHeight), light);
            DrawHatClock(sb, at, a);

            // Луч маяка смотрит на нас: по ней проходит тёплый свет
            if (_beamFlare > 0.05f)
                DrawInGlass(sb, tex, at, port, Glow(BeamLight, _beamFlare * 0.3f * a));

            sb.Draw(_sheet.Value, port, PortholeGlass, Color.White * a);
            sb.Draw(_sheet.Value, port, Porthole, Color.White * a);

            float angle = _clockStep % 12 * MathHelper.TwoPi / 12f;
            float center = PortholeSize / 2f;
            var bead = port + new Vector2(center + MathF.Sin(angle) * BeadRadius - ClockBead.Width / 2f,
                center - MathF.Cos(angle) * BeadRadius - ClockBead.Height / 2f);
            sb.Draw(_sheet.Value, Snap(bead), ClockBead, Color.White * a);
        }

        // Бюст обрезан по кругу стекла построчно: углы иллюминатора прозрачные, и окно честно тает
        private static void DrawInGlass(SpriteBatch sb, Texture2D tex, Vector2 at, Vector2 port, Color color)
        {
            float middle = port.X + SceneOffset + SceneRadius * 2f;
            for (int row = 0; row < BustH; row += 2)
            {
                float dy = at.Y + row + 1f - (port.Y + SceneOffset + SceneRadius * 2f);
                float chord = SceneRadius * SceneRadius * 4f - dy * dy;
                if (chord <= 0f)
                    continue;
                int half = (int)MathF.Round(MathF.Sqrt(chord) / 2f) * 2;
                int from = Math.Max(0, (int)(middle - half - at.X)), to = Math.Min(BustW, (int)(middle + half - at.X));
                if (to > from)
                    sb.Draw(tex, at + new Vector2(from, row), new Rectangle(from, row, to - from, 2), color);
            }
        }

        // Стрелки: короткая часовая и длинная минутная, пикселями по сетке бюста
        private static void DrawHatClock(SpriteBatch sb, Vector2 at, float a)
        {
            if (Main.bloodMoon)
            {
                // Тикнули — циферблат вспыхивает
                float flash = 1f - _clockTimer / (float)BloodClockStepTicks;
                DrawPixelStar(sb, at + new Vector2(ClockFace.X * 2 + 1, ClockFace.Y * 2 + 1), (int)(flash * 3f) * 2, GemGlint, flash * 0.8f * a);
            }
            float minute = _clockStep % 12 / 12f, hour = Main.bloodMoon ? _clockStep / 144f : 1f;
            DrawHand(sb, at, hour, 2, a);
            DrawHand(sb, at, minute, 3, a);
        }

        private static void DrawHand(SpriteBatch sb, Vector2 at, float turn, int length, float a)
        {
            float angle = turn * MathHelper.TwoPi;
            for (int r = 0; r <= length; r++)
            {
                int x = ClockFace.X + (int)MathF.Round(MathF.Sin(angle) * r), y = ClockFace.Y - (int)MathF.Round(MathF.Cos(angle) * r);
                sb.Draw(TextureAssets.MagicPixel.Value, new Rectangle((int)at.X + x * 2, (int)at.Y + y * 2, 2, 2), ClockHand * a);
            }
        }

        private static Color PortraitLight()
        {
            if (BloodShare > 0f)
                return BloodLight;
            CurrentPalette(out float night);
            Color light = night < 0.4f
                ? Color.Lerp(Color.White, DuskLight, night / 0.4f)
                : Color.Lerp(DuskLight, NightLight, (night - 0.4f) / 0.6f);
            return Main.raining && Main.dayTime ? light.MultiplyRGB(new Color(222, 228, 240)) : light;
        }
    }
}
