using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.Drawing;
using Terraria.Graphics;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;
using SoADev.Common.Graphics;

namespace SoADev.Content.Tiles.Shrines
{
    // Тайлы затвора с манометром и его вид; что он делает — в PressureGateEntity. Не ломаются ничем.
    //
    // Лист тайла — углы гнезда, они стоят на месте. Колесо лежит в PressureGate_Disc: 16 кадров качения, под ними те же
    // кадры одного циферблата, он светится сам. Стрелка и метка рисуются по арт-пикселям (2x2 px) поверх. Каждый тайл
    // рисует свой кусок: затвор у края экрана не пропадает, а укатившееся колесо не вылезает на стену
    public class PressureGate_tile : ModTile
    {
        private const int ArtSize = 32, CellArt = 8, ArtPx = 2;      // арт-пикселей в затворе и в тайле; px мира в арт-пикселе
        private const int DiscFrames = 16;
        private const float DiscRadius = 15.5f;                     // арт-px: столько же от угла до оси
        private const float DialStart = 135f, DialSweep = 270f;     // градусы на экране, по часовой
        private const float JoltArt = 1f, WarnArt = 2f;

        private static readonly Color NeedleColor = new(22, 18, 40), HubColor = new(43, 44, 74), HubLight = new(136, 148, 184), BackColor = new(6, 6, 12);
        private static readonly Color MarkColor = new(176, 44, 60), MarkLit = new(255, 176, 86);
        private static readonly Vector3 DialLight = new(0.42f, 0.48f, 0.54f);

        // Метка — риска, от неё до конца шкалы по краю идёт цветной сектор: стрелка в нём — заряда хватит
        private const float MarkFrom = 6.3f, SectorFrom = 7.7f, SectorTo = 8.5f, SectorStep = 0.03f;
        private const float NeedleLength = 7.5f, NeedleThick = 4.6f, NeedleTail = 2.5f;

        private static Asset<Texture2D> _disc;

        public override void SetStaticDefaults()
        {
            Main.tileSolid[Type] = true;
            Main.tileFrameImportant[Type] = true;
            Main.tileLighted[Type] = true;
            Main.tileNoAttach[Type] = true;
            Main.tileBlockLight[Type] = false;      // пропускающий тайл всё равно глушил бы свет в открытом проёме

            TileID.Sets.DisableSmartCursor[Type] = true;
            TileID.Sets.DrawsWalls[Type] = true;

            // Размер нужен жезлу построек, чтобы собрать отражённый затвор
            const int size = PressureGateEntity.SizeInTiles;
            TileObjectData.newTile.CopyFrom(TileObjectData.Style1x1);
            TileObjectData.newTile.Width = TileObjectData.newTile.Height = size;
            TileObjectData.newTile.Origin = Point16.Zero;
            TileObjectData.newTile.CoordinateHeights = [16, 16, 16, 16];
            TileObjectData.newTile.AnchorBottom = AnchorData.Empty;
            TileObjectData.newTile.StyleHorizontal = true;
            TileObjectData.newTile.LavaDeath = false;
            TileObjectData.addTile(Type);

            DustType = DustID.Obsidian;
            HitSound = SoundID.Tink;

            AddMapEntry(new Color(182, 169, 196), CreateMapEntryName());

            if (!Main.dedServ)
                _disc = ModContent.Request<Texture2D>(Texture.Replace("_tile", "_Disc"));
        }

        public override void Unload() => _disc = null;

        public override bool CanKillTile(int i, int j, ref bool blockDamaged)
        {
            blockDamaged = false;
            return false;
        }

        // Сюда приходят и те, кто CanKillTile не спрашивает: снаряды, другие моды
        public override void KillTile(int i, int j, ref bool fail, ref bool effectOnly, ref bool noItem) => fail = true;

        public override bool CanExplode(int i, int j) => false;

