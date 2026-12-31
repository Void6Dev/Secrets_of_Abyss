using System;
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

namespace SoADev.Content.Tiles.Nature
{
    // Друзы кварца в пещере с мерцанием: растут на полу, на своде и на стенах, сквозь них проходят. Расставляет
    // ShimmerVaultDecor. Ломаются киркой, ничего не дают. Лист — виды по горизонтали, рядом <имя>_Glow: светлые грани
    public abstract class QuartzTile : ModTile
    {
        protected const int Step = 18;

        private static readonly Vector3 Lilac = new(0.26f, 0.19f, 0.38f), Mint = new(0.12f, 0.32f, 0.34f), Rose = new(0.38f, 0.19f, 0.27f);

        protected enum Hue { Lilac, Mint, Rose }

        private Asset<Texture2D> _glow;

        public abstract int Width { get; }
        public abstract int Height { get; }
        protected abstract Hue[] Styles { get; }        // цвет каждого вида
        protected abstract float Brightness { get; }

        public int StyleCount => Styles.Length;

        public override void SetStaticDefaults()
        {
            if (!Main.dedServ)
                _glow = ModContent.Request<Texture2D>(Texture + "_Glow");

            Main.tileFrameImportant[Type] = true;
            Main.tileNoAttach[Type] = true;
            Main.tileLighted[Type] = true;
            Main.tileNoFail[Type] = true;
            TileID.Sets.BreakableWhenPlacing[Type] = true;
            TileID.Sets.DisableSmartCursor[Type] = true;
            AddObject();

            DustType = DustID.PurpleCrystalShard;
            HitSound = SoundID.Shatter with { Volume = 0.5f, Pitch = 0.35f, MaxInstances = 3 };
            AddMapEntry(new Color(178, 150, 224), CreateMapEntryName());
        }

        protected virtual void AddObject()
        {
            int[] heights = new int[Height];
            Array.Fill(heights, 16);
            bool hangs = Hangs;
            var anchor = new AnchorData(AnchorType.SolidTile, Width, 0);

            TileObjectData.newTile.CopyFrom(TileObjectData.Style3x3);
            TileObjectData.newTile.Width = Width;
            TileObjectData.newTile.Height = Height;
            TileObjectData.newTile.CoordinateHeights = heights;
            TileObjectData.newTile.Origin = new Point16(Width / 2, hangs ? 0 : Height - 1);
            TileObjectData.newTile.AnchorBottom = hangs ? AnchorData.Empty : anchor;
            TileObjectData.newTile.AnchorTop = hangs ? anchor : AnchorData.Empty;
            TileObjectData.newTile.StyleHorizontal = true;
            TileObjectData.newTile.LavaDeath = false;
            TileObjectData.newTile.WaterDeath = false;
            TileObjectData.newTile.WaterPlacement = LiquidPlacement.Allowed;
            TileObjectData.addTile(Type);
        }

        public virtual bool Hangs => false;

        protected virtual int StyleOf(Tile tile) => tile.TileFrameX / (Width * Step);

        public override void NumDust(int i, int j, bool fail, ref int num) => num = 2;

        // Свет каждой друзы дышит в своей фазе
        private static float PulseAt(int left, int top) => 0.82f + 0.18f * MathF.Sin(Main.GameUpdateCount * 0.022f + left * 1.7f + top * 0.6f);

        private static float PulseAt(int i, int j, Tile tile, int width)
            => PulseAt(i - tile.TileFrameX / Step % width, j - tile.TileFrameY / Step);

        public override void PostDraw(int i, int j, SpriteBatch spriteBatch)
        {
            Tile tile = Main.tile[i, j];
            if (!TileDrawing.IsVisible(tile))
                return;
            Vector2 zero = Main.drawToScreen ? Vector2.Zero : new Vector2(Main.offScreenRange);
            spriteBatch.Draw(_glow.Value, new Vector2(i * 16 - (int)Main.screenPosition.X, j * 16 - (int)Main.screenPosition.Y) + zero,
                new Rectangle(tile.TileFrameX, tile.TileFrameY, 16, 16), Color.White * (0.55f * PulseAt(i, j, tile, Width)));
        }

        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            Tile tile = Main.tile[i, j];
            // Светит одна клетка друзы, средняя
            if (tile.TileFrameX / Step % Width != Width / 2 || Height > 1 && tile.TileFrameY / Step != Height / 2)
                return;
            Hue hue = Styles[Math.Clamp(StyleOf(tile), 0, Styles.Length - 1)];
            Vector3 light = hue switch { Hue.Mint => Mint, Hue.Rose => Rose, _ => Lilac } * (Brightness * PulseAt(i, j, tile, Width));
            r = light.X;
            g = light.Y;
            b = light.Z;
        }
    }

    // Высокий кристалл
    public class QuartzSpire_tile : QuartzTile
    {
        public override int Width => 3;
        public override int Height => 5;
        protected override Hue[] Styles => [Hue.Lilac, Hue.Mint, Hue.Lilac];
        protected override float Brightness => 1.25f;
    }

    public class QuartzClump_tile : QuartzTile
    {
        public override int Width => 3;
        public override int Height => 2;
        protected override Hue[] Styles => [Hue.Lilac, Hue.Mint, Hue.Lilac, Hue.Rose];
        protected override float Brightness => 0.9f;
    }

    // Свисает со свода
    public class QuartzPendant_tile : QuartzTile
    {
        public override int Width => 3;
        public override int Height => 4;
        protected override Hue[] Styles => [Hue.Lilac, Hue.Mint, Hue.Lilac];
        protected override float Brightness => 1f;
        public override bool Hangs => true;
    }

    // Щётка в одну клетку. Ряды листа — опора снизу, сверху, слева, справа
    public class QuartzShard_tile : QuartzTile
    {
        public static readonly Point[] Anchors = [new(0, 1), new(0, -1), new(-1, 0), new(1, 0)];

        public override int Width => 1;
        public override int Height => 1;
        protected override Hue[] Styles => [Hue.Lilac, Hue.Lilac, Hue.Mint, Hue.Lilac, Hue.Mint, Hue.Rose];
        protected override float Brightness => 0.55f;

        // Опора с любой стороны: ванильные данные объекта столько рядов не описывают
        protected override void AddObject()
        {
        }

        public static bool Holds(int i, int j, int side)
            => WorldGen.SolidTile(i + Anchors[side].X, j + Anchors[side].Y);

        public override bool TileFrame(int i, int j, ref bool resetFrame, ref bool noBreak)
        {
            int side = Main.tile[i, j].TileFrameY / Step;
            if (side >= Anchors.Length || !Holds(i, j, side))
                WorldGen.KillTile(i, j);
            return false;
        }
    }
}
