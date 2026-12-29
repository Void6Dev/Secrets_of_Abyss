using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace SoADev.Content.Tiles.Furniture
{
    // Бочка с вином: открытый верх, поэтому на неё ничего не ставится,
    // а сама она ставится на пол, платформу, дубовую бочку или на стык двух дубовых.
    // Вино живое (WineSurface), разбитая бочка плещет вином
    public class WineCask_tile : ModTile
    {
        public override void SetStaticDefaults()
        {
            Main.tileFrameImportant[Type] = true;
            Main.tileNoAttach[Type] = true;
            Main.tileLavaDeath[Type] = true;

            TileID.Sets.DisableSmartCursor[Type] = true;

            DustType = DustID.WoodFurniture;
            AddMapEntry(new Color(140, 26, 56), CreateMapEntryName());

            CaskTiles.SetupObjectData();
            TileObjectData.addTile(Type);
        }

        public override void NumDust(int i, int j, bool fail, ref int num) => num = fail ? 1 : 3;


        // Кэш тайлов обновляется 15 раз в секунду, а вину нужен каждый кадр:
        // поверхность дорисовывается в SpecialDraw. Точка одна на бочку — её левый верхний тайл
        public override void DrawEffects(int i, int j, SpriteBatch spriteBatch, ref TileDrawInfo drawData)
        {
            Tile tile = Main.tile[i, j];
            if (tile.TileFrameX % CaskTiles.StyleWidth == 0 && tile.TileFrameY == 0)
                Main.instance.TilesRenderer.AddSpecialPoint(i, j, TileDrawing.TileCounterType.CustomNonSolid);
        }

        public override void SpecialDraw(int i, int j, SpriteBatch spriteBatch)
        {
            Tile tile = Main.tile[i, j];
            if (tile.HasTile && tile.TileType == Type)
                WineSurface.Draw(i, j, spriteBatch);
        }

        // Вино выплёскивается из открытого верха
        public override void KillMultiTile(int i, int j, int frameX, int frameY)
        {
            Vector2 mouth = new Vector2(i * 16 + 8, j * 16 + 4);
            SoundEngine.PlaySound(SoundID.SplashWeak, mouth + new Vector2(8f, 0f));
            for (int k = 0; k < 16; k++)
            {
                Dust dust = Dust.NewDustDirect(mouth, 16, 4, DustID.Water_BloodMoon,
                    Main.rand.NextFloat(-1.6f, 1.6f), Main.rand.NextFloat(-3f, -1f), 0, WineSurface.SpillTint);
                dust.scale = Main.rand.NextFloat(0.9f, 1.25f);
            }
        }
    }

    // Поверхность вина: один ряд 8 арт-пикселей (ряд 2, x 4..11 от левого верхнего угла бочки,
    // 1 арт-пиксель = 2x2 px). В спрайте лежит спокойный кадр; поверх рисуются только пиксели,
    // которые от него отличаются: блик медленно ходит по поверхности, на его гребне иногда
    // вспыхивает искра, со дна всплывают пузырьки брожения и лопаются кольцом.
    // Расписание детерминировано от координат и такта — без состояния и без синхронизации по сети
    internal static class WineSurface
    {
        private const int ArtPixel = 2;
        private const int Row = 2;
        private const int Left = 4, Width = 8;

        // Уровни вина — те же цвета, что в спрайте:
        // 0 глубина, 1 тёмное, 2 среднее, 3 светлое, 4 блик, 5 искра
        private static readonly Color[] Wine =
        {
            new(58, 10, 30), new(98, 16, 44), new(140, 26, 56),
            new(178, 44, 70), new(218, 98, 116), new(250, 186, 190),
        };

        // Спокойный кадр из спрайта: у стенок темнее, к середине блик
        private static readonly byte[] Base = { 2, 3, 3, 4, 4, 3, 3, 2 };

        // Ванильные брызги воды кровавой луны, притемнённые до вина
        public static readonly Color SpillTint = new(170, 70, 120);

        private const int SheenPeriod = 420;     // тиков на полный проход блика туда и обратно
        private const float SheenSwing = 1.6f;   // арт-пикселей в каждую сторону от середины

        private const int TwinkleSlot = 150, TwinkleChance = 50, TwinkleLife = 12;

        // Пузырьки: два независимых потока, в каждом слоте не больше одного пузырька
        private const int BubbleLife = 28;
        private static readonly (int Slot, int Chance, uint Salt)[] BubbleStreams = { (80, 45, 1u), (123, 30, 2u) };

        // MagicPixel не 1x1 — без явного источника квад тянется на всю текстуру
        private static readonly Rectangle PixelSource = new(0, 0, 1, 1);

        private static readonly byte[] level = new byte[Width];

        public static void Draw(int i, int j, SpriteBatch spriteBatch)
        {
            Tile tile = Main.tile[i, j];
            // Краска перекрашивает спрайт — наши цвета бы выбивались; невидимую бочку не выдаём
            if (tile.TileColor != PaintID.None || (tile.IsTileInvisible && !Main.ShouldShowInvisibleWalls()))
                return;

            uint seed = Hash(Hash((uint)i) ^ (uint)j * 0x9E3779B1u);
            Compute(seed, Main.GameUpdateCount);

            Texture2D pixel = TextureAssets.MagicPixel.Value;
            Vector2 topLeft = new Vector2(i * 16, j * 16) - Main.screenPosition;
            Color lightLeft = LightAt(i, j), lightRight = LightAt(i + 1, j);
            for (int x = 0; x < Width; x++)
            {
                if (level[x] == Base[x])
                    continue;
                int artX = Left + x;
                Color light = artX < 8 ? lightLeft : lightRight;
                Vector2 at = topLeft + new Vector2(artX * ArtPixel, Row * ArtPixel);
                spriteBatch.Draw(pixel, at, PixelSource, Wine[level[x]].MultiplyRGB(light), 0f, Vector2.Zero, ArtPixel, SpriteEffects.None, 0f);
            }
        }

        private static Color LightAt(int i, int j)
        {
            Tile tile = Main.tile[i, j];
            return tile.IsTileFullbright ? Color.White : Lighting.GetColor(i, j);
        }

        private static void Compute(uint seed, long t)
        {
            // Блик: середина ходит синусом вокруг x = 8, рядом с ним светлее, у стенок темнее
            float phase = seed % 1000 / 1000f * MathHelper.TwoPi;
            float cycle = t % SheenPeriod / (float)SheenPeriod;
            float sheen = 8f + SheenSwing * MathF.Sin(MathHelper.TwoPi * cycle + phase);
            for (int x = 0; x < Width; x++)
            {
                float d = Math.Abs(Left + x + 0.5f - sheen);
                level[x] = (byte)(x == 0 || x == Width - 1 ? 2 : d < 1f ? 4 : d < 2.6f ? 3 : 2);
            }

            if (Event(seed, 7u, t, TwinkleSlot, TwinkleChance, TwinkleLife, out int age, out _) && age >= 2 && age < 10)
                level[(int)sheen - Left] = 5;

            foreach (var (slot, chance, salt) in BubbleStreams)
            {
                if (Event(seed, salt, t, slot, chance, BubbleLife, out age, out uint roll))
                    Bubble(1 + (int)((roll >> 16) % 6), age);
            }
        }

        // Пузырёк: проступает светлым бугорком, блестит, лопается тёмной точкой, кольцо расходится
        private static void Bubble(int x, int age)
        {
            if (age < 10)
                level[x] = (byte)Math.Clamp(level[x] + 1, 3, 5); // искра или второй пузырёк уже могли дать 5
            else if (age < 14)
                level[x] = 5;
            else if (age < 20)
            {
                level[x] = 1;
                Raise(x - 1);
                Raise(x + 1);
            }
            else
            {
                Raise(x - 2);
                Raise(x + 2);
            }
        }

        private static void Raise(int x)
        {
            if (x > 0 && x < Width - 1)
                level[x] = Math.Max(level[x], (byte)4);
        }

        // Событие в слоте: выпадает с шансом chance%, начинается в случайный момент и целиком
        // помещается в свой слот. age — тиков с начала события
        private static bool Event(uint seed, uint salt, long t, int slot, int chance, int life, out int age, out uint roll)
        {
            long n = t / slot;
            roll = Hash(Hash(Hash(0x9E3779B9u ^ seed) ^ salt) ^ (uint)n);
            int start = (int)((roll >> 8) % (uint)(slot - life));
            age = (int)(t - n * slot) - start;
            return roll % 100 < chance && age >= 0 && age < life;
        }

        private static uint Hash(uint a)
        {
            unchecked
            {
                a ^= a >> 16;
                a *= 0x7feb352du;
                a ^= a >> 15;
                a *= 0x846ca68bu;
                a ^= a >> 16;
                return a;
            }
        }
    }
}
