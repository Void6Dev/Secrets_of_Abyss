using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using SoADev.Content.Items.Placeables;
using SoADev.Content.Tiles.Nature;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Tiles.Furniture.Sets
{
    public enum FurnitureKind
    {
        Table, WorkBench, Chair, Toilet, Sofa, Bed, Bathtub, Sink, Bookcase, Dresser, Piano, Clock, Chest,
        Candle, Candelabra, Chandelier, Lantern, Lamp, Platform, Door,
        DoorOpen,   // только тайл: предмет у обеих половин один — Door
    }

    // Наборы мебели: одинаковый комплект из 20 предметов на каждый материал. Новый набор — запись в All, спрайты и названия.
    // Классы общие на все наборы, поэтому тайлы и предметы регистрируются здесь, а не автозагрузкой: имя — набор + вид
    // (предмет TidestoneTable, тайл TidestoneTable_tile). Поведение тайла берётся у ванильного тёзки (FurnitureTile, FurnitureShape),
    // рецепты — в FurnitureItem. Спрайты: Tiles/Furniture/<набор>, Items/Placeables/<набор>;
    // исходник и выгрузка — ~/.cache/soa-art/furniture (tide.py, rift.py, install.py)
    public sealed class FurnitureSets : ILoadable
    {
        // Сундуки из построек: набор из одного предмета, без рецепта. Каждый стоит только на своём месте —
        // в каюте капитана, в беседке эфириевого грота, в лагерях и логове Чёрного леса
        public static readonly FurnitureSet Captain = LoneChest("Captain", new Color(125, 50, 41), DustID.RichMahogany);
        public static readonly FurnitureSet Aetherium = LoneChest("Aetherium", new Color(122, 109, 181), DustID.PurpleCrystalShard);
        public static readonly FurnitureSet Abyss = LoneChest("Abyss", new Color(107, 95, 61), DustID.WoodFurniture);

        private static readonly FurnitureSet[] All =
        [
            new("Tidestone")
            {
                Block = () => ModContent.ItemType<TidestoneBrick>(),
                Light = new Vector3(0.64f, 0.9f, 1.02f),
                MapColor = new Color(98, 122, 142),
                Dust = DustID.Stone,
            },
            new("RiftSlate")
            {
                Block = () => ModContent.ItemType<RiftSlate>(),
                Light = new Vector3(1.05f, 0.48f, 0.34f),
                MapColor = new Color(98, 66, 78),
                Dust = DustID.Obsidian,
            },
            Captain, Aetherium, Abyss,
        ];

        private static FurnitureSet LoneChest(string name, Color mapColor, int dust)
            => new(name) { Kinds = [FurnitureKind.Chest], Folder = "Chests", MapColor = mapColor, Dust = dust };

        public void Load(Mod mod)
        {
            foreach (FurnitureSet set in All)
                set.Register(mod);
        }

        public void Unload() { }
    }

    public sealed class FurnitureSet(string name)
    {
        private readonly Dictionary<FurnitureKind, FurnitureTile> _tiles = new();
        private readonly Dictionary<FurnitureKind, FurnitureItem> _items = new();

        public string Name { get; } = name;
        public string Folder { get; init; } = name;
        public FurnitureKind[] Kinds { get; init; } = Enum.GetValues<FurnitureKind>();
        public Func<int> Block { get; init; }   // предмет-блок, из которого набор собирается; null — не собирается
        public Vector3 Light { get; init; }
        public required Color MapColor { get; init; }
        public required int Dust { get; init; }

        public int TileType(FurnitureKind kind) => _tiles[kind].Type;

        public int ItemType(FurnitureKind kind) => _items[kind == FurnitureKind.DoorOpen ? FurnitureKind.Door : kind].Type;

        internal void Register(Mod mod)
        {
            foreach (FurnitureKind kind in Kinds)
            {
                mod.AddContent(_tiles[kind] = CreateTile(kind));
                if (kind != FurnitureKind.DoorOpen)
                    mod.AddContent(_items[kind] = new FurnitureItem(this, kind));
            }
        }

        private FurnitureTile CreateTile(FurnitureKind kind) => kind switch
        {
            FurnitureKind.Chair or FurnitureKind.Toilet or FurnitureKind.Sofa => new SeatTile(this, kind),
            FurnitureKind.Bed => new BedTile(this, kind),
            FurnitureKind.Clock => new ClockTile(this, kind),
            FurnitureKind.Chest or FurnitureKind.Dresser => new ContainerTile(this, kind),
            FurnitureKind.Door or FurnitureKind.DoorOpen => new DoorTile(this, kind),
            FurnitureKind.Candle or FurnitureKind.Candelabra or FurnitureKind.Lamp => new LightTile(this, kind),
            FurnitureKind.Chandelier or FurnitureKind.Lantern => new HangingLightTile(this, kind),
            _ => new FurnitureTile(this, kind),
        };
    }
}
