using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.Enums;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;
using SoADev.Common.Graphics.Particles;
using SoADev.Content.Items.Placeables;

namespace SoADev.Content.Tiles.Furniture
{
    // Прибрежный факел: горит под водой (в лаве гаснет)
    public class Ttorch_tile : ModTile
    {
        private const int UnlitFrameStart = 66; // колонки 66+ — незажжённые варианты
        private const int FrameHeight = 22;     // у ванильного торча 20; низ кадра оставляем на месте
        private const int FrameYOffset = 20 - FrameHeight;
        private static readonly Vector3 LightColor = new(0.15f, 0.65f, 0.95f);

        private Asset<Texture2D> _flameTexture;

        public override void SetStaticDefaults()
        {
            if (!Main.dedServ)
                _flameTexture = ModContent.Request<Texture2D>(Texture + "_Flame");

            Main.tileLighted[Type] = true;
            Main.tileSolid[Type] = false;
            Main.tileNoAttach[Type] = true;
            Main.tileFrameImportant[Type] = true;
            Main.tileWaterDeath[Type] = false;
            Main.tileLavaDeath[Type] = true;

            TileID.Sets.FramesOnKillWall[Type] = true;
            TileID.Sets.Torch[Type] = true;

            DustType = DustID.BlueTorch;
            AdjTiles = new int[] { TileID.Torches };

            AddMapEntry(new Color(45, 170, 200), CreateMapEntryName());

            TileObjectData.newTile.CopyFrom(TileObjectData.StyleTorch);
            TileObjectData.newTile.CoordinateHeights = new[] { FrameHeight };
            TileObjectData.newTile.DrawYOffset = FrameYOffset;
            TileObjectData.newTile.WaterDeath = false;
            TileObjectData.newTile.LavaDeath = true;
            TileObjectData.newTile.WaterPlacement = LiquidPlacement.Allowed;
            TileObjectData.newTile.LavaPlacement = LiquidPlacement.NotAllowed;
            TileObjectData.addTile(Type);

            // Лист в ванильном формате торча, но кадры выше (132x22): колонки 0/22/44 — пол и стены,
            // 66/88/110 — те же варианты незажжёнными. Анимации у тайла нет,
            // пламя нарисовано прямо в спрайте.
        }

        // DrawEffects зовётся на каждый кадр отрисовки, а частицы тикаются раз в игровой тик.
        // На паузе (инвентарь с автопаузой, меню, свёрнутое окно) кадры идут, тики — нет, и угольки
        // копились до лимита пула; при FPS выше 60 их было больше нормы. Поэтому выпускаем, как
        // ванильные факелы, только когда игра идёт, и не чаще раза за тик на факел
        private static uint _emitTick;
        private static readonly HashSet<Point16> _emittedThisTick = new();

        public override void DrawEffects(int i, int j, SpriteBatch spriteBatch, ref TileDrawInfo drawData)
        {
            if (Main.gamePaused || !Main.instance.IsActive)
                return;
            if (_emitTick != Main.GameUpdateCount)
            {
                _emitTick = Main.GameUpdateCount;
                _emittedThisTick.Clear();
            }
            if (!_emittedThisTick.Add(new Point16(i, j)) || !Main.rand.NextBool(14))
                return;

            Tile tile = Main.tile[i, j];
            if (tile.TileFrameX >= UnlitFrameStart || !TileDrawing.IsVisible(tile))
                return;

            // Верх пламени: у всех трёх вариантов огонь по центру клетки
            Vector2 flamePos = new(i * 16 + 8, j * 16 + 3);
            if (tile.TileFrameX == 0)
                flamePos.X += 1; // напольный

            // Под водой — пузырьки, на воздухе — угольки, как у факела в руке
            bool underwater = tile.LiquidAmount > 0 && tile.LiquidType == LiquidID.Water;
            if (underwater)
                SoAParticles.SpawnBubble(flamePos, new Vector2(Main.rand.NextFloatDirection() * 0.3f, -0.5f),
                    Main.rand.NextFloat(2f, 4f), new Color(150, 225, 255), 90);
            else
                Ttorch.SpawnEmber(flamePos, new Vector2(Main.rand.NextFloatDirection() * 0.3f, -Main.rand.NextFloat(0.5f, 1.2f)),
                    Main.rand.Next(30, 60));
        }

        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            // Погашенный проводом не светит
            if (Main.tile[i, j].TileFrameX >= UnlitFrameStart)
                return;

            // Лёгкое несинхронное мерцание между факелами
            float flicker = 0.9f + 0.1f * (float)Math.Sin(Main.GameUpdateCount * 0.08f + i * 1.3f + j * 0.7f);
            r = LightColor.X * flicker;
            g = LightColor.Y * flicker;
            b = LightColor.Z * flicker;
        }

        public override void PostDraw(int i, int j, SpriteBatch spriteBatch)
        {
            Tile tile = Main.tile[i, j];
            if (tile.TileFrameX >= UnlitFrameStart || !TileDrawing.IsVisible(tile))
                return;

            // Семь полупрозрачных копий пламени со случайным дрожанием — как у ванильных
            // факелов; сид от координат, чтобы дрожание было стабильным между кадрами отрисовки
            Vector2 zero = Main.drawToScreen ? Vector2.Zero : new Vector2(Main.offScreenRange);
            ulong randSeed = Main.TileFrameSeed ^ (ulong)((long)j << 32 | (uint)i);
            Color flameColor = new(100, 100, 100, 0);

            for (int c = 0; c < 7; c++)
            {
                float shakeX = Utils.RandomInt(ref randSeed, -10, 11) * 0.15f;
                float shakeY = Utils.RandomInt(ref randSeed, -10, 1) * 0.35f;
                spriteBatch.Draw(_flameTexture.Value,
                    new Vector2(i * 16 - (int)Main.screenPosition.X - 2 + shakeX, j * 16 - (int)Main.screenPosition.Y + FrameYOffset + shakeY) + zero,
                    new Rectangle(tile.TileFrameX, tile.TileFrameY, 20, FrameHeight),
                    flameColor, 0f, default, 1f, SpriteEffects.None, 0f);
            }
        }
    }
}
