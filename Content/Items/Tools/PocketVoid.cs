using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Common.Graphics;
using SoADev.Common.Systems.PocketRoom;
using SoADev.Content.Projectiles;

namespace SoADev.Content.Items.Tools
{
    // Карманная пустота — бархатный мешочек Пустотного скитальца. Зажать в руке: мешок раскрывается,
    // из горла крутит воронку, и вокруг игрока понемногу проступает комната 12x8 — в ней можно
    // строить и селить жителей. Зажать снова (откуда угодно) — комната уходит в мешок со всем
    // содержимым, а место становится таким, каким было. Сама комната живёт в мешке (Room),
    // пока развёрнута — в мире (PocketRoomSystem), а в мешке остаётся её копия на случай потери мира.
    // Анимация и воронка — PocketVoidHoldout. Спрайты — Docs/art_sources/PocketVoid*.aseprite
    public class PocketVoid : ModItem
    {
        public Guid Id;                 // пусто до первого раскрытия
        public TagCompound Room;        // свёрнутая комната; null — ещё не раскрывали (будет новая)
        public bool Open;               // развёрнута в мире OpenWorld
        public Guid OpenWorld;

        public enum Mode { Open, Close }

        public override void SetStaticDefaults() => Item.ResearchUnlockCount = 1;

        public override void SetDefaults()
        {
            Item.width = 26;
            Item.height = 34;
            Item.useStyle = ItemUseStyleID.Shoot;
            Item.useTime = Item.useAnimation = 20;
            Item.channel = true;
            Item.noUseGraphic = true;
            Item.noMelee = true;
            Item.shoot = ModContent.ProjectileType<PocketVoidHoldout>();
            Item.shootSpeed = 1f;
            Item.rare = ItemRarityID.Purple;
            Item.value = Item.sellPrice(gold: 10);
        }

        public override bool CanUseItem(Player player)
        {
            if (player.ownedProjectileCounts[Item.shoot] > 0)
                return false;
            if (player.whoAmI != Main.myPlayer)
                return true;
            return Plan(player, out _, out _);
        }

        public override bool Shoot(Player player, EntitySource_ItemUse_WithAmmo source, Vector2 position, Vector2 velocity, int type, int damage, float knockback)
        {
            if (!Plan(player, out Mode mode, out Rectangle area))
                return false;
            Projectile.NewProjectile(source, player.MountedCenter, Vector2.Zero, type, 0, 0f, player.whoAmI,
                (float)mode, area.X, area.Y);
            return false;
        }

        // Что сделает мешок сейчас. Запись мира главнее флага: комната этого мешка развёрнута
        // здесь — свернуть; развёрнута в другом мире — никуда; иначе раскрыть вокруг игрока
        // (если флаг говорит «развёрнута тут», а записи нет — мир откатили: раскрываем копию)
        public bool Plan(Player player, out Mode mode, out Rectangle area)
        {
            mode = Mode.Open;
            area = PocketRoomSystem.AreaAround(player);

            PocketRoomSystem.Room record = PocketRoomSystem.Find(Id);
            if (record != null)
            {
                mode = Mode.Close;
                area = record.Area;
                return true;
            }

            if (Open && OpenWorld != PocketRoomSystem.WorldId)
            {
                if (player.whoAmI == Main.myPlayer)
                    PocketVoidFx.Elsewhere(player);
                return false;
            }

            var bad = new List<Point>();
            if (PocketRoomSystem.CanOpen(area, bad))
                return true;
            if (player.whoAmI == Main.myPlayer)
                PocketVoidFx.Refuse(area, bad);
            return false;
        }

        // Мешок дождался своей минуты (воронка закрыла всё место): одиночная игра делает сразу,
        // клиент просит сервер и ждёт ответа (ApplyResult)
        public void Swap(Player player, Mode mode, Rectangle area)
        {
            if (Id == Guid.Empty)
                Id = Guid.NewGuid();

            if (Main.netMode == NetmodeID.SinglePlayer)
            {
                if (mode == Mode.Open)
                {
                    var bad = new List<Point>();
                    bool ok = PocketRoomSystem.Open(Id, area, Room, bad);
                    ApplyResult(player, ok ? PocketRoomSystem.Result.Opened : PocketRoomSystem.Result.Refused, Id, area, null, bad);
                }
                else
                {
                    TagCompound room = PocketRoomSystem.Close(Id);
                    ApplyResult(player, room != null ? PocketRoomSystem.Result.Closed : PocketRoomSystem.Result.Failed, Id, area, room, null);
                }
                return;
            }

            if (mode == Mode.Open)
                PocketRoomSystem.RequestOpen(Id, area, Room);
            else
                PocketRoomSystem.RequestClose(Id);
        }

