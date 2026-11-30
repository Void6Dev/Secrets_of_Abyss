using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;

namespace SoA.Common.UI
{
    // Отделка окна поверх раскладки (KeeperDialogue.cs):
    //   - поле: ночная синева сверху вниз темнеет, к бокам темнее, сверху под звездой рамки тёплый
    //     отсвет лампы; ступенями с дизерингом. Под планками рамки — тень. В кровавую луну поле краснеет;
    //   - при открытии по латуни проходит блеск;
    //   - камни на рамке и кольце по очереди вспыхивают пиксельной звёздочкой;
    //   - в окне медленно поднимаются редкие пылинки, как в луче маяка;
    //   - кнопка под мышью подчёркивается латунной чертой, она вырастает от середины;
    //     у темы с новым — сиреневая искорка.
    // Всё рисуется пикселями 2x2 по сетке интерфейса, свечение — цветом с A = 0
    public partial class KeeperDialogue
    {
        // ---------- поле ----------
        private const int FillArtW = (PanelWidth - FillInset * 2) / 2;
        private const int FillArtH = 200;
        private const int FillGradientRows = 110;
        private const int FillSteps = 8;
        private const int FillVignetteCols = 30;
        private static readonly Color FillTop = new(30, 33, 70);
        private static readonly Color FillBottom = new(12, 13, 33);
        private static readonly Color LampWarm = new(40, 30, 12);
        private static readonly Color BloodTint = new(255, 170, 175);
        private static Texture2D _fill;

        // ---------- блеск, камни, пылинки ----------
        private const int ShineTicks = 56;
        private const int GlintLife = 22;
        private const int MaxMotes = 9;
        private const int MoteEvery = 20;
        private const int FreshTwinkleEvery = 150;
        private const int FreshTwinkleTicks = 14;
        private static readonly Color GemGlint = new(170, 240, 255);
        private static readonly Color StarGlint = new(255, 240, 190);
        private static readonly Color MoteColor = new(255, 226, 170);
        private static readonly Color BloodMote = new(255, 110, 100);

        // Камни: в координатах кольца иллюминатора и накладок (по листу DialogSheet.png)
        private static readonly Vector2[] RingGems = { new(64f, 11f), new(12f, 63f), new(120f, 63f), new(64f, 119f) };
        private static readonly Vector2 TopStar = new(66f, 26f);     // в FrameTop
        private static readonly Vector2 BottomGem = new(47f, 16f);   // в FrameBottom

        private static int _age;          // тиков с открытия окна
        private static int _glint = -1;   // какой камень сейчас вспыхивает
        private static int _glintAge;
        private static int _glintTimer = 30;

        private struct UiMote
        {
            public Vector2 Pos;     // от угла окна
            public float Phase;
            public int Age, Life;
        }

        private static readonly List<UiMote> _uiMotes = new();
        private static readonly Dictionary<int, float> _hoverAnim = new();
        private static readonly List<int> _hoverKeys = new();

        private static void ResetFx()
        {
            _age = 0;
            _glint = -1;
            _glintTimer = 30;
            _uiMotes.Clear();
            _hoverAnim.Clear();
        }

        private static void UpdateFx()
        {
            _age++;

            // камни
            if (_glint >= 0 && ++_glintAge >= GlintLife)
                _glint = -1;
            if (--_glintTimer <= 0)
            {
                int next = Main.rand.Next(RingGems.Length + 2);
                _glint = next == _glint ? (next + 1) % (RingGems.Length + 2) : next;
                _glintAge = 0;
                _glintTimer = Main.rand.Next(90, 170);
            }

            // пылинки
            for (int i = _uiMotes.Count - 1; i >= 0; i--)
            {
                UiMote m = _uiMotes[i];
                if (++m.Age >= m.Life)
                {
                    _uiMotes.RemoveAt(i);
                    continue;
                }
                m.Pos += new Vector2(MathF.Sin(m.Age * 0.04f + m.Phase) * 0.1f, -0.12f);
                _uiMotes[i] = m;
            }
            if (_age % MoteEvery == 0 && _uiMotes.Count < MaxMotes && _height > 0f)
            {
                _uiMotes.Add(new UiMote
                {
                    Pos = new Vector2(Main.rand.NextFloat(Inset + 6, PanelWidth - Inset - 6), Main.rand.NextFloat(TextTop, _height - BottomClear)),
                    Phase = Main.rand.NextFloat(MathHelper.TwoPi),
                    Life = Main.rand.Next(160, 260)
                });
            }

            // подчёркивание кнопок догоняет наведение
            _hoverKeys.Clear();
            _hoverKeys.AddRange(_hoverAnim.Keys);
            foreach (int id in _hoverKeys)
                _hoverAnim[id] = MathHelper.Clamp(_hoverAnim[id] + (id == _hover ? 1f : -1f) / 6f, 0f, 1f);
            if (_hover >= 0 && !_hoverAnim.ContainsKey(_hover))
                _hoverAnim[_hover] = 1f / 6f;
        }

