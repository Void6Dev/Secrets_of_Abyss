using Terraria;
using Terraria.GameContent.ObjectInteractions;
using Terraria.ID;
using Terraria.ObjectData;

namespace SoADev.Content.Tiles.Furniture.Sets
{
    // Дверь: закрытая и открытая — два тайла, переключает их сам движок по OpenDoorID / CloseDoorID.
    // У закрытой в листе три колонки (игра берёт любую), у открытой — в обе стороны
    public class DoorTile(FurnitureSet set, FurnitureKind kind) : FurnitureTile(set, kind)
    {
        public override void SetStaticDefaults()
        {
            base.SetStaticDefaults();
            if (Kind == FurnitureKind.Door)
                TileID.Sets.OpenDoorID[Type] = Set.TileType(FurnitureKind.DoorOpen);
            else
                TileID.Sets.CloseDoorID[Type] = Set.TileType(FurnitureKind.Door);
        }

        // Ванильные данные не различают, в какую сторону распахнута дверь: у открытой влево опора искалась бы не над петлями,
        // и дверь ломалась бы от любого обновления соседей
        protected override void AdjustPlacement(TileObjectData data)
        {
            if (Kind != FurnitureKind.DoorOpen)
                return;
            data.StyleHorizontal = true;
            data.StyleMultiplier = 2;
            data.StyleWrapLimit = 2;
            data.StyleLineSkip = 1;
        }

        public override bool HasSmartInteract(int i, int j, SmartInteractScanSettings settings) => true;

        public override void NumDust(int i, int j, bool fail, ref int num) => num = 1;

        public override void MouseOver(int i, int j) => ShowCursorIcon(Drop);
    }
}
