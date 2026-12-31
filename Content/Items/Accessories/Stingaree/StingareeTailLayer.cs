using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.DataStructures;
using Terraria.ModLoader;
using SoADev.Common.Players;

namespace SoADev.Content.Items.Accessories
{
    // Хвост Хвостокола за спиной героя: гнётся как угодно, поэтому не спрайт, а растр по узлам StingareePlayer.
    // Палитра, светотень круглого хвоста, золотые кольца и форма жала — как у самого ската (Stingray.png).
    // Кадр собирается в одну текстуру на героя: пиксели поштучно стоили бы сотни вызовов отрисовки
    public class StingareeTailLayer : PlayerDrawLayer
    {
        private const int Side = 144;                  // поле растра, арт-пиксели: хватает вытянутому хвосту в любую сторону
        private const int ArtPixel = 2;
        private const int Margin = 13;                 // жало и обводка вокруг крайнего узла
        private const int StepsPerLink = 14;
        private const float SampleStep = 0.35f;
        private const float RestLength = 28f;          // при такой длине хвост обычной толщины, вытянутый тоньше
        private const int SelfLight = 45;              // темнее не бывает: синее в чёрной воде пропало бы

        private const float StingLength = 8.5f;
        private const float StingWidth = 2.7f;

        private static readonly Color Navy = new(20, 31, 63);
        private static readonly Color Indigo = new(50, 50, 136);
        private static readonly Color Wine = new(90, 32, 30);
        private static readonly Color[] Skin = [Navy, Indigo, new(8, 81, 200), new(70, 137, 218), new(182, 194, 252), new(197, 239, 254)];
        private static readonly Color[] Horn = [Wine, new(210, 167, 169), new(219, 178, 122), new(255, 251, 187), Color.White];
        private static readonly float[] Rings = [0.74f, 0.83f, 0.9f];
        private static readonly Vector3 LightWay = new(-0.5f, -0.36f, 0.79f);

        private struct Cell
        {
            public bool Filled;
            public bool Gold;
            public float Tone;
            public float Along;                        // 0 — корень, 1 — конец хвоста, жало ещё выше
        }

        private static readonly Cell[] Cells = new Cell[Side * Side];
        private static readonly Color[] Pixels = new Color[Side * Side * ArtPixel * ArtPixel];
        private static readonly Vector2[] Path = new Vector2[(StingareePlayer.NodeCount - 1) * StepsPerLink + 1];
        private static readonly Texture2D[] Sheets = new Texture2D[Main.maxPlayers + 1];

        public override void Unload()
        {
            Main.QueueMainThreadAction(() =>
            {
                foreach (Texture2D sheet in Sheets)
                    sheet?.Dispose();
                Array.Clear(Sheets);
            });
        }

        public override Position GetDefaultPosition() => PlayerDrawLayers.BeforeFirstVanillaLayer;

        public override bool GetDefaultVisibility(PlayerDrawSet drawInfo) => drawInfo.shadow == 0f && !drawInfo.headOnlyRender
            && !Main.gameMenu && !drawInfo.drawPlayer.dead && drawInfo.drawPlayer.GetModPlayer<StingareePlayer>().Out > 0f;

        protected override void Draw(ref PlayerDrawSet drawInfo)
        {
            Player player = drawInfo.drawPlayer;
            var tail = player.GetModPlayer<StingareePlayer>();

            // Середина героя — узел сетки арт-пикселей, на той же сетке стоит его спрайт
            var axes = new Vector2(player.direction, player.gravDir);
            float length = BuildPath(tail.Nodes, axes);
            Rectangle area = Bounds();
            if (area.Width > Side || area.Height > Side)
                return;

            Array.Clear(Cells, 0, area.Width * area.Height);
            float girth = Math.Clamp(MathF.Sqrt(RestLength / length), 0.8f, 1f) * tail.Out;
            StampTail(area, length, girth, player.gravDir);
            StampSting(area, tail.Out, player.gravDir);
            Paint(area);

            ref Texture2D sheet = ref Sheets[player.whoAmI];
            if (sheet == null || sheet.IsDisposed)
                sheet = new Texture2D(Main.graphics.GraphicsDevice, Side * ArtPixel, Side * ArtPixel);
            var source = new Rectangle(0, 0, area.Width * ArtPixel, area.Height * ArtPixel);
            sheet.SetData(0, source, Pixels, 0, source.Width * source.Height);

            Vector2 center = (drawInfo.Position + player.Size / 2f - Main.screenPosition).Floor();
            drawInfo.DrawDataCache.Add(new DrawData(sheet, center + area.TopLeft() * ArtPixel, source, Lit(drawInfo.colorArmorBody), 0f,
                Vector2.Zero, 1f, SpriteEffects.None)
            {
                shader = tail.Dye
            });
        }

