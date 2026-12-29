using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Common.Utils;

namespace SoADev.Common.Systems.PocketRoom
{
    // Снимок прямоугольника мира со всем, что живёт в нём отдельно от тайлов: сундуки с вещами,
    // таблички с текстом, сущности блоков (рамки, стойки, манекены, тарелки, датчики, модовые).
    // Take уносит: после него в области нет ни сундуков, ни табличек, ни сущностей, а тайлы
    // остаются на месте до Put следующего снимка. Только сервер или одиночная игра.
    // Тайлы пишет StructureIO (тот же формат, что у построек), координаты внутри — от угла области.
    public static class PocketSnapshot
    {
        public static TagCompound Take(Rectangle area)
        {
            return new TagCompound
            {
                ["s"] = StructureIO.ToTag(StructureIO.Capture(area)),
                ["chests"] = TakeChests(area),
                ["signs"] = TakeSigns(area),
                ["te"] = TakeEntities(area),
            };
        }

        // false — снимок не того размера (повреждён): мир не тронут
        public static bool Put(TagCompound tag, Rectangle area)
        {
            StructureData data = StructureIO.FromTag(tag.GetCompound("s"));
            if (data == null || data.Width != area.Width || data.Height != area.Height)
                return false;

            StructureIO.Place(data, area.X, area.Y);
            PutChests(tag.GetList<TagCompound>("chests"), area);
            PutSigns(tag.GetList<TagCompound>("signs"), area);
            PutEntities(tag.GetList<TagCompound>("te"), area);
            Settle(area);
            return true;
        }

        // --- Сундуки ---

        private static List<TagCompound> TakeChests(Rectangle area)
        {
            var list = new List<TagCompound>();
            for (int c = 0; c < Main.maxChests; c++)
            {
                Chest chest = Main.chest[c];
                if (chest == null || !area.Contains(chest.x, chest.y))
                    continue;

                var items = new List<TagCompound>();
                for (int s = 0; s < chest.item.Length; s++)
                {
                    Item item = chest.item[s];
                    if (item != null && !item.IsAir)
                        items.Add(new TagCompound { ["slot"] = s, ["item"] = ItemIO.Save(item) });
                }
                list.Add(new TagCompound
                {
                    ["x"] = chest.x - area.X,
                    ["y"] = chest.y - area.Y,
                    ["name"] = chest.name ?? "",
                    ["items"] = items,
                });
                ChestRemoval.Remove(c);
            }
            return list;
        }

        private static void PutChests(IList<TagCompound> list, Rectangle area)
        {
            foreach (TagCompound t in list)
            {
                int x = area.X + t.GetInt("x"), y = area.Y + t.GetInt("y");
                int c = Chest.FindChest(x, y);
                if (c < 0)
                    c = Chest.CreateChest(x, y);

                IList<TagCompound> items = t.GetList<TagCompound>("items");
                if (c < 0)
                {
                    // Мир упёрся в предел сундуков: вещи не пропадают, а высыпаются на месте
                    foreach (TagCompound it in items)
                        DropItem(ItemIO.Load(it.GetCompound("item")), x, y);
                    continue;
                }

                Chest chest = Main.chest[c];
                chest.name = t.GetString("name");
                for (int s = 0; s < chest.item.Length; s++)
                    chest.item[s] = new Item();
                foreach (TagCompound it in items)
                {
                    int slot = it.GetInt("slot");
                    Item item = ItemIO.Load(it.GetCompound("item"));
                    if (slot >= 0 && slot < chest.item.Length)
                        chest.item[slot] = item;
                    else
                        DropItem(item, x, y);
                }
            }
        }

        private static void DropItem(Item item, int x, int y)
        {
            if (item == null || item.IsAir)
                return;
            int index = Item.NewItem(new EntitySource_WorldEvent(), new Rectangle(x * 16, y * 16, 32, 32), item);
            if (Main.netMode == NetmodeID.Server && index >= 0)
                NetMessage.SendData(MessageID.SyncItem, -1, -1, null, index, 1f);
        }

        // --- Таблички ---

        private static List<TagCompound> TakeSigns(Rectangle area)
        {
            var list = new List<TagCompound>();
            for (int s = 0; s < Main.sign.Length; s++)
            {
                Sign sign = Main.sign[s];
                if (sign == null || !area.Contains(sign.x, sign.y))
                    continue;
                list.Add(new TagCompound { ["x"] = sign.x - area.X, ["y"] = sign.y - area.Y, ["text"] = sign.text ?? "" });
                Main.sign[s] = null;
            }
            return list;
        }

