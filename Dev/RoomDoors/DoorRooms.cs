using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using SoADev.Common.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent.Events;
using Terraria.ID;
using Terraria.IO;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.UI;

namespace SoADev.Dev.RoomDoors
{
    // Двери с комнатой внутри (прототип, только одиночная игра). Правый клик по двери (RoomDoor_tile) — и герой
    // уже в комнате, которой на карте мира нет: DoorPassage закрывает экран кругом на треть секунды, в темноте
    // SecondWorld подменяет мир, DoorRoom разворачивает комнату. Дверь внутри ведёт обратно на то же место.
    //
    // Пока герой в комнате, снаружи всё стоит: время, существа, вторжения, рост, логика мира у всех модов.
    // Дверь внутри комнаты может вести в другую комнату: путь лежит стопкой (_path), развёрнута всегда одна.
    // Любой телепорт из комнаты (зеркало, раковина, пилон, смерть) сначала возвращает настоящий мир.
    //
    // Сохранение: мир пишется только настоящий. Выход в меню сперва выводит героя, автосохранение ждёт, пока он выйдет
    public class DoorRooms : ModSystem
    {
        private const int LostRange = 150;          // тайлов: вынесло сквозь стену рядом — к двери, дальше — это телепорт по миру
        private const double GrowthPerTile = 1.5e-5;    // как у ванильных подземных тайлов

        private sealed record Visit(DoorRoom Room, Point16 Door, Vector2 From);

        private static readonly Dictionary<Guid, DoorRoom> _rooms = [];
        private static readonly Stack<Visit> _path = new();
        private static Point16 _exit;               // дверь наружу в развёрнутой комнате
        private static bool _saveOwed;
        private static bool _mapWasStill;
        private static Action<int, int, bool, int> _grow;

        public static bool Inside => SecondWorld.Active;
        public static DoorRoom Current => _path.Count > 0 ? _path.Peek().Room : null;
        public static int OutsideMusic { get; private set; }

        public static bool IsExit(RoomDoorEntity door) => Current != null && door.Room == Current.Id;

        // ---------- Дверь ----------

        public static void Use(RoomDoorEntity door)
        {
            if (DoorPassage.Running)
                return;
            if (IsExit(door))
            {
                DoorPassage.Begin(door.Position, Leave);
                return;
            }

            NPC boss = Main.npc.Take(Main.maxNPCs).FirstOrDefault(npc => npc.active && npc.boss);
            if (Main.netMode != NetmodeID.SinglePlayer || boss != null || DD2Event.Ongoing)
            {
                Vector2 above = RoomDoor_tile.WorldArea(door.Position).Top() - new Vector2(0f, 20f);
                if (boss != null)
                    WorldIconPing.ShowBossHead(above, boss.type);
                SoundEngine.PlaySound(SoundID.Tink, above);
                return;
            }

            Guid room = door.Room;
            string interior = door.Interior;
            Point16 place = door.Position;
            DoorPassage.Begin(place, () => Enter(room, interior, place));
        }

        // Место двери, у которой герой оказался; null — идёт запись мира, повторить
        private static Point16? Enter(Guid id, string interior, Point16 door)
        {
            if (!Inside && SecondWorld.Busy)
                return null;

            Player player = Main.LocalPlayer;
            var visit = new Visit(_rooms.GetValueOrDefault(id) ?? DoorRoom.Create(id, interior), door, player.Bottom);
            List<Projectile> company = Gather(player);
            if (Inside)
            {
                Current.Close();
                ClearLife();
            }
            else
            {
                OutsideMusic = Main.curMusic;
                _mapWasStill = WorldGen.noMapUpdate;
                WorldGen.noMapUpdate = true;
                SecondWorld.Enter();
            }

            _path.Push(visit);
            try
            {
                _exit = visit.Room.Open();
                _rooms[id] = visit.Room;
            }
            catch (Exception e)
            {
                ModContent.GetInstance<DoorRooms>().Mod.Logger.Error($"Комната «{interior}» не развернулась, герой остаётся снаружи", e);
                _path.Pop();
                ClearLife();
                if (Current != null)
                    _exit = Current.Open();
                else
                    GoHome();
                Arrive(player, visit.From, company);
                return door;
            }
            Arrive(player, RoomDoor_tile.Threshold(_exit), company);
            return _exit;
        }

        private static Point16? Leave()
        {
            Player player = Main.LocalPlayer;
            List<Projectile> company = Gather(player);
            Visit visit = _path.Peek();
            Current.Close();
            ClearLife();
            _path.Pop();
            if (Current != null)
                _exit = Current.Open();
            else
                GoHome();
            Arrive(player, visit.From, company);
            return visit.Door;
        }

        // Сразу в настоящий мир, сколько бы комнат ни было пройдено. to — куда поставить героя, null — к первой двери
        private static void LeaveAll(Vector2? to = null)
        {
            if (!Inside)
                return;
            DoorPassage.Cancel();
            Player player = Main.LocalPlayer;
            List<Projectile> company = Gather(player);
            Vector2 door = _path.Last().From;
            Current.Close();
            ClearLife();
            _path.Clear();
            GoHome();
            Arrive(player, to ?? door, company);
        }

