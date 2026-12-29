using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Content.Biomes;
using SoADev.Content.NPCs.Town;
using SoADev.Content.Tiles.Lighthouse;

namespace SoADev.Common.Systems
{
    // Дом Смотрительницы маяка и её появление. Дом — стул в комнате маяка (тайл под ним ваниль
    // находит сама, ночью она на него садится). Его отмечает генератор, когда ставит маяк;
    // в мирах, созданных до неё, маяк ищется по лампе у края мира один раз при загрузке.
    //
    // Появляется при первом заходе в мир. Если её убили, возвращается на следующем рассвете.
    // Всё это делает только сервер (или одиночная игра)
    //
    // Полы в комнатах маяка — платформы: сквозь них идёт лестница. Ваниль ищет «пол дома»
    // только по сплошным блокам (NPC.AI_007_FindGoodRestingSpot), проваливалась сквозь
    // платформу на нижний этаж и ночью уводила её туда, где стула нет. Поэтому для неё пол
    // дома подменён: это тайл под стулом, как ваниль и считает для стула (верх стула + 2)
    public class LighthouseKeeperSystem : ModSystem
    {
        private const int CheckIntervalTicks = 60;
        private const int LampSearchWidth = 200;   // столбцов от края мира, где ищется лампа маяка
        private const int RoomSearchDepth = 70;    // тайлов вниз от лампы, где ищется стул

        private const float MaxTilesFromHome = 100f; // дальше ваниль жителя у пилона не считает

        public static Point Home { get; private set; } = new(-1, -1);
        public static bool HasHome => Home.X > 0 && Home.Y > 0;

        // Какую смену у лампы она уже отработала: -1 — ещё ни одной, 0 — утром погасила, 1 — вечером зажгла.
        // Пишет её поход (LighthouseKeeper.Lamp.cs), хранится в мире
        public static int LampDuty = -1;

        private static bool _spawnedOnce;
        private static bool _searched;
        private static bool _wasDay;
        private static int _tick;

        private delegate void OrigRestingSpot(NPC self, int myTileX, int myTileY, out int floorX, out int floorY);
        private delegate void HookRestingSpot(OrigRestingSpot orig, NPC self, int myTileX, int myTileY, out int floorX, out int floorY);

        public override void Load()
        {
            MethodInfo method = typeof(NPC).GetMethod("AI_007_FindGoodRestingSpot", BindingFlags.NonPublic | BindingFlags.Instance);
            if (method != null)
                MonoModHooks.Add(method, (HookRestingSpot)RestingSpot);
            else
                Mod.Logger.Warn("NPC.AI_007_FindGoodRestingSpot не найден: смотрительница будет искать пол по-ванильному");

            On_TeleportPylonsSystem.DoesPositionHaveEnoughNPCs += KeeperCountsForTwo;
        }

        // Для пилонов (и покупки, и телепорта) она одна считается за двух жителей: соседей у маяка нет
        private static bool KeeperCountsForTwo(On_TeleportPylonsSystem.orig_DoesPositionHaveEnoughNPCs orig, int necessaryNPCCount, Point16 centerPoint)
            => orig(necessaryNPCCount, centerPoint)
                || KeeperLivesNear(centerPoint) && orig(necessaryNPCCount - 1, centerPoint);

        // Условия те же, что ваниль ставит каждому жителю: дом в зоне пилона и сама не ушла далеко
        private static bool KeeperLivesNear(Point16 centerPoint)
        {
            int index = NPC.FindFirstNPC(ModContent.NPCType<LighthouseKeeper>());
            if (index < 0 || Main.npc[index].homeless)
                return false;

            NPC keeper = Main.npc[index];
            var area = new Rectangle(centerPoint.X - Main.buffScanAreaWidth / 2, centerPoint.Y - Main.buffScanAreaHeight / 2,
                Main.buffScanAreaWidth, Main.buffScanAreaHeight);
            var home = new Vector2(keeper.homeTileX, keeper.homeTileY);
            return area.Contains(keeper.homeTileX, keeper.homeTileY)
                && Vector2.Distance(home, keeper.Center / 16f) < MaxTilesFromHome;
        }

