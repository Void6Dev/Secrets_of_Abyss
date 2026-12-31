using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using SoADev.Common.Systems.PocketRoom;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace SoADev.Dev.RoomDoors
{
    // Комната за дверью. Пока в ней никого нет, она лежит снимком (PocketSnapshot: блоки, сундуки, таблички,
    // сущности) и списком вещей на полу; при входе разворачивается во втором мире, при выходе сворачивается обратно
    public sealed class DoorRoom
    {
        private const int EdgeTiles = 14;           // толщина тьмы вокруг: свет комнаты сквозь неё не выходит

        public Guid Id { get; private init; }
        public string Interior { get; private init; } = "";
        public Point Size { get; private init; }

        private TagCompound _content;
        private List<TagCompound> _drops = [];

        public static DoorRoom Create(Guid id, string interior) => new()
        {
            Id = id,
            Interior = interior,
            Size = RoomInterior.SizeOf(interior),
        };

        public Rectangle Area => RoomPlace.For(Size);
        private Rectangle WithEdge
        {
            get
            {
                Rectangle area = Area;
                area.Inflate(EdgeTiles, EdgeTiles);
                return area;
            }
        }

        // Развернуть во втором мире. Возвращает место двери наружу
        public Point16 Open()
        {
            Rectangle area = Area, outer = WithEdge;
            int edge = ModContent.TileType<RoomEdge_tile>();
            for (int x = outer.X; x < outer.Right; x++)
            {
                for (int y = outer.Y; y < outer.Bottom; y++)
                {
                    Tile tile = Main.tile[x, y];
                    tile.ClearEverything();
                    if (!area.Contains(x, y))
                        tile.ResetToType((ushort)edge);
                }
            }

            bool fresh = _content == null || !PocketSnapshot.Put(_content, area);
            if (fresh)
                RoomInterior.Build(Interior, area);
            WorldGen.RangeFrame(outer.X, outer.Y, outer.Right, outer.Bottom);

            foreach (TagCompound drop in _drops)
            {
                Item item = ItemIO.Load(drop.GetCompound("item"));
                Vector2 at = area.TopLeft() * 16f + new Vector2(drop.GetFloat("x"), drop.GetFloat("y"));
                int index = Item.NewItem(new EntitySource_WorldEvent(), at, Vector2.Zero, item, noGrabDelay: true);
                if (index < Main.maxItems)
                    Main.item[index].velocity = Vector2.Zero;
            }
            return RoomInterior.EnsureExit(area, Id, fresh);
        }

        // Свернуть: после этого во втором мире на её месте пусто
        public void Close()
        {
            Rectangle area = Area, outer = WithEdge;
            _drops = Main.item.Take(Main.maxItems).Where(item => item.active && !item.IsAir).Select(item => new TagCompound
            {
                ["item"] = ItemIO.Save(item),
                ["x"] = item.position.X - area.X * 16f,
                ["y"] = item.position.Y - area.Y * 16f,
            }).ToList();
            _content = PocketSnapshot.Take(area);

            for (int x = outer.X; x < outer.Right; x++)
            {
                for (int y = outer.Y; y < outer.Bottom; y++)
                {
                    Tile tile = Main.tile[x, y];
                    tile.ClearEverything();
                }
            }
        }

        public TagCompound Save() => new()
        {
            ["id"] = Id.ToByteArray(),
            ["interior"] = Interior,
            ["w"] = Size.X,
            ["h"] = Size.Y,
            ["content"] = _content ?? [],
            ["drops"] = _drops,
        };

        public static DoorRoom Load(TagCompound tag)
        {
            TagCompound content = tag.GetCompound("content");
            return new DoorRoom
            {
                Id = new Guid(tag.GetByteArray("id")),
                Interior = tag.GetString("interior"),
                Size = new Point(tag.GetInt("w"), tag.GetInt("h")),
                _content = content.Count > 0 ? content : null,
                _drops = [.. tag.GetList<TagCompound>("drops")],
            };
        }
    }
}
