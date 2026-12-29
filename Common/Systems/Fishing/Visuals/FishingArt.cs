using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria.ModLoader;
using SoADev.Common.UI;

namespace SoADev.Common.Systems.Fishing
{
    // Спрайты рыбалки (Assets/Textures/Fishing) и рисование рыбы столбиками: тело гнётся волной
    // от головы к хвосту и поворачивается, не сходя с пиксельной сетки. Все рыбы смотрят вправо
    public static class FishingArt
    {
        private const string Folder = "SoADev/Assets/Textures/Fishing/";
        private const int Px = PixelMask.ArtPixel;

        private static Asset<Texture2D> _shadows, _predator, _fin, _chest, _hud;

        public static Texture2D Shadows => Get(ref _shadows, "FishShadows");
        public static Texture2D Predator => Get(ref _predator, "FishPredator");
        public static Texture2D Fin => Get(ref _fin, "PredatorFin");
        public static Texture2D Chest => Get(ref _chest, "SnaggedChest");
        public static Texture2D Hud => Get(ref _hud, "FishingHud");

        public static Texture2D Get(ref Asset<Texture2D> asset, string name)
            => (asset ??= ModContent.Request<Texture2D>(Folder + name, AssetRequestMode.ImmediateLoad)).Value;

        // Тени рыб: ячейка 48x22 арт-пикселя, голова у правого края. Строки: обычная, брюхом
        // вверх, для лавы
        private const int CellWidth = 48 * Px;
        private const int CellHeight = 22 * Px;
        private static readonly int[] Lengths = { 25 * Px, 35 * Px, 48 * Px };
        private const int TiredRow = 1;
        private const int MoltenRow = 2;

        public static Rectangle FishFrame(FishTier tier, bool tired, bool molten)
        {
            int size = tier switch
            {
                FishTier.VeryRare or FishTier.Legendary => 2,
                FishTier.Rare => 1,
                _ => 0,
            };
            int row = tired ? TiredRow : molten ? MoltenRow : 0;
            return new Rectangle((size + 1) * CellWidth - Lengths[size], row * CellHeight, Lengths[size], CellHeight);
        }

        // Пасть: 0 — закрыта, 2 — распахнута
        public static Rectangle PredatorFrame(int jaw) => new(0, jaw * 30 * Px, 68 * Px, 30 * Px);

        // Стекло иллюминатора: рисуем только то, что внутри круга
        public readonly record struct Round(Vector2 Center, float Radius);

        // facing: 1 — вправо, -1 — влево, между ними рыба разворачивается и сужается.
        // tilt — уклон носом вниз (плюс), beat — фаза хвоста, sway — размах хвоста в пикселях
        public static void DrawFish(SpriteBatch sb, Texture2D texture, Rectangle frame, Vector2 center, float facing,
            float tilt, float beat, float sway, Color color, bool bellyUp = false, Round? glass = null)
        {
            int length = frame.Width / Px;
            int shown = Math.Max(4, (int)MathF.Round(length * MathF.Abs(facing)));
            int side = facing < 0f ? -1 : 1;
            for (int c = 0; c < shown; c++)
            {
                int column = c * length / shown;
                float tail = 1f - column / (float)length;
                float along = (c - shown / 2f) * Px;
                float bend = sway * tail * MathF.Sqrt(tail) * MathF.Sin(beat - tail * 3.4f);
                int x = PixelMask.Even(center.X + along * side);
                int y = PixelMask.Even(center.Y + tilt * along + bend - frame.Height / 2f);
                DrawColumn(sb, texture, new Rectangle(frame.X + column * Px, frame.Y, Px, frame.Height), x, y, color, bellyUp, glass);
            }
        }

        private static void DrawColumn(SpriteBatch sb, Texture2D texture, Rectangle source, int x, int y, Color color,
            bool flip, Round? glass)
        {
            if (glass is Round round)
            {
                float dx = x + 1f - round.Center.X;
                float reach = round.Radius * round.Radius - dx * dx;
                if (reach <= 0f)
                    return;
                int half = PixelMask.Even(MathF.Sqrt(reach));
                int middle = PixelMask.Even(round.Center.Y);
                int cutTop = Math.Max(0, middle - half - y);
                int cutBottom = Math.Max(0, y + source.Height - (middle + half));
                if (cutTop + cutBottom >= source.Height)
                    return;
                source.Y += flip ? cutBottom : cutTop;
                source.Height -= cutTop + cutBottom;
                y += cutTop;
            }
            sb.Draw(texture, new Vector2(x, y), source, color, 0f, Vector2.Zero, 1f,
                flip ? SpriteEffects.FlipVertically : SpriteEffects.None, 0f);
        }
    }
}