        private static void RestingSpot(OrigRestingSpot orig, NPC self, int myTileX, int myTileY, out int floorX, out int floorY)
        {
            orig(self, myTileX, myTileY, out floorX, out floorY);
            if (HasHome && self.type == ModContent.NPCType<LighthouseKeeper>())
            {
                floorX = Home.X;
                floorY = Home.Y + 1;
            }
        }

        public override void ClearWorld()
        {
            Home = new Point(-1, -1);
            _spawnedOnce = false;
            _searched = false;
            _wasDay = Main.dayTime;
            _tick = 0;
            LampDuty = -1;
        }

        public override void SaveWorldData(TagCompound tag)
        {
            if (HasHome)
            {
                tag["keeperHomeX"] = Home.X;
                tag["keeperHomeY"] = Home.Y;
            }
            if (_spawnedOnce)
                tag["keeperSpawned"] = true;
            if (LampDuty >= 0)
                tag["keeperLampDuty"] = LampDuty;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            Home = tag.ContainsKey("keeperHomeX")
                ? new Point(tag.GetInt("keeperHomeX"), tag.GetInt("keeperHomeY"))
                : new Point(-1, -1);
            _spawnedOnce = tag.ContainsKey("keeperSpawned");
            LampDuty = tag.ContainsKey("keeperLampDuty") ? tag.GetInt("keeperLampDuty") : -1;
        }

        // Генератор: маяк только что поставлен в этот прямоугольник (в тайлах)
        public static void SetHomeFromLighthouse(Rectangle area)
        {
            if (TryFindChair(area, out Point chair))
                Home = chair;
        }

        public override void PostUpdateWorld()
        {
            if (++_tick % CheckIntervalTicks != 0)
                return;

            if (!HasHome && !_searched)
            {
                _searched = true;
                SearchExistingLighthouse();
            }
            if (!HasHome)
                return;

            bool dawn = Main.dayTime && !_wasDay;
            _wasDay = Main.dayTime;

            if (NPC.AnyNPCs(ModContent.NPCType<LighthouseKeeper>()))
                return;

            // Первый раз — сразу, после смерти — на рассвете, как ванильные жители
            if (!_spawnedOnce || dawn)
                Spawn();
        }

        private static void Spawn()
        {
            // Встаёт на пол под стулом (платформа тоже держит)
            int index = NPC.NewNPC(new EntitySource_WorldEvent(), Home.X * 16 + 8, (Home.Y + 1) * 16,
                ModContent.NPCType<LighthouseKeeper>());
            if (index >= Main.maxNPCs)
                return;

            NPC npc = Main.npc[index];
            npc.UpdateHomeTileState(false, Home.X, Home.Y);
            npc.netUpdate = true;
            _spawnedOnce = true;
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.SyncNPC, number: index);
        }

        // Мир создан до неё: маяк ищется по его лампе на краю мира со стороны Ничьего берега
        private static void SearchExistingLighthouse()
        {
            int side = NobodysShoreWorldData.OceanSide;
            if (side == 0)
                return;

            int lampType = ModContent.TileType<LighthouseLamp_tile>();
            int fromX = side == -1 ? 10 : Main.maxTilesX - 10 - LampSearchWidth;
            int toX = fromX + LampSearchWidth;
            int toY = Math.Max(20, NobodysShoreWorldData.WaterTopY);

            for (int x = fromX; x < toX; x++)
            {
                for (int y = 10; y < toY; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (!tile.HasTile || tile.TileType != lampType)
                        continue;

                    var room = new Rectangle(x - 16, y, 34, RoomSearchDepth);
                    if (TryFindChair(room, out Point chair))
                    {
                        Home = chair;
                        return;
                    }
                }
            }
        }

        // Нижний тайл стула; если стульев несколько — самый нижний (жилая комната под фонарём)
        private static bool TryFindChair(Rectangle area, out Point chair)
        {
            chair = new Point(-1, -1);
            for (int x = Math.Max(area.Left, 1); x < Math.Min(area.Right, Main.maxTilesX - 1); x++)
            {
                for (int y = Math.Max(area.Top, 1); y < Math.Min(area.Bottom, Main.maxTilesY - 1); y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.HasTile && tile.TileType == TileID.Chairs && tile.TileFrameY % 40 == 18 && y > chair.Y)
                        chair = new Point(x, y);
                }
            }
            return chair.X > 0;
        }
    }
}
