using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Common.Systems.Fishing
{
    // Согнутые версии спрайта удочки. Удочка в руке лежит по диагонали: рукоять внизу слева,
    // кончик вверху справа. Изгиб — сдвиг столбцов арт-пикселей вниз (к рыбе) или вверх
    // (кончик отстаёт на хлёсте) по кривой балки: рукоять стоит, к кончику сдвиг растёт
    // квадратично. Сдвигаются целые арт-пиксели (2x2), поэтому согнутая удочка остаётся
    // чётким пиксель-артом, а не размытым поворотом. Холст выше исходного на запас изгиба
    // сверху и снизу; исходная картинка лежит в нём со сдвигом Margin.
    // Уровней изгиба Levels в каждую сторону, текстуры строятся по требованию и кэшируются
    public static class RodBendTextures
    {
        public const int Levels = 8;
        private const int ArtPixel = 2;

        // Не гнётся нижняя часть удочки до этой доли длины — там рука и катушка
        private const float StiffShare = 0.3f;

        // Наибольший сдвиг кончика — доля высоты спрайта
        private const float MaxDeflectShare = 0.22f;

        private static readonly Dictionary<int, Texture2D> Cache = new();

        public static void Unload()
        {
            List<Texture2D> textures = new(Cache.Values);
            Cache.Clear();
            Main.QueueMainThreadAction(() =>
            {
                foreach (Texture2D texture in textures)
                    texture.Dispose();
            });
        }

        public static int Level(float bend) => (int)MathF.Round(MathHelper.Clamp(bend, -1f, 1f) * Levels);

        // Запас холста сверху и снизу в пикселях: наибольший сдвиг кончика
        public static int Margin(Texture2D source)
            => Math.Max(1, (int)MathF.Round(source.Height / ArtPixel * MaxDeflectShare)) * ArtPixel;

        // На сколько пикселей уходит вниз кончик (правый край спрайта) при изгибе bend
        public static float TipDrop(Texture2D source, float bend) => ShiftArt(Level(bend), 1f, Margin(source) / ArtPixel) * ArtPixel;

        // Согнутая текстура или null, если гнуть нечего. Вызывать только из отрисовки (главный поток)
        public static Texture2D Get(int itemType, Texture2D source, int level)
        {
            if (level == 0 || source == null || source.Width < ArtPixel * 4)
                return null;

            int key = itemType * (Levels * 2 + 1) + level + Levels;
            if (Cache.TryGetValue(key, out Texture2D cached))
                return cached;

            Texture2D bent = Build(source, level);
            Cache[key] = bent;
            return bent;
        }

        private static Texture2D Build(Texture2D source, int level)
        {
            int width = source.Width;
            int height = source.Height;
            int margin = Margin(source);
            var pixels = new Color[width * height];
            source.GetData(pixels);

            int outHeight = height + margin * 2;
            var result = new Color[width * outHeight];
            int columns = width / ArtPixel;
            int maxArt = margin / ArtPixel;
            for (int column = 0; column < columns; column++)
            {
                float along = columns <= 1 ? 0f : column / (float)(columns - 1);
                int shift = ShiftArt(level, along, maxArt) * ArtPixel;
                for (int x = column * ArtPixel; x < (column + 1) * ArtPixel && x < width; x++)
                {
                    for (int y = 0; y < height; y++)
                    {
                        Color color = pixels[y * width + x];
                        if (color.A == 0)
                            continue;
                        int target = y + margin + shift;
                        if (target >= 0 && target < outHeight)
                            result[target * width + x] = color;
                    }
                }
            }

            var texture = new Texture2D(Main.instance.GraphicsDevice, width, outHeight);
            texture.SetData(result);
            return texture;
        }

        // Сдвиг столбца в арт-пикселях: along — доля длины от рукояти (0) до кончика (1)
        private static int ShiftArt(int level, float along, int maxArt)
        {
            float flex = MathF.Max(0f, (along - StiffShare) / (1f - StiffShare));
            return (int)MathF.Round(maxArt * flex * flex * level / Levels);
        }
    }

    public class RodBendTexturesLoader : ModSystem
    {
        public override void Unload() => RodBendTextures.Unload();
    }
}