        public override bool CanReplace(int i, int j, int tileTypeBeingPlaced) => false;

        public override bool Slope(int i, int j) => false;

        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            if (!PressureGateEntity.TryGetAt(i, j, out PressureGateEntity gate, out Point cell) || cell.X is 0 or 3 || cell.Y is 0 or 3)
                return;
            Vector3 light = DialLight * (gate.Glow * (1f - gate.Openness));
            r = light.X;
            g = light.Y;
            b = light.Z;
        }

        #region Отрисовка

        // Не в слое тайлов: он обновляется раз в несколько кадров, и колесо шло бы рывками. Туда идёт только тёмная подложка:
        // где слой пуст, движок рисует поверх блока воду от соседей
        public override bool PreDraw(int i, int j, SpriteBatch spriteBatch)
        {
            Main.instance.TilesRenderer.AddSpecialPoint(i, j, TileDrawing.TileCounterType.CustomSolid);
            if (Main.tile[i, j].IsActuated)
                return false;
            Vector2 offset = Main.drawToScreen ? Vector2.Zero : new Vector2(Main.offScreenRange);
            Vector2 at = new Vector2(i, j) * 16f - Main.screenPosition.Floor() + offset;
            spriteBatch.Draw(TextureAssets.MagicPixel.Value, at, new Rectangle(0, 0, 16, 16), BackColor);
            return false;
        }

        public override void SpecialDraw(int i, int j, SpriteBatch spriteBatch)
        {
            if (!PressureGateEntity.TryGetAt(i, j, out PressureGateEntity gate, out Point cell))
                return;

            Vector2 at = new Vector2(i, j) * 16f - Main.screenPosition.Floor();
            Lighting.GetCornerColors(i, j, out VertexColors light);
            TileBatch batch = Main.tileBatch;
            batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, Main.Rasterizer, null, SoAVfx.WorldTransform);

            float roll = MathHelper.SmoothStep(0f, 1f, gate.Openness) * ArtSize;
            Point slide = SlideSide(i - cell.X, j - cell.Y);
            var clip = new DiscClip(at, new Point(cell.X * CellArt, cell.Y * CellArt), slide, (int)MathF.Round(roll + Tremble(gate)));
            int frame = (int)MathF.Round(roll / ArtSize * (DiscFrames - 1));
            if (clip.TryGetDisc(out Vector4 target, out Rectangle source))
            {
                source.X += frame * ArtSize * ArtPx;
                batch.Draw(_disc.Value, target, source, light);
                source.Y += ArtSize * ArtPx;
                batch.Draw(_disc.Value, target, source, new VertexColors(Color.White * gate.Glow));
            }
            DrawDial(batch, clip, gate, -frame / (float)(DiscFrames - 1) * ArtSize / DiscRadius);

