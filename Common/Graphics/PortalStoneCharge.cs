using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria.GameContent;
using SoADev.Content.Items.Tools;

namespace SoADev.Common.Graphics
{
    // Перезарядка Портального камня прямо на его иконке, обе — по часовой стрелке от верха.
    // Телепорт: червоточина в проёме гаснет и разгорается заново. Новый портал: по кромке камня
    // бежит фиолетовый свет. Готово — проём или кромка вспыхивают, и камень снова обычный.
    // Проём и кромка берутся из самого спрайта: проём — то, что меняется от кадра к кадру,
    // кромка — крайние пиксели. Перерисованный камень сам даст новую разметку
    public static class PortalStoneCharge
    {
        private const int ArtPx = 2;
        private const float HeadTurn = 0.07f;            // светлая голова бегущей кромки, доля круга

        private static readonly Color HoleDark = new(20, 14, 34);
        private static readonly Color RimLit = new(150, 84, 246);
        private static readonly Color RimHead = new(236, 214, 255);
        private static readonly Color Flash = new(244, 230, 255);

        private static Texture2D mapped;
        private static readonly List<(Vector2 At, float Turn)> Hole = new();
        private static readonly List<(Vector2 At, float Turn)> Rim = new();

        // teleport и open — сколько уже зарядилось (1 — готово), вспышки — от 1 к 0.
        // topLeft — угол кадра на экране, scale — масштаб иконки
        public static void Draw(SpriteBatch sb, Texture2D sheet, Vector2 topLeft, float scale, float alpha,
            float teleport, float open, float teleportFlash, float openFlash)
        {
            if (teleport >= 1f && open >= 1f && teleportFlash <= 0f && openFlash <= 0f)
                return;
            if (mapped != sheet)
                Map(sheet);

            foreach ((Vector2 at, float turn) in Hole)
            {
                if (turn >= teleport)
                    Pixel(at, HoleDark * 0.86f);
                else if (teleportFlash > 0f)
                    Pixel(at, Flash * teleportFlash);
            }
            foreach ((Vector2 at, float turn) in Rim)
            {
                if (open < 1f && turn < open)
                    Pixel(at, Color.Lerp(RimHead, RimLit, Math.Min(1f, (open - turn) / HeadTurn)));
                else if (openFlash > 0f)
                    Pixel(at, Color.Lerp(RimLit, RimHead, openFlash) * openFlash);
            }

            void Pixel(Vector2 at, Color color)
                => sb.Draw(TextureAssets.MagicPixel.Value, topLeft + at * scale, new Rectangle(0, 0, 1, 1), color * alpha,
                    0f, Vector2.Zero, ArtPx * scale, SpriteEffects.None, 0f);
        }

        private static void Map(Texture2D sheet)
        {
            mapped = sheet;
            Hole.Clear();
            Rim.Clear();
            var pixels = new Color[sheet.Width * sheet.Height];
            sheet.GetData(pixels);
            int width = sheet.Width;
            int height = sheet.Height / PortalStone.FrameCount;

            var hole = new List<Vector2>();
            var rim = new List<Vector2>();
            for (int y = 0; y < height; y += ArtPx)
            {
                for (int x = 0; x < width; x += ArtPx)
                {
                    if (!Solid(x, y))
                        continue;
                    if (Moves(x, y))
                        hole.Add(new Vector2(x, y));
                    else if (!Solid(x - ArtPx, y) || !Solid(x + ArtPx, y) || !Solid(x, y - ArtPx) || !Solid(x, y + ArtPx))
                        rim.Add(new Vector2(x, y));
                }
            }
            Wind(hole, Hole);
            Wind(rim, Rim);

            bool Solid(int x, int y) => x >= 0 && y >= 0 && x < width && y < height && pixels[y * width + x].A > 0;

            bool Moves(int x, int y)
            {
                for (int f = 1; f < PortalStone.FrameCount; f++)
                {
                    if (pixels[(f * height + y) * width + x] != pixels[y * width + x])
                        return true;
                }
                return false;
            }
        }

        // Пиксели по часовой стрелке от верха; доля круга — по порядку, чтобы загорались равномерно
        private static void Wind(List<Vector2> from, List<(Vector2, float)> to)
        {
            if (from.Count == 0)
                return;
            Vector2 center = Vector2.Zero;
            foreach (Vector2 at in from)
                center += at / from.Count;
            from.Sort((a, b) => Angle(a).CompareTo(Angle(b)));
            for (int i = 0; i < from.Count; i++)
                to.Add((from[i], i / (float)from.Count));

            float Angle(Vector2 at)
            {
                if (Vector2.Distance(at, center) < ArtPx / 2f)
                    return MathHelper.TwoPi;             // середина — последней
                float angle = MathF.Atan2(at.X - center.X, center.Y - at.Y);
                return angle < 0f ? angle + MathHelper.TwoPi : angle;
            }
        }
    }
}
