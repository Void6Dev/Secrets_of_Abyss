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

namespace SoA.Content.Tiles.Nature
{
    // Общая основа кораллов биома: растёт на приливном грунте, слабо светит, кончики дышат светом.
    // Лист — варианты по горизонтали, рядом <имя>_Glow с той же раскладкой: только светящиеся пиксели.
    // Исходники со слоями: Docs/art_sources/<имя без _tile>.aseprite
    public abstract class CoralTile : ModTile
    {
        protected abstract int Width { get; }
        protected abstract int Height { get; }
        protected abstract int StyleCount { get; }
        protected abstract Vector3 LightColor { get; }
        protected abstract Color MapColor { get; }
        protected abstract int CoralDust { get; }

        // Сколько ванильных кораллов падает с одного куста
        protected abstract int CoralDrop { get; }

        private Asset<Texture2D> _glowTexture;

        public override void SetStaticDefaults()
        {
            if (!Main.dedServ)
                _glowTexture = ModContent.Request<Texture2D>(Texture + "_Glow");

            Main.tileFrameImportant[Type] = true;
            Main.tileNoAttach[Type] = true;
            Main.tileLighted[Type] = true;
            // Оружие кораллы не срезает (tileCut нет): только кирка или постройка поверх
            Main.tileNoFail[Type] = true;
            TileID.Sets.BreakableWhenPlacing[Type] = true;

            int[] heights = new int[Height];
            Array.Fill(heights, 16);

            TileObjectData.newTile.CopyFrom(TileObjectData.Style1x2);
            TileObjectData.newTile.Width = Width;
            TileObjectData.newTile.Height = Height;
            TileObjectData.newTile.CoordinateHeights = heights;
            TileObjectData.newTile.Origin = new Point16((Width - 1) / 2, Height - 1);
            TileObjectData.newTile.AnchorBottom = new AnchorData(AnchorType.SolidTile, Width, 0);
            TileObjectData.newTile.AnchorValidTiles = new[]
            {
                ModContent.TileType<Tidesand_tile>(),
                ModContent.TileType<Tidestone_tile>()
            };
            TileObjectData.newTile.WaterDeath = false;
            TileObjectData.newTile.WaterPlacement = LiquidPlacement.Allowed;
            TileObjectData.newTile.LavaDeath = true;
            TileObjectData.newTile.RandomStyleRange = StyleCount;
            TileObjectData.newTile.StyleHorizontal = true;
            TileObjectData.addTile(Type);

            DustType = CoralDust;
            AddMapEntry(MapColor, CreateMapEntryName());
        }

        public override bool CanExplode(int i, int j) => false;

        public override IEnumerable<Item> GetItemDrops(int i, int j)
        {
            yield return new Item(ItemID.Coral, CoralDrop);
        }

        // Медленное дыхание света: у всех клеток одного коралла общая фаза, у соседних кораллов разная
        private float PulseAt(int i, int j, Tile tile)
        {
            int left = i - tile.TileFrameX / 18 % Width;
            int top = j - tile.TileFrameY / 18;
            return 0.8f + 0.2f * (float)Math.Sin(Main.GameUpdateCount * 0.03f + left * 0.9f + top * 0.4f);
        }

        public override void PostDraw(int i, int j, SpriteBatch spriteBatch)
        {
            Tile tile = Main.tile[i, j];
            if (!TileDrawing.IsVisible(tile))
                return;

            Vector2 zero = Main.drawToScreen ? Vector2.Zero : new Vector2(Main.offScreenRange);
            spriteBatch.Draw(_glowTexture.Value,
                new Vector2(i * 16 - (int)Main.screenPosition.X, j * 16 - (int)Main.screenPosition.Y) + zero,
                new Rectangle(tile.TileFrameX, tile.TileFrameY, 16, 16),
                Color.White * PulseAt(i, j, tile));
        }

        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            Tile tile = Main.tile[i, j];
            // Светит одна клетка — верх посередине, иначе у крупных кораллов свет складывался бы
            if (tile.TileFrameY != 0 || tile.TileFrameX / 18 % Width != (Width - 1) / 2)
                return;

            float pulse = PulseAt(i, j, tile);
            r = LightColor.X * pulse;
            g = LightColor.Y * pulse;
            b = LightColor.Z * pulse;
        }
    }
}
