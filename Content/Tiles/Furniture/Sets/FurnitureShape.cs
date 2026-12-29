using System;
using Terraria.ID;

namespace SoADev.Content.Tiles.Furniture.Sets
{
    // Что отличает один вид мебели от другого для движка: ванильный тёзка, высота рядов листа, сдвиг рисунка, название на карте.
    // Нижний ряд напольной мебели — 18 px: ножки утоплены в пол
    internal readonly record struct FurnitureShape(int VanillaTile, int[] RowHeights, string MapName, int OffsetY = 0)
    {
        public static FurnitureShape Of(FurnitureKind kind) => kind switch
        {
            FurnitureKind.Table => new(TileID.Tables, [16, 18], "MapObject.Table"),
            FurnitureKind.WorkBench => new(TileID.WorkBenches, [18], "ItemName.WorkBench"),
            FurnitureKind.Chair => new(TileID.Chairs, [16, 18], "MapObject.Chair"),
            FurnitureKind.Toilet => new(TileID.Toilets, [16, 18], "MapObject.Toilet"),
            FurnitureKind.Sofa => new(TileID.Benches, [16, 18], "ItemName.Sofa"),
            FurnitureKind.Bed => new(TileID.Beds, [16, 18], "ItemName.Bed"),
            FurnitureKind.Bathtub => new(TileID.Bathtubs, [16, 18], "ItemName.Bathtub"),
            FurnitureKind.Sink => new(TileID.Sinks, [16, 18], "MapObject.Sink"),
            FurnitureKind.Bookcase => new(TileID.Bookcases, [16, 16, 16, 18], "ItemName.Bookcase"),
            FurnitureKind.Dresser => new(TileID.Dressers, [16, 18], null),
            FurnitureKind.Piano => new(TileID.Pianos, [16, 18], "ItemName.Piano"),
            FurnitureKind.Clock => new(TileID.GrandfatherClocks, [16, 16, 16, 16, 18], "ItemName.GrandfatherClock"),
            FurnitureKind.Chest => new(TileID.Containers, [16, 18], null),
            FurnitureKind.Candle => new(TileID.Candles, [20], "ItemName.Candle", -4),
            FurnitureKind.Candelabra => new(TileID.Candelabras, [16, 18], "ItemName.Candelabra"),
            FurnitureKind.Chandelier => new(TileID.Chandeliers, [16, 16, 16], "MapObject.Chandelier", -2),
            FurnitureKind.Lantern => new(TileID.HangingLanterns, [16, 18], "MapObject.Lantern", -2),
            FurnitureKind.Lamp => new(TileID.Lamps, [16, 16, 18], "MapObject.FloorLamp"),
            FurnitureKind.Platform => new(TileID.Platforms, [16], null),
            FurnitureKind.Door => new(TileID.ClosedDoor, [16, 16, 16], "MapObject.Door"),
            FurnitureKind.DoorOpen => new(TileID.OpenDoor, [16, 16, 16], "MapObject.Door"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
    }
}
