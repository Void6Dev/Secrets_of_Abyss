using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent.Drawing;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;
using SoADev.Content.Items.Accessories;

namespace SoADev.Content.Tiles.Shrines
{
    // Проклятый череп 3x3 со свечами, один на мир: комнату под него строит SkullRoomPass.
    // Задел под босса следующей версии: он уже лежит за решёткой позади черепа (BoneCageView). Ломается любой киркой, пока вместо себя роняет «Кость в горле»
    public class CursedSkull_tile : ModTile
    {
        public const int Size = 3;
        private const int CellSize = 18;
        private const int FrameHeight = CellSize * Size;
        private const int DrawOffset = 2;
        // Тики на кадр огня: неровные, чтобы свечи не тикали как часы
        private static readonly int[] FlameTicks = [7, 5, 6, 8, 5, 6];
        private static readonly Vector3 CandleLight = new(0.34f, 0.12f, 0.5f);

        private static Asset<Texture2D> _glow;

        public override void SetStaticDefaults()
        {
            Main.tileFrameImportant[Type] = true;
            Main.tileNoAttach[Type] = true;
            Main.tileLighted[Type] = true;
            Main.tileLavaDeath[Type] = false;

            TileObjectData.newTile.CopyFrom(TileObjectData.Style3x3);
            TileObjectData.newTile.CoordinateHeights = [16, 16, 16];
            TileObjectData.newTile.DrawYOffset = DrawOffset;
            TileObjectData.newTile.LavaDeath = false;
            TileObjectData.addTile(Type);

            AnimationFrameHeight = FrameHeight;
            DustType = DustID.Bone;
            HitSound = SoundID.NPCHit2;
            AddMapEntry(new Color(184, 77, 255), CreateMapEntryName());

            if (!Main.dedServ)
                _glow = ModContent.Request<Texture2D>(Texture + "_Glow");
        }

        public override void Unload() => _glow = null;

        public override void NumDust(int i, int j, bool fail, ref int num) => num = fail ? 1 : 3;

        // Сам череп не выпадает: иначе его можно ставить и ломать ради новых костей
        public override IEnumerable<Item> GetItemDrops(int i, int j)
        {
            yield return new Item(ModContent.ItemType<BoneToPick>());
        }

        public override void AnimateTile(ref int frame, ref int frameCounter)
        {
            if (++frameCounter < FlameTicks[frame])
                return;
            frameCounter = 0;
            frame = (frame + 1) % FlameTicks.Length;
        }

        // Глаза и огоньки свечей видны в полной темноте
        public override void PostDraw(int i, int j, SpriteBatch spriteBatch)
        {
            Tile tile = Main.tile[i, j];
            if (!TileDrawing.IsVisible(tile))
                return;

            Vector2 offscreen = Main.drawToScreen ? Vector2.Zero : new Vector2(Main.offScreenRange);
            Vector2 at = new Vector2(i * 16 - (int)Main.screenPosition.X, j * 16 - (int)Main.screenPosition.Y + DrawOffset);
            spriteBatch.Draw(_glow.Value, at + offscreen,
                new Rectangle(tile.TileFrameX, tile.TileFrameY + Main.tileFrame[Type] * FrameHeight, 16, 16), Color.White);
        }

        // Светит одна средняя клетка, чтобы свет не складывался девять раз
        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            Tile tile = Main.tile[i, j];
            if (tile.TileFrameX != CellSize || tile.TileFrameY != CellSize)
                return;

            // Две волны разной частоты: свет дрожит, а не мерно дышит
            float time = Main.GameUpdateCount;
            float flicker = 0.86f + 0.09f * (float)Math.Sin(time * 0.07f + i) + 0.05f * (float)Math.Sin(time * 0.23f + j);
            r = CandleLight.X * flicker;
            g = CandleLight.Y * flicker;
            b = CandleLight.Z * flicker;
        }
    }
}