        private static void GoHome()
        {
            SecondWorld.Leave();
            WorldGen.noMapUpdate = _mapWasStill;
            if (!_saveOwed)
                return;
            _saveOwed = false;
            if (!Main.gameMenu)
                WorldGen.saveAndPlay();
        }

        // ---------- Герой и его спутники ----------

        // Отцепить героя от мира, который сейчас уберут, и забрать с собой питомцев и прислужников
        private static List<Projectile> Gather(Player player)
        {
            player.RemoveAllGrapplingHooks();
            player.StopVanityActions();
            player.SetTalkNPC(-1);
            player.chest = -1;
            player.sign = -1;
            player.channel = false;
            player.piggyBankProjTracker.Clear();
            player.voidLensChest.Clear();
            if (player.mount.Active && player.mount.Cart)
                player.mount.Dismount(player);
            Main.editSign = false;
            Main.npcChatText = "";
            Main.SetNPCShopIndex(0);
            Main.mapFullscreen = false;

            var company = new List<Projectile>();
            for (int i = 0; i < Main.maxProjectiles; i++)
            {
                Projectile projectile = Main.projectile[i];
                if (!projectile.active || projectile.owner != player.whoAmI || !Follows(projectile))
                    continue;
                company.Add(projectile);
                Main.projectile[i] = new Projectile { whoAmI = i };
            }
            return company;
        }

        private static bool Follows(Projectile projectile)
            => projectile.minion || Main.projPet[projectile.type] || ProjectileID.Sets.LightPet[projectile.type];

        private static void Arrive(Player player, Vector2 bottom, List<Projectile> company)
        {
            player.Bottom = bottom;
            player.velocity = Vector2.Zero;
            player.oldPosition = player.position;
            player.fallStart = player.fallStart2 = (int)(player.position.Y / 16f);
            player.gfxOffY = 0f;
            Array.Fill(player.shadowPos, player.position);

            foreach (Projectile projectile in company)
            {
                int slot = Main.projectile[projectile.whoAmI].active
                    ? Array.FindIndex(Main.projectile, 0, Main.maxProjectiles, other => !other.active)
                    : projectile.whoAmI;
                if (slot < 0)
                    continue;
                projectile.whoAmI = slot;
                projectile.Center = player.Center;
                projectile.velocity = Vector2.Zero;
                Array.Fill(projectile.oldPos, projectile.position);
                Main.projectile[slot] = projectile;
                Main.projectileIdentity[projectile.owner, projectile.identity] = slot;
            }

            if (Main.gameMenu)
                return;
            // Как после дальнего телепорта: свет, фон и слои тайлов пересобрать в этом же кадре
            Main.screenPosition = Main.screenLastPosition = player.Center - new Vector2(Main.screenWidth, Main.screenHeight) / 2f;
            Main.renderNow = true;
            Main.maxQ = true;
            Main.instantBGTransitionCounter = 10;
            Lighting.Clear();
            NPC.ResetNetOffsets();
            player.ForceUpdateBiomes();
            Recipe.FindRecipes();
        }

        // Живность и снаряды комнату не переживают, вещи с пола уже в её снимке
        private static void ClearLife()
        {
            for (int i = 0; i < Main.maxNPCs; i++)
                if (Main.npc[i].active)
                    Main.npc[i] = new NPC { whoAmI = i };
            for (int i = 0; i < Main.maxProjectiles; i++)
                if (Main.projectile[i].active)
                    Main.projectile[i] = new Projectile { whoAmI = i };
            for (int i = 0; i < Main.maxItems; i++)
                if (Main.item[i].active)
                    Main.item[i] = new Item { whoAmI = i };
        }

        // ---------- Каждый тик ----------

        public override void PreUpdateEntities()
        {
            if (!Inside)
                return;

            // Свет комнаты не должен открывать карту настоящего мира
            Main.mapTime = Math.Max(Main.mapTime, 5);
            Main.mapDelay = Math.Max(Main.mapDelay, 5);

            Player player = Main.LocalPlayer;
            Rectangle area = Current.Area;
            // Пол под дверью всё-таки выбили — без выхода не оставляем
            if (RoomDoorEntity.Find(_exit) == null)
                _exit = RoomInterior.EnsureExit(area, Current.Id, fresh: false);

            Point at = player.Center.ToTileCoordinates();
            if (player.dead || DoorPassage.Running || area.Contains(at))
                return;

            area.Inflate(LostRange, LostRange);
            if (area.Contains(at))
                Arrive(player, RoomDoor_tile.Threshold(_exit), Gather(player));
            else
                LeaveAll(player.Bottom);
        }

        public override void PostUpdateEverything()
        {
            if (Inside)
                Main.mapFullscreen = false;
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            if (Inside && layers.Find(layer => layer.Name == "Vanilla: Map / Minimap") is { } map)
                map.Active = false;
        }