        private static void PutSigns(IList<TagCompound> list, Rectangle area)
        {
            foreach (TagCompound t in list)
            {
                int x = area.X + t.GetInt("x"), y = area.Y + t.GetInt("y");
                if (!Main.tile[x, y].HasTile || !Main.tileSign[Main.tile[x, y].TileType])
                    continue;
                int s = Sign.ReadSign(x, y, CreateIfMissing: true);
                if (s >= 0)
                    Main.sign[s].text = t.GetString("text");
            }
        }

        // --- Сущности блоков ---
        // Сохраняем так же, как tML пишет их в мир (SaveData: ванильные рамки и манекены там
        // хранят вещи, в том числе модовые). Ставим обычной постановкой — она же заводит то,
        // чего SaveData не помнит (тип логического датчика по кадру), — и сверху LoadData.

        private static List<TagCompound> TakeEntities(Rectangle area)
        {
            var list = new List<TagCompound>();
            var gone = new List<TileEntity>();
            lock (TileEntity.EntityCreationLock)
            {
                foreach (TileEntity te in TileEntity.ByID.Values)
                {
                    if (area.Contains(te.Position.X, te.Position.Y))
                        gone.Add(te);
                }

                foreach (TileEntity te in gone)
                {
                    var data = new TagCompound();
                    te.SaveData(data);
                    var t = new TagCompound
                    {
                        ["x"] = te.Position.X - area.X,
                        ["y"] = te.Position.Y - area.Y,
                        ["data"] = data,
                    };
                    if (te is ModTileEntity modEntity)
                        t["mod"] = modEntity.FullName;
                    else
                        t["v"] = (int)te.type;
                    list.Add(t);

                    TileEntity.ByID.Remove(te.ID);
                    TileEntity.ByPosition.Remove(te.Position);
                }
            }

            // Сущности нет в словаре — клиенты по этому сообщению её у себя удаляют
            if (Main.netMode == NetmodeID.Server)
            {
                foreach (TileEntity te in gone)
                    NetMessage.SendData(MessageID.TileEntitySharing, -1, -1, null, te.ID, te.Position.X, te.Position.Y);
            }
            return list;
        }

        private static void PutEntities(IList<TagCompound> list, Rectangle area)
        {
            foreach (TagCompound t in list)
            {
                int x = area.X + t.GetInt("x"), y = area.Y + t.GetInt("y");
                var pos = new Point16(x, y);
                int type;
                ModTileEntity template = null;
                if (t.ContainsKey("mod"))
                {
                    if (!ModContent.TryFind(t.GetString("mod"), out template))
                        continue;   // мод сущности выгружен — блок останется без неё
                    type = template.Type;
                }
                else
                {
                    type = t.GetInt("v");
                }

                if (!TileEntity.ByPosition.TryGetValue(pos, out TileEntity te))
                {
                    if (template != null)
                        template.Place(x, y);
                    else if (TileEntity.manager.CheckValidTile(type, x, y))
                        TileEntity.PlaceEntityNet(x, y, type);
                    TileEntity.ByPosition.TryGetValue(pos, out te);
                }
                if (te == null || te.type != type)
                    continue;

                TagCompound data = t.GetCompound("data");
                if (data.Count > 0)
                    te.LoadData(data);
                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.TileEntitySharing, -1, -1, null, te.ID, x, y);
            }
        }

        // Вода внутри и у краёв должна снова потечь, а клиенты — увидеть новую область целиком
        private static void Settle(Rectangle area)
        {
            for (int x = area.X - 1; x <= area.Right; x++)
            {
                for (int y = area.Y - 1; y <= area.Bottom; y++)
                {
                    if (WorldGen.InWorld(x, y) && Main.tile[x, y].LiquidAmount > 0)
                        Liquid.AddWater(x, y);
                }
            }

            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendTileSquare(-1, area.X - 1, area.Y - 1, area.Width + 2, area.Height + 2);
        }

        // --- Перевозка снимка по сети и в данных предмета ---

        public static byte[] ToBytes(TagCompound tag)
        {
            using var stream = new MemoryStream();
            TagIO.ToStream(tag, stream, compress: true);
            return stream.ToArray();
        }

        public static TagCompound FromBytes(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes);
            return TagIO.FromStream(stream, compressed: true);
        }
    }
}
