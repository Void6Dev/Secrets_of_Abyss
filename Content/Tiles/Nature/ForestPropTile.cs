using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.Enums;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace SoADev.Content.Tiles.Nature
{
    // Основа того, что генератор расставляет в Чёрном лесу (TideOceanPass.Forest): раковины, узлы, кораллы, алтарь.
    // Стоят под водой, кадры проставлены руками, поэтому опоры не требуют и сами не осыпаются. Не ломаются:
    // второй раз такую вещь в мире взять негде
    public abstract class ForestPropTile : ModTile
    {
        protected abstract (int Width, int Height) Tiles { get; }
        protected virtual bool Breakable => false;
        protected abstract Vector3 LightColor { get; }
        protected abstract Color MapColor { get; }

        public override void SetStaticDefaults()
        {
            (int width, int height) = Tiles;
            Main.tileFrameImportant[Type] = true;
            Main.tileNoAttach[Type] = true;
            Main.tileLighted[Type] = true;
            Main.tileWaterDeath[Type] = false;
            Main.tileLavaDeath[Type] = false;
            TileID.Sets.DisableSmartCursor[Type] = !Breakable;

            int[] heights = new int[height];
            Array.Fill(heights, 16);

            TileObjectData.newTile.CopyFrom(TileObjectData.Style3x3);
            TileObjectData.newTile.Width = width;
            TileObjectData.newTile.Height = height;
            TileObjectData.newTile.CoordinateHeights = heights;
            TileObjectData.newTile.Origin = new Point16(width / 2, height - 1);
            TileObjectData.newTile.AnchorBottom = AnchorData.Empty;
            TileObjectData.newTile.AnchorTop = AnchorData.Empty;
            TileObjectData.newTile.AnchorLeft = AnchorData.Empty;
            TileObjectData.newTile.AnchorRight = AnchorData.Empty;
            TileObjectData.newTile.StyleHorizontal = true;
            TileObjectData.newTile.LavaDeath = false;
            TileObjectData.newTile.WaterDeath = false;
            TileObjectData.newTile.WaterPlacement = LiquidPlacement.Allowed;
            TileObjectData.newTile.LavaPlacement = LiquidPlacement.NotAllowed;
            TileObjectData.addTile(Type);

            DustType = DustID.BlueTorch;
            AddMapEntry(MapColor, CreateMapEntryName());
        }

        public override bool CanKillTile(int i, int j, ref bool blockDamaged) => Breakable;

        public override bool CanExplode(int i, int j) => Breakable;

        public override bool CanReplace(int i, int j, int tileTypeBeingPlaced) => Breakable;

        // Свет дышит, у каждой вещи в своей фазе
        public override void ModifyLight(int i, int j, ref float r, ref float g, ref float b)
        {
            Vector3 light = LightAt(i, j) * (0.8f + 0.2f * MathF.Sin(Main.GameUpdateCount * 0.03f + i * 0.4f + j * 0.3f));
            r = light.X;
            g = light.Y;
            b = light.Z;
        }

        protected virtual Vector3 LightAt(int i, int j) => LightColor;

        // Точка для SpecialDraw одна на многотайл — его левая верхняя клетка
        protected bool IsOrigin(Tile tile) => tile.TileFrameX % (Tiles.Width * 18) == 0 && tile.TileFrameY == 0;
    }
}
