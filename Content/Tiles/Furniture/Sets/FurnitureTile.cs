using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.DataStructures;
using Terraria.Enums;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using Terraria.ObjectData;

namespace SoADev.Content.Tiles.Furniture.Sets
{
    // Тайл мебельного набора. Размер, опора и свойства — от ванильного тёзки; своё — лист, свечение _Glow и цвета набора.
    // Сам по себе — мебель без действий: стол, верстак, ванна, раковина, шкаф, пианино, платформа
    [Autoload(false)]
    public class FurnitureTile(FurnitureSet set, FurnitureKind kind) : ModTile
    {
        private const string Folder = "SoADev/Content/Tiles/Furniture/";
        protected const int Cell = 18;

        private Asset<Texture2D> _glow;

        protected FurnitureSet Set => set;
        protected FurnitureKind Kind => kind;
        protected int Drop => set.ItemType(kind);
        private FurnitureShape Shape { get; } = FurnitureShape.Of(kind);

        public override string Name => set.Name + kind + "_tile";
        public override string Texture => Folder + set.Folder + "/" + Name;

        public override void SetStaticDefaults()
        {
            InheritTraits(Shape.VanillaTile);
            AdjTiles = [Shape.VanillaTile];
            DustType = set.Dust;
            RegisterItemDrop(Drop);
            RegisterOnMap();

            TileObjectData.newTile.CopyFrom(TileObjectData.GetTileData(Shape.VanillaTile, 0));
            TileObjectData.newTile.CoordinateHeights = Shape.RowHeights;
            TileObjectData.newTile.CoordinatePaddingFix = Point16.Zero;
            TileObjectData.newTile.DrawYOffset = Shape.OffsetY;
            TileObjectData.newTile.WaterDeath = false;
            TileObjectData.newTile.WaterPlacement = LiquidPlacement.Allowed;
            AdjustPlacement(TileObjectData.newTile);
            TileObjectData.addTile(Type);

            if (!Main.dedServ && ModContent.HasAsset(Texture + "_Glow"))
                _glow = ModContent.Request<Texture2D>(Texture + "_Glow");
        }

        // Движок сам ставит этот признак всем твёрдым тайлам, но уже после SetStaticDefaults
        public override void PostSetDefaults() => Main.tileNoSunLight[Type] = Main.tileNoSunLight[Shape.VanillaTile];

        protected virtual void AdjustPlacement(TileObjectData data) { }

        protected virtual void RegisterOnMap()
            => AddMapEntry(set.MapColor, Shape.MapName == null ? null : Language.GetText(Shape.MapName));

        private void InheritTraits(int vanilla)
        {
            bool[][] traits =
            [
                Main.tileFrameImportant, Main.tileSolid, Main.tileSolidTop, Main.tileTable, Main.tileNoAttach, Main.tileLavaDeath,
                Main.tileBlockLight, Main.tileLighted, Main.tileContainer, Main.tileSpelunker, Main.tileShine2,
                TileID.Sets.CanBeSatOnForNPCs, TileID.Sets.CanBeSatOnForPlayers, TileID.Sets.CanBeSleptIn, TileID.Sets.IsValidSpawnPoint,
                TileID.Sets.Platforms, TileID.Sets.DrawsWalls, TileID.Sets.NotReallySolid, TileID.Sets.HousingWalls,
                TileID.Sets.BasicChest, TileID.Sets.BasicDresser, TileID.Sets.IsAContainer, TileID.Sets.GeneralPlacementTiles,
                TileID.Sets.PreventsTileHammeringIfOnTopOfIt, TileID.Sets.FriendlyFairyCanLureTo,
                TileID.Sets.AvoidedByNPCs, TileID.Sets.InteractibleByNPCs, TileID.Sets.IgnoredByNpcStepUp,
                TileID.Sets.HasOutlines, TileID.Sets.DisableSmartCursor, TileID.Sets.DisableSmartInteract,
                TileID.Sets.IsAMechanism, TileID.Sets.Clock, TileID.Sets.CountsAsWaterSource,
            ];
            foreach (bool[] trait in traits)
                trait[Type] = trait[vanilla];
            Main.tileShine[Type] = Main.tileShine[vanilla];
            Main.tileOreFinderPriority[Type] = Main.tileOreFinderPriority[vanilla];

            // Чем считается в проверке жилья
            InheritRoomUse(ref TileID.Sets.RoomNeeds.CountsAsChair, vanilla);
            InheritRoomUse(ref TileID.Sets.RoomNeeds.CountsAsTable, vanilla);
            InheritRoomUse(ref TileID.Sets.RoomNeeds.CountsAsTorch, vanilla);
            InheritRoomUse(ref TileID.Sets.RoomNeeds.CountsAsDoor, vanilla);
        }

        private void InheritRoomUse(ref int[] tiles, int vanilla)
        {
            if (tiles.Contains(vanilla))
                AddToArray(ref tiles);
        }

        protected Point16 TopLeft(int i, int j)
        {
            Tile tile = Main.tile[i, j];
            TileObjectData data = TileObjectData.GetTileData(Type, 0);
            return new Point16(i - tile.TileFrameX / Cell % data.Width, j - tile.TileFrameY / Cell % data.Height);
        }

        protected static void ShowCursorIcon(int item)
        {
            Player player = Main.LocalPlayer;
            player.noThrow = 2;
            player.cursorItemIconEnabled = true;
            player.cursorItemIconID = item;
        }

        public override void NumDust(int i, int j, bool fail, ref int num) => num = fail ? 1 : 3;

        public override void DrawEffects(int i, int j, SpriteBatch spriteBatch, ref TileDrawInfo drawData)
        {
            if (_glow == null)
                return;
            drawData.glowTexture = _glow.Value;
            drawData.glowColor = Color.White;
            drawData.glowSourceRect = new Rectangle(drawData.tileFrameX + drawData.addFrX, drawData.tileFrameY + drawData.addFrY,
                drawData.tileWidth, drawData.tileHeight);
        }

        public override void AdjustMultiTileVineParameters(int i, int j, ref float? overrideWindCycle, ref float windPushPowerX,
            ref float windPushPowerY, ref bool dontRotateTopTiles, ref float totalWindMultiplier, ref Texture2D glowTexture, ref Color glowColor)
        {
            overrideWindCycle = 1f;
            windPushPowerY = 0f;
            glowTexture = _glow?.Value;
            glowColor = Color.White;
        }
    }
}