        // ---------- Настоящий мир стоит ----------

        public override void Load()
        {
            _grow = typeof(WorldGen).GetMethod("UpdateWorld_UndergroundTile", BindingFlags.Static | BindingFlags.NonPublic)
                .CreateDelegate<Action<int, int, bool, int>>();

            On_WorldGen.UpdateWorld_Inner += (orig) =>
            {
                if (Inside)
                    UpdateRoom();
                else
                    orig();
            };
            On_Main.UpdateTime += (orig) => Outside(orig.Invoke);
            On_Main.UpdateInvasion += (orig) => Outside(orig.Invoke);
            On_NPC.SpawnNPC += (orig) => Outside(orig.Invoke);
            foreach (string hook in new[] { nameof(SystemLoader.PreUpdateWorld), nameof(SystemLoader.PostUpdateWorld) })
                MonoModHooks.Add(typeof(SystemLoader).GetMethod(hook), (Action<Action>)Outside);

            // За краем построек видна тьма, а не стены пещер
            On_Main.DrawBackground += (orig, self) => Outside(() => orig(self));

            On_WorldFile.InternalSaveWorld += SaveRealWorld;
            On_Player.Spawn += SpawnOutside;
            On_Player.TeleportationPotion += (orig, self) => FromOutside(self, () => orig(self));
            On_Player.MagicConch += (orig, self) => FromOutside(self, () => orig(self));
            On_Player.DemonConch += (orig, self) => FromOutside(self, () => orig(self));
        }

        private static void Outside(Action update)
        {
            if (!Inside)
                update();
        }

        // От обычного обновления мира комнате нужны провода, сущности, жидкости и рост
        private static void UpdateRoom()
        {
            Wiring.UpdateMech();
            TileEntity.UpdateStart();
            foreach (TileEntity entity in TileEntity.ByID.Values)
                entity.Update();
            TileEntity.UpdateEnd();

            if (++Liquid.skipCount > 1)
            {
                Liquid.UpdateLiquid();
                Liquid.skipCount = 0;
            }

            Rectangle area = Current.Area;
            double growth = area.Width * area.Height * GrowthPerTile * WorldGen.GetWorldUpdateRate();
            if (Main.rand.NextDouble() < growth)
                _grow(Main.rand.Next(area.Left, area.Right), Main.rand.Next(area.Top, area.Bottom), false, 3);
        }

        // ---------- Телепорты и смерть ----------

        private static void FromOutside(Player player, Action teleport)
        {
            if (player.whoAmI == Main.myPlayer)
                LeaveAll();
            teleport();
        }

        private static void SpawnOutside(On_Player.orig_Spawn orig, Player self, PlayerSpawnContext context)
        {
            if (Inside && self.whoAmI == Main.myPlayer)
            {
                LeaveAll();
                // Зелье возврата запомнило место в комнате — пусть портал ведёт к её двери
                if (self.PotionOfReturnOriginalUsePosition != null)
                    self.PotionOfReturnOriginalUsePosition = self.Bottom;
            }
            orig(self, context);
        }

        // ---------- Сохранение ----------

        // Последний рубеж: кто бы ни начал запись, на диск не уйдёт второй мир вместо настоящего
        private static void SaveRealWorld(On_WorldFile.orig_InternalSaveWorld orig, bool useCloudSaving, bool resetTime)
        {
            if (Inside)
            {
                if (!Main.gameMenu)
                {
                    _saveOwed = true;
                    return;
                }
                LeaveAll();
            }
            orig(useCloudSaving, resetTime);
        }

        public override void PreSaveAndQuit() => LeaveAll();

        public override void SaveWorldData(TagCompound tag)
        {
            if (_rooms.Count > 0)
                tag["rooms"] = _rooms.Values.Select(room => room.Save()).ToList();
        }

        public override void LoadWorldData(TagCompound tag)
        {
            foreach (TagCompound saved in tag.GetList<TagCompound>("rooms"))
            {
                DoorRoom room = DoorRoom.Load(saved);
                _rooms[room.Id] = room;
            }
        }

        public override void ClearWorld()
        {
            Forget();
            _rooms.Clear();
        }

        public override void OnWorldUnload() => Forget();

        public override void Unload()
        {
            Forget();
            _rooms.Clear();
            _grow = null;
        }

        private static void Forget()
        {
            DoorPassage.Cancel();
            _path.Clear();
            _saveOwed = false;
            SecondWorld.Release();
        }
    }

    // В комнате играет то же, что играло у двери: иначе за порогом включалась бы музыка пещер
    public class DoorRoomMusic : ModSceneEffect
    {
        public override int Music => DoorRooms.OutsideMusic;
        public override SceneEffectPriority Priority => SceneEffectPriority.BossHigh;
        public override bool IsSceneEffectActive(Player player) => DoorRooms.Inside && DoorRooms.OutsideMusic > 0;
    }
}