        // Невидимость и мигание после удара остаются: порог яркости умножен на прозрачность
        private static Color Lit(Color color)
        {
            int least = SelfLight * color.A / 255;
            return new Color(Math.Max(color.R, least), Math.Max(color.G, least), Math.Max(color.B, least), (int)color.A);
        }

        // Плавная кривая через узлы, арт-пиксели от середины героя. Возвращает её длину
        private static float BuildPath(ReadOnlySpan<Vector2> nodes, Vector2 axes)
        {
            float length = 0f;
            Path[0] = nodes[0] * axes / ArtPixel;
            for (int i = 1; i < Path.Length; i++)
            {
                int link = Math.Min((i - 1) / StepsPerLink, nodes.Length - 2);
                Vector2 from = nodes[link], to = nodes[link + 1];
                Vector2 before = link > 0 ? nodes[link - 1] : from * 2f - to;
                Vector2 after = link + 2 < nodes.Length ? nodes[link + 2] : to * 2f - from;
                Path[i] = Vector2.CatmullRom(before, from, to, after, (i - link * StepsPerLink) / (float)StepsPerLink) * axes / ArtPixel;
                length += Vector2.Distance(Path[i - 1], Path[i]);
            }
            return Math.Max(length, 1f);
        }

        private static Rectangle Bounds()
        {
            Vector2 least = Path[0], most = Path[0];
            foreach (Vector2 point in Path)
            {
                least = Vector2.Min(least, point);
                most = Vector2.Max(most, point);
            }
            int x = (int)MathF.Floor(least.X) - Margin, y = (int)MathF.Floor(least.Y) - Margin;
            return new Rectangle(x, y, (int)MathF.Ceiling(most.X) + Margin - x, (int)MathF.Ceiling(most.Y) + Margin - y);
        }

        private static Vector2 Heading(int i)
            => (Path[Math.Min(i + 1, Path.Length - 1)] - Path[Math.Max(i - 1, 0)]).SafeNormalize(Vector2.UnitX);

        // Круглый хвост: каждая клетка поперёк него получает тон по наклону поверхности к свету
        private static void StampTail(Rectangle area, float length, float girth, float gravity)
        {
            float walked = 0f, next = 0f;
            for (int i = 1; i < Path.Length; i++)
            {
                float link = Vector2.Distance(Path[i - 1], Path[i]);
                for (; next <= walked + link; next += SampleStep)
                {
                    float part = link > 0f ? (next - walked) / link : 0f;
                    float along = next / length;
                    Vector2 way = Vector2.Lerp(Heading(i - 1), Heading(i), part).SafeNormalize(Vector2.UnitX);
                    float radius = (1.25f * MathF.Pow(Math.Max(0f, 1f - along), 1.8f) + 0.8f) * girth;
                    StampSlice(area, Vector2.Lerp(Path[i - 1], Path[i], part), way, radius, along, IsRing(along, length), gravity);
                }
                walked += link;
            }
        }

        private static bool IsRing(float along, float length)
        {
            foreach (float ring in Rings)
                if (Math.Abs(along - ring) < 0.7f / length)
                    return true;
            return false;
        }