            var socket = new Rectangle(cell.X * 16, cell.Y * 16, 16, 16);
            batch.Draw(TextureAssets.Tile[Type].Value, new Vector4(at.X, at.Y, 16f, 16f), socket, light);
            batch.End();
        }

        // Куда укатывается: в стену, что рядом. Затвор в полу и в потолке — вбок, дверь в ходе — вверх
        private static Point SlideSide(int left, int top)
        {
            foreach (Point side in Sides)
                if (WalledAt(left, top, side))
                    return side;
            return Sides[0];
        }

        private static readonly Point[] Sides = [new(-1, 0), new(0, -1), new(1, 0), new(0, 1)];

        private static bool WalledAt(int left, int top, Point side)
        {
            const int size = PressureGateEntity.SizeInTiles;
            for (int k = 0; k < size; k++)
            {
                int x = side.X == 0 ? left + k : side.X < 0 ? left - 1 : left + size;
                int y = side.Y == 0 ? top + k : side.Y < 0 ? top - 1 : top + size;
                if (!WorldGen.InWorld(x, y) || !WorldGen.SolidTile(x, y))
                    return false;
            }
            return true;
        }

        // Дрожит от удара, а перед закрытием выглядывает из стены
        private static float Tremble(PressureGateEntity gate)
        {
            bool beat = Main.GameUpdateCount / 2 % 2 == 0;
            if (gate.Jolt > 0 && gate.Openness <= 0f)
                return beat ? JoltArt : 0f;
            return gate.Warning && gate.Openness >= 1f ? beat ? -WarnArt : -WarnArt - 1f : 0f;
        }

        // Метка и стрелка повёрнуты вместе с колесом
        private static void DrawDial(TileBatch batch, in DiscClip clip, PressureGateEntity gate, float turn)
        {
            float shine = 0.25f + 0.75f * gate.Glow;
            float mark = Angle(PressureGateEntity.MarkFraction) + turn;
            Color markColor = gate.Reached ? MarkLit : MarkColor * shine;
            markColor.A = 255;
            for (float radius = MarkFrom; radius <= SectorTo; radius += 0.5f)
                clip.Dot(batch, radius, mark, markColor);
            for (float along = PressureGateEntity.MarkFraction; along <= 1f; along += SectorStep)
            {
                clip.Dot(batch, SectorFrom, Angle(along) + turn, markColor);
                clip.Dot(batch, SectorTo, Angle(along) + turn, markColor);
            }

            float needle = Angle(gate.Needle) + turn;
            for (float radius = 0.5f; radius <= NeedleLength; radius += 0.5f)
            {
                if (radius is > 1.2f and < NeedleThick)
                    clip.Dot(batch, radius, needle + 0.9f / radius, NeedleColor);
                clip.Dot(batch, radius, needle, NeedleColor);
                if (radius <= NeedleTail)
                    clip.Dot(batch, radius, needle + MathHelper.Pi, NeedleColor);
            }
            for (int x = 15; x <= 16; x++)
                for (int y = 15; y <= 16; y++)
                    clip.Dot(batch, x, y, x + y == 30 ? HubLight : HubColor);
        }

        private static float Angle(float fraction) => MathHelper.ToRadians(DialStart + DialSweep * fraction);

        // Кусок колеса, видимый в одном тайле: колесо сдвинуто на shift арт-px, всё за пределами тайла отрезано
        private readonly struct DiscClip(Vector2 at, Point cell, Point slide, int shift)
        {
            private readonly Point _offset = new(slide.X * shift, slide.Y * shift);

            public bool TryGetDisc(out Vector4 target, out Rectangle source)
            {
                var part = Rectangle.Intersect(new Rectangle(cell.X - _offset.X, cell.Y - _offset.Y, CellArt, CellArt), new Rectangle(0, 0, ArtSize, ArtSize));
                target = new Vector4(at.X + (part.X + _offset.X - cell.X) * ArtPx, at.Y + (part.Y + _offset.Y - cell.Y) * ArtPx, part.Width * ArtPx, part.Height * ArtPx);
                source = new Rectangle(part.X * ArtPx, part.Y * ArtPx, part.Width * ArtPx, part.Height * ArtPx);
                return !part.IsEmpty;
            }

            public void Dot(TileBatch batch, float radius, float angle, Color color)
                => Dot(batch, (int)MathF.Round(DiscRadius + radius * MathF.Cos(angle)), (int)MathF.Round(DiscRadius + radius * MathF.Sin(angle)), color);

            public void Dot(TileBatch batch, int x, int y, Color color)
            {
                x += _offset.X - cell.X;
                y += _offset.Y - cell.Y;
                if (x is >= 0 and < CellArt && y is >= 0 and < CellArt)
                    batch.Draw(TextureAssets.MagicPixel.Value, new Vector4(at.X + x * ArtPx, at.Y + y * ArtPx, ArtPx, ArtPx), new Rectangle(0, 0, 1, 1), new VertexColors(color));
            }
        }

        #endregion
    }
}