        private static float BloodShare => Main.bloodMoon && !Main.dayTime ? 1f : 0f;

        // ---------- поле ----------

        private static void DrawFill(SpriteBatch sb, Rectangle panel, float a)
        {
            if (_fill == null || _fill.IsDisposed)
                _fill = BuildFill();

            Color tint = Color.Lerp(Color.White, BloodTint, BloodShare) * a;
            int x = panel.X + FillInset, y = panel.Y + FillInset;
            int rows = (panel.Height - FillInset * 2) / 2;
            int baked = Math.Min(rows, FillArtH);
            sb.Draw(_fill, new Vector2(x, y), new Rectangle(0, 0, FillArtW, baked), tint, 0f, Vector2.Zero, 2f, SpriteEffects.None, 0f);
            if (rows > baked)
                sb.Draw(TextureAssets.MagicPixel.Value, new Rectangle(x, y + baked * 2, FillArtW * 2, (rows - baked) * 2), FillBottom.MultiplyRGBA(tint));

            // Тень от планок рамки на поле: сверху три ряда, по бокам по одному
            Texture2D px = TextureAssets.MagicPixel.Value;
            var inner = new Rectangle(panel.X + Inset, panel.Y + Inset, panel.Width - Inset * 2, panel.Height - Inset * 2);
            for (int r = 0; r < 3; r++)
                sb.Draw(px, new Rectangle(inner.X, inner.Y + r * 2, inner.Width, 2), Color.Black * (0.32f - r * 0.1f) * a);
            sb.Draw(px, new Rectangle(inner.X, inner.Y, 2, inner.Height), Color.Black * 0.2f * a);
            sb.Draw(px, new Rectangle(inner.Right - 2, inner.Y, 2, inner.Height), Color.Black * 0.2f * a);
        }

        private static Texture2D BuildFill()
        {
            var pixels = new Color[FillArtW * FillArtH];
            for (int y = 0; y < FillArtH; y++)
            {
                for (int x = 0; x < FillArtW; x++)
                {
                    float dither = Bayer[(y & 3) * 4 + (x & 3)];
                    float edge = Math.Min(x, FillArtW - 1 - x);
                    float vignette = MathHelper.Clamp(1f - edge / FillVignetteCols, 0f, 1f);
                    float t = Math.Min(1f, y / (float)FillGradientRows + vignette * vignette * 0.4f);
                    Color c = Color.Lerp(FillTop, FillBottom, Quantize(t, FillSteps, dither));

                    // Тёплый отсвет сверху по центру — под звездой рамки, как от лампы
                    float dx = (x - FillArtW / 2f) / 90f, dy = y / 40f;
                    float warm = MathHelper.Clamp(1f - MathF.Sqrt(dx * dx + dy * dy), 0f, 1f);
                    warm = Quantize(warm * warm, 8, dither);
                    c = AddLight(c, LampWarm, warm);
                    c.A = 255;
                    pixels[y * FillArtW + x] = c;
                }
            }
            var texture = new Texture2D(Main.graphics.GraphicsDevice, FillArtW, FillArtH);
            texture.SetData(pixels);
            return texture;
        }

        // ---------- пылинки ----------