        private static void StampSlice(Rectangle area, Vector2 at, Vector2 way, float radius, float along, bool gold, float gravity)
        {
            float shade = gold ? 0.42f : 0.22f - 0.06f * along;
            float light = gold ? 0.35f : 0.44f;
            for (int y = (int)MathF.Floor(at.Y - 3f); y <= at.Y + 3f; y++)
            {
                for (int x = (int)MathF.Floor(at.X - 3f); x <= at.X + 3f; x++)
                {
                    var offset = new Vector2(x + 0.5f - at.X, y + 0.5f - at.Y);
                    float across = (offset.Y * way.X - offset.X * way.Y) / radius;
                    if (Math.Abs(Vector2.Dot(offset, way)) > 0.75f || Math.Abs(across) > 1f)
                        continue;
                    var normal = new Vector3(-way.Y * across, way.X * across * gravity, MathF.Sqrt(1f - across * across));
                    float tone = shade + light * Math.Clamp(Vector3.Dot(normal, LightWay), -0.4f, 1f);
                    Put(area, x, y, new Cell { Filled = true, Gold = gold, Tone = tone, Along = along });
                }
            }
        }

        // Наконечник с двумя зубцами разной длины
        private static void StampSting(Rectangle area, float size, float gravity)
        {
            Vector2 at = Path[^1], way = Heading(Path.Length - 1);
            var bright = new Vector2(way.Y, -way.X);
            if (bright.X * LightWay.X + bright.Y * gravity * LightWay.Y < 0f)
                bright = -bright;
            float length = StingLength * size, width = StingWidth * size;
            for (int y = (int)MathF.Floor(at.Y) - Margin + 2; y <= at.Y + Margin - 2; y++)
            {
                for (int x = (int)MathF.Floor(at.X) - Margin + 2; x <= at.X + Margin - 2; x++)
                {
                    var offset = new Vector2(x + 0.5f - at.X, y + 0.5f - at.Y);
                    float along = Vector2.Dot(offset, way), across = Vector2.Dot(offset, bright);
                    float off = Math.Abs(across);
                    bool blade = along > 0f && along < length && off < width * MathF.Pow(1f - along / length, 0.8f);
                    bool barb = along <= 0f && along >= -1.53f * size * (off - 0.7f) && off > 0.7f && off < (across > 0f ? 2.8f : 2.4f) * size;
                    if (!blade && !barb)
                        continue;
                    float tone = (across > 0.15f ? 0.72f : 0.44f) - (along < 0.6f ? 0.18f : 0f) + (along > length * 0.72f ? 0.2f : 0f);
                    Put(area, x, y, new Cell { Filled = true, Gold = true, Tone = tone, Along = 1.2f });
                }
            }
        }

        private static void Put(Rectangle area, int x, int y, Cell cell)
        {
            if (area.Contains(x, y))
                Cells[(y - area.Y) * area.Width + x - area.X] = cell;
        }

        private static Cell At(Rectangle area, int x, int y)
            => x < 0 || y < 0 || x >= area.Width || y >= area.Height ? default : Cells[y * area.Width + x];

        private static void Paint(Rectangle area)
        {
            int stride = area.Width * ArtPixel;
            for (int y = 0; y < area.Height; y++)
            {
                for (int x = 0; x < area.Width; x++)
                {
                    Color color = Shade(At(area, x, y), At(area, x + 1, y), At(area, x - 1, y), At(area, x, y + 1), At(area, x, y - 1));
                    int corner = y * ArtPixel * stride + x * ArtPixel;
                    Pixels[corner] = Pixels[corner + 1] = Pixels[corner + stride] = Pixels[corner + stride + 1] = color;
                }
            }
        }

        private static Color Shade(Cell cell, Cell right, Cell left, Cell below, Cell above)
        {
            if (!cell.Filled)
            {
                // Обводка: у золота бордовая, у кожи тёмная, на освещённой стороне светлее
                if (!right.Filled && !left.Filled && !below.Filled && !above.Filled)
                    return Color.Transparent;
                if (right.Gold || left.Gold || below.Gold || above.Gold)
                    return Wine;
                return above.Filled || left.Filled ? Navy : Indigo;
            }

            // Ближнее к жалу лежит поверх: под ним тёмная щель
            const float Overlap = 0.13f;
            float over = Math.Max(Math.Max(right.Along, left.Along), Math.Max(below.Along, above.Along));
            if (over > cell.Along + Overlap)
                return cell.Gold ? Wine : Navy;
            Color[] ramp = cell.Gold ? Horn : Skin;
            return ramp[(int)Math.Clamp(MathF.Round(cell.Tone * (ramp.Length - 1)), 0f, ramp.Length - 1f)];
        }
    }
}