        public static void ApplyResult(Player player, PocketRoomSystem.Result result, Guid id, Rectangle area,
            TagCompound room, List<Point> bad)
        {
            foreach (PocketVoid bag in FindBag(player, id))
            {
                if (result == PocketRoomSystem.Result.Opened)
                {
                    bag.Open = true;
                    bag.OpenWorld = PocketRoomSystem.WorldId;
                }
                else if (result == PocketRoomSystem.Result.Closed)
                {
                    bag.Room = room;
                    bag.Open = false;
                    bag.OpenWorld = Guid.Empty;
                }
            }
            if (result == PocketRoomSystem.Result.Refused)
                PocketVoidFx.Refuse(area, bad);
            PocketVoidHoldout.Resolve(player, result is PocketRoomSystem.Result.Opened or PocketRoomSystem.Result.Closed);
        }

        // Мешок с курсора живёт сразу в двух местах: Main.mouseItem и ячейка 58, и пока им машут, игра
        // каждый тик копирует вторую в первый. Исход пишем в обе
        private static List<PocketVoid> FindBag(Player player, Guid id)
        {
            var found = new List<PocketVoid>();
            foreach (Item item in new[] { Main.mouseItem, player.inventory[58] })
            {
                if (item?.ModItem is PocketVoid held && held.Id == id)
                    found.Add(held);
            }
            for (int i = 0; i < 58 && found.Count == 0; i++)
            {
                if (player.inventory[i]?.ModItem is PocketVoid bag && bag.Id == id)
                    found.Add(bag);
            }
            return found;
        }

        // --- Хранение ---

        // Снимок комнаты после создания не меняется (только заменяется целиком), поэтому
        // делить его между копиями предмета безопасно
        public override ModItem Clone(Item newEntity)
        {
            var clone = (PocketVoid)base.Clone(newEntity);
            clone.Room = Room;
            return clone;
        }

        public override void SaveData(TagCompound tag)
        {
            if (Id != Guid.Empty)
                tag["id"] = Id.ToString();
            if (Room != null)
                tag["room"] = Room;
            if (Open)
                tag["world"] = OpenWorld.ToString();
        }

        public override void LoadData(TagCompound tag)
        {
            Id = Guid.TryParse(tag.GetString("id"), out Guid id) ? id : Guid.Empty;
            Room = tag.ContainsKey("room") ? tag.GetCompound("room") : null;
            Open = Guid.TryParse(tag.GetString("world"), out Guid world);
            OpenWorld = Open ? world : Guid.Empty;
        }

        // Комната едет вместе с предметом: выброшенный или переложенный мешок не теряет её
        public override void NetSend(BinaryWriter writer)
        {
            writer.Write(Id.ToByteArray());
            writer.Write(Open);
            writer.Write(OpenWorld.ToByteArray());
            byte[] bytes = Room == null ? Array.Empty<byte>() : PocketSnapshot.ToBytes(Room);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        public override void NetReceive(BinaryReader reader)
        {
            Id = new Guid(reader.ReadBytes(16));
            Open = reader.ReadBoolean();
            OpenWorld = new Guid(reader.ReadBytes(16));
            byte[] bytes = reader.ReadBytes(reader.ReadInt32());
            Room = bytes.Length > 0 ? PocketSnapshot.FromBytes(bytes) : null;
        }

        public override void ModifyTooltips(List<TooltipLine> tooltips)
        {
            if (Open)
                tooltips.Add(new TooltipLine(Mod, "PocketOpen", this.GetLocalization("Unfolded").Value)
                {
                    OverrideColor = new Color(190, 150, 255)
                });
        }

        // Название — окно в тот же космос, что внутри мешка
        public override bool PreDrawTooltipLine(DrawableTooltipLine line, ref int yOffset)
            => line.Mod != "Terraria" || line.Name != "ItemName" || !SpaceText.DrawLine(line);
    }
}