        private static void DrawMotes(SpriteBatch sb, Rectangle panel, float a)
        {
            Texture2D px = TextureAssets.MagicPixel.Value;
            Color baseColor = Color.Lerp(MoteColor, BloodMote, BloodShare);
            foreach (UiMote m in _uiMotes)
            {
                float fade = Math.Min(1f, Math.Min(m.Age / 40f, (m.Life - m.Age) / 40f));
                float twinkle = 0.6f + 0.4f * MathF.Sin(m.Age * 0.11f + m.Phase);
                Vector2 at = Snap(new Vector2(panel.X, panel.Y) + m.Pos);
                if (at.Y < panel.Y + Inset + 4 || at.Y > panel.Bottom - Inset - 4)
                    continue;
                sb.Draw(px, new Rectangle((int)at.X, (int)at.Y, 2, 2), Glow(baseColor, 0.28f * fade * twinkle * a));
            }
        }

        // ---------- блеск по латуни при открытии ----------

        private static void DrawShine(SpriteBatch sb, Rectangle panel, Vector2 port, Rectangle plate, float a)
        {
            int t = _age - OpenTicks + 4;
            if (t < 0 || t >= ShineTicks)
                return;
            float k = t / (float)ShineTicks;
            k = k * k * (3f - 2f * k);
            int cx = (int)(panel.X - 40 + (panel.Width + 80) * k);
            cx -= cx % 2;
            float fade = MathF.Sin(k * MathF.PI);

            // Три полосы: широкий мягкий ореол, полоса и яркая середина — блик по латуни
            var portRect = new Rectangle((int)port.X, (int)port.Y, Porthole.Width, Porthole.Height);
            for (int band = 0; band < 3; band++)
            {
                int half = band == 0 ? 24 : band == 1 ? 10 : 4;
                float strength = (band == 0 ? 0.18f : band == 1 ? 0.3f : 0.4f) * fade * a;
                var strip = new Rectangle(cx - half, panel.Y - 40, half * 2, panel.Height + 80);
                DrawFrame(sb, panel, Glow(Color.White, strength), strip);
                Blit(sb, _sheet.Value, portRect, Porthole, Glow(Color.White, strength), strip);
                ThreeSliceClipped(sb, plate, Glow(Color.White, strength), strip);
            }
        }

        // ---------- камни ----------

        private static void DrawGlint(SpriteBatch sb, Rectangle panel, Vector2 port, float a)
        {
            if (_glint < 0)
                return;

            Vector2 at;
            Color color = GemGlint;
            int cx = panel.X + panel.Width / 2;
            cx -= cx % 2;
            if (_glint < RingGems.Length)
                at = port + RingGems[_glint];
            else if (_glint == RingGems.Length)
            {
                at = new Vector2(cx + TopOrnX, panel.Y + TopOrnY) + TopStar;
                color = StarGlint;
            }
            else
                at = new Vector2(cx + BottomOrnX, panel.Bottom + BottomOrnY) + BottomGem;

            float life = MathF.Sin(MathF.PI * _glintAge / GlintLife);
            int arm = (int)MathF.Round(life * 3f) * 2;
            DrawPixelStar(sb, Snap(at), arm, color, life * a);
        }

        // Пиксельная звёздочка: середина 2x2 и четыре луча длиной arm
        private static void DrawPixelStar(SpriteBatch sb, Vector2 center, int arm, Color color, float alpha, Color? core = null)
        {
            if (alpha <= 0.02f)
                return;
            Texture2D px = TextureAssets.MagicPixel.Value;
            int x = (int)center.X - 1, y = (int)center.Y - 1;
            sb.Draw(px, new Rectangle(x, y, 2, 2), Glow(core ?? Color.White, alpha));
            if (arm <= 0)
                return;
            Color c = Glow(color, alpha * 0.85f);
            sb.Draw(px, new Rectangle(x - arm, y, arm, 2), c);
            sb.Draw(px, new Rectangle(x + 2, y, arm, 2), c);
            sb.Draw(px, new Rectangle(x, y - arm, 2, arm), c);
            sb.Draw(px, new Rectangle(x, y + 2, 2, arm), c);
        }

