using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.ModLoader;

namespace SoADev.Common.Graphics
{
    // Маска свечения, вырезанная из самого спрайта по цвету пикселей: светится то, что нарисовано
    // «светящимися» цветами (стекло иллюминатора, глаза). Отдельный _Glow.png не нужен, и
    // перерисованный спрайт сам даёт новую маску. Маска того же размера, что исходник, —
    // рисуется тем же кадром и тем же преобразованием поверх.
    // Только клиент, создаётся при первой отрисовке
    public sealed class RuntimeGlowMask : ModSystem
    {
        private static readonly Dictionary<(Texture2D, string), Texture2D> Cache = new();

        // key — имя предиката: у одного спрайта может быть несколько масок.
        // minCluster — пятна меньше стольких пикселей (связных по сторонам) не светятся: одинокий
        // пиксель того же цвета на броне — это патина, а не стекло
        public static Texture2D Get(Texture2D source, string key, Func<Color, bool> glows, int minCluster = 0)
        {
            if (source == null || source.IsDisposed)
                return null;
            if (Cache.TryGetValue((source, key), out Texture2D mask) && !mask.IsDisposed)
                return mask;

            Color[] pixels = new Color[source.Width * source.Height];
            source.GetData(pixels);
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].A == 0 || !glows(pixels[i]))
                    pixels[i] = Color.Transparent;
            }
            if (minCluster > 1)
                DropSmallClusters(pixels, source.Width, source.Height, minCluster);
            mask = new Texture2D(Main.graphics.GraphicsDevice, source.Width, source.Height);
            mask.SetData(pixels);
            Cache[(source, key)] = mask;
            return mask;
        }

        private static void DropSmallClusters(Color[] pixels, int width, int height, int minCluster)
        {
            bool[] seen = new bool[pixels.Length];
            Stack<int> open = new();
            List<int> cluster = new();
            for (int start = 0; start < pixels.Length; start++)
            {
                if (seen[start] || pixels[start].A == 0)
                    continue;
                cluster.Clear();
                open.Push(start);
                seen[start] = true;
                while (open.Count > 0)
                {
                    int i = open.Pop();
                    cluster.Add(i);
                    int x = i % width;
                    int y = i / width;
                    TryVisit(x - 1, y);
                    TryVisit(x + 1, y);
                    TryVisit(x, y - 1);
                    TryVisit(x, y + 1);
                }
                if (cluster.Count < minCluster)
                {
                    foreach (int i in cluster)
                        pixels[i] = Color.Transparent;
                }
            }

            void TryVisit(int x, int y)
            {
                if (x < 0 || y < 0 || x >= width || y >= height)
                    return;
                int i = y * width + x;
                if (seen[i] || pixels[i].A == 0)
                    return;
                seen[i] = true;
                open.Push(i);
            }
        }

        public override void Unload()
        {
            if (Main.dedServ)
                return;
            Main.QueueMainThreadAction(() =>
            {
                foreach (Texture2D mask in Cache.Values)
                    mask.Dispose();
                Cache.Clear();
            });
        }
    }
}