        // ---------- кнопки ----------

        private static void DrawButtonDecor(SpriteBatch sb, Button b, int x, int rowY, Vector2 size, bool hover, float a)
        {
            Texture2D px = TextureAssets.MagicPixel.Value;
            _hoverAnim.TryGetValue(b.Id, out float k);
            if (hover && k <= 0f)
                k = 1f / 6f;
            if (k > 0f)
            {
                float e = 1f - (1f - k) * (1f - k);
                int w = (int)(size.X * e / 2f) * 2;
                int mid = x + (hover ? 2 : 0) + (int)(size.X / 2f);
                mid -= mid % 2;
                int y = rowY + (int)size.Y - 6;
                y -= y % 2;
                sb.Draw(px, new Rectangle(mid - w / 2, y, w, 2), DividerLight * (0.9f * a));
                sb.Draw(px, new Rectangle(mid - w / 2, y + 2, w, 2), DividerColor * (0.7f * a));
            }

            // Есть новое: сиреневая точка дышит, изредка вспыхивает звёздочкой
            if (b.Fresh && !hover)
            {
                float pulse = 0.5f + 0.5f * MathF.Sin(_time * 0.07f + b.Id);
                int cycle = (_time + b.Id * 37) % FreshTwinkleEvery;
                int arm = cycle < FreshTwinkleTicks ? (int)MathF.Round(MathF.Sin(MathF.PI * cycle / FreshTwinkleTicks) * 2f) * 2 : 0;
                var at = Snap(new Vector2(x + size.X + 6f, rowY + 6f));
                DrawPixelStar(sb, at, arm, AccentColor, (0.4f + 0.4f * pulse + (arm > 0 ? 0.2f : 0f)) * a, AccentColor);
            }
        }

        // ---------- общее ----------

        // Табличка имени (три части, как ThreeSlice), обрезанная по полосе
        private static void ThreeSliceClipped(SpriteBatch sb, Rectangle r, Color col, Rectangle clip)
        {
            Texture2D tex = _sheet.Value;
            Rectangle s = Nameplate;
            int c = PlateCap, tw = s.Width, th = s.Height;
            Blit(sb, tex, new Rectangle(r.X, r.Y, c, th), new Rectangle(s.X, s.Y, c, th), col, clip);
            Blit(sb, tex, new Rectangle(r.X + c, r.Y, r.Width - 2 * c, th), new Rectangle(s.X + c, s.Y, tw - 2 * c, th), col, clip);
            Blit(sb, tex, new Rectangle(r.Right - c, r.Y, c, th), new Rectangle(s.X + tw - c, s.Y, c, th), col, clip);
        }

        // Кусок листа в прямоугольник, обрезанный по clip. Растянутые части (средние полосы рамки)
        // однородны, поэтому при обрезке их источник не меняется; части 1:1 сдвигаются вместе с обрезкой
        private static void Blit(SpriteBatch sb, Texture2D tex, Rectangle dest, Rectangle src, Color col, Rectangle? clip,
            SpriteEffects effects = SpriteEffects.None)
        {
            if (clip == null)
            {
                sb.Draw(tex, dest, src, col, 0f, Vector2.Zero, effects, 0f);
                return;
            }
            Rectangle d = Rectangle.Intersect(dest, clip.Value);
            if (d.Width <= 0 || d.Height <= 0)
                return;
            Rectangle s = src;
            if (dest.Width == src.Width)
            {
                int dx = effects.HasFlag(SpriteEffects.FlipHorizontally) ? dest.Right - d.Right : d.X - dest.X;
                s.X += dx;
                s.Width = d.Width;
            }
            if (dest.Height == src.Height)
            {
                s.Y += d.Y - dest.Y;
                s.Height = d.Height;
            }
            sb.Draw(tex, d, s, col, 0f, Vector2.Zero, effects, 0f);
        }

        private static Color Glow(Color color, float alpha)
        {
            Color c = color * MathHelper.Clamp(alpha, 0f, 1f);
            c.A = 0;
            return c;
        }
    }
}
