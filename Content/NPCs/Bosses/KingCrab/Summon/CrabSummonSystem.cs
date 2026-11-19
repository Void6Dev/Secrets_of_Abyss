using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Chat;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoA.Common.Systems;
using SoA.Content.Items.BossSummons;
using SoA.Content.Tiles.Shrines;

namespace SoA.Content.NPCs.Bosses.KingCrab
{
    internal enum SummonPhase : byte
    {
        Idle,
        Awaken,       // алтарь отозвался: свет, звук, жемчужина
        Tremor,       // нарастающая дрожь: что-то огромное идёт снизу
        Carry,        // волна накрывает экран, игроки схвачены течением
        Arrive,       // игроки уже на арене, волна отступает
        Fight,        // король в бою; система только ждёт конца
        AwaitReturn,  // король пал: время собрать добычу перед обратной дорогой
        ReturnCarry,
        ReturnArrive,
        Snatch,       // призыв с переносом: клешня из-под пола хватает призвавшего и швыряет (CrabAltarClaw)
    }

    // Что призыв передаёт королю в OnSpawn
    internal readonly record struct CrabSpawnPlan(bool Valid, bool Short, int Side, bool Transfer, bool GroundExit, Vector2 Pearl);

    // Призыв короля как событие мира. Клиенты только рисуют: всё решает сервер (или одиночная игра),
    // поэтому король не задвоится ни от двух игроков у алтаря, ни от повторных кликов.
    //
    // Алтарь → проверка площадки (CrabArena) → при необходимости перенос на ближайшую сушу →
    // король. После боя перенесённых игроков возвращают туда, откуда взяли, если там безопасно.
    //
    // Состояние одно на мир и идёт по фазам. Смену фазы сервер рассылает пакетом с длительностью,
    // поэтому клиент не считает расписание сам и не разъезжается с сервером
    public class CrabSummonSystem : ModSystem
    {
        // ---------- РАСПИСАНИЕ, ТИКИ ----------
        // Полная сцена — первый раз; короткая — после победы или уже показанного вступления
        private const int AwakenFull = 75;
        private const int AwakenShort = 30;
        private const int TremorFull = 75;
        private const int TremorShort = 30;
        private const int CarryFull = 36;
        private const int CarryShort = 24;
        private const int ArriveFull = 60;
        private const int ArriveShort = 40;
        private const int VictoryWait = 600;       // король пал: 10 с на добычу
        private const int FledWait = 180;          // король ушёл сам (несчастный случай, сбой)
        private const int LootExtendTicks = 300;   // добыча ещё лежит — ждём дольше
        private const int LootExtendsMax = 3;
        private const int ReturnCarryTicks = 36;
        private const int ReturnArriveTicks = 60;
        private const int ClientFailsafeTicks = 1800; // потерялся пакет на клиенте — фаза не повиснет

        // ---------- УЧАСТНИКИ ----------
        private const float MaxAltarReachPx = 480f;      // с такого расстояния можно ткнуть в алтарь
        private const float CarryRangePx = 120f * 16f;   // кого уносит вместе с призвавшим
        private const float ReturnLeaveRangePx = 200f * 16f; // ушёл дальше с арены — решил остаться
        private const float ArrivalSpacingPx = 40f;      // игроков не ставит друг в друга
        private const float FarAnnounceRangePx = 3000f;

        // ---------- МЕСТО ВЫХОДА ----------
        private const float PearlForwardPx = 170f;       // жемчужина лежит впереди игроков, в сторону короля
        private const float KingExitPx = 380f;           // как у IntroStopDistance
        private const float KingExitWithPearlPx = 345f;  // король стоит за жемчужиной
        private const int ExitReachTiles = 32;           // сторона короля: выход и туша

        private const int ReturnSearchRows = 3;
        private const int ReturnSearchColumns = 4;
        private const float ReturnBossClearPx = 2000f;

        private static readonly Color AwakenColor = new(140, 210, 255);
        private static readonly Color BossColor = new(175, 75, 255);

        // ---------- ОБЩЕЕ СОСТОЯНИЕ ----------
        internal static SummonPhase CurrentPhase { get; private set; }
        internal static int PhaseTicks { get; private set; }
        internal static int PhaseDuration { get; private set; } = 1;
        internal static bool IsShort { get; private set; }
        internal static bool Transfers { get; private set; }
        internal static Point16 Altar { get; private set; }
        internal static ArenaReport Site { get; private set; }
        internal static Vector2 Pearl { get; private set; }
        internal static int Grabbed { get; private set; } = -1; // кого хватает клешня у алтаря

        // Кто участвует: для призыва на месте — зрители сцены, для переноса — кого несёт.
        // На сервере — истина, на клиенте — копия из пакета
        internal static readonly HashSet<int> Carried = new();

        internal static float PhaseProgress => MathHelper.Clamp(PhaseTicks / (float)Math.Max(1, PhaseDuration), 0f, 1f);
        internal static int PhaseTicksLeft => Math.Max(0, PhaseDuration - PhaseTicks);

        internal static bool Busy => CurrentPhase != SummonPhase.Idle;

        internal static bool IsCarried(int who)
            => CurrentPhase is SummonPhase.Carry or SummonPhase.Arrive or SummonPhase.ReturnCarry or SummonPhase.ReturnArrive
               && Carried.Contains(who);

        // Только сервер
        private static int _summoner = -1;
        private static int _side;
        private static bool _groundExit;
        private static bool _kingSlain;
        private static int _lootExtends;
        private static CrabSpawnPlan _pendingPlan;
        private static readonly Dictionary<int, Vector2> Origins = new();
        private static readonly Dictionary<int, Vector2> ReturnSpots = new();
        private static Vector2 _deathPoint;

        private static int KingType => ModContent.NPCType<King_crab>();

        public override void ClearWorld() => Reset();

        private static void Reset()
        {
            CurrentPhase = SummonPhase.Idle;
            PhaseTicks = 0;
            PhaseDuration = 1;
            Carried.Clear();
            Origins.Clear();
            ReturnSpots.Clear();
            _summoner = -1;
            _kingSlain = false;
            _lootExtends = 0;
            _pendingPlan = default;
            Pearl = Vector2.Zero;
            Grabbed = -1;
        }

        #region Запрос

        // Клиентская сторона: ПКМ по алтарю. Решение примет сервер
        internal static void RequestSummon(Player player, Point16 altar)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                ModPacket packet = ModContent.GetInstance<SoA>().GetPacket();
                packet.Write((byte)SoAPacketType.CrabSummonRequest);
                packet.Write(altar.X);
                packet.Write(altar.Y);
                packet.Send();
                return;
            }
            TryBegin(player.whoAmI, altar);
        }

        internal static void HandleRequest(BinaryReader reader, int sender)
        {
            var altar = new Point16(reader.ReadInt16(), reader.ReadInt16());
            if (Main.netMode == NetmodeID.Server)
                TryBegin(sender, altar);
        }

        private static void TryBegin(int who, Point16 altar)
        {
            Player player = Main.player[who];
            if (!player.active || player.dead)
                return;

            // Повторный клик того же игрока молчит, чужой — узнаёт, почему алтарь занят
            if (Busy)
            {
                if (who != _summoner)
                    Tell(who, "AltarBusy");
                return;
            }
            if (NPC.AnyNPCs(KingType))
            {
                Tell(who, "AltarBusy");
                return;
            }

            // Данные пришли от клиента: проверяем алтарь и то, что игрок действительно рядом
            Tile tile = Framing.GetTileSafely(altar.X, altar.Y);
            if (!tile.HasTile || tile.TileType != ModContent.TileType<CrabRoyalAltar_tile>())
                return;
            if (player.Distance(CrabRoyalAltar_tile.AltarCenter(altar)) > MaxAltarReachPx)
                return;
            if (!player.HasItem(ModContent.ItemType<CrabRoyalBait>()))
                return;

            if (!PickArena(player, out ArenaReport site, out bool transfer))
            {
                Tell(who, "AltarNoArena");
                return;
            }

            _summoner = who;
            IsShort = DownedBossSystem.downedKingCrab || DownedBossSystem.seenKingCrabIntro;
            Transfers = transfer;
            Altar = altar;
            Site = site;
            _kingSlain = false;
            _lootExtends = 0;
            Origins.Clear();
            ReturnSpots.Clear();

            Carried.Clear();
            Vector2 altarCenter = CrabRoyalAltar_tile.AltarCenter(altar);
            foreach (Player p in Main.ActivePlayers)
            {
                if (!p.dead && p.Distance(altarCenter) <= CarryRangePx)
                    Carried.Add(p.whoAmI);
            }
            Carried.Add(who);

            PlanExit();
            SetPhase(SummonPhase.Awaken, IsShort ? AwakenShort : AwakenFull);
            // Выделенный сервер эффектов не рисует (CrabSummonFx), но жемчужина в чаше нужна и ему:
            // по ней король на спавне находит алтарь (King_crab.ClaimFeast)
            if (Main.dedServ)
                CrabRoyalAltar_tile.AwakenEffects(altar, offerPearl: true);
            if (transfer)
                PreloadArena();
        }

        private static bool PickArena(Player player, out ArenaReport site, out bool transfer)
        {
            transfer = false;
            bool hasFloor = CrabArena.FloorUnder(player, out Point feet);
            if (hasFloor)
            {
                site = CrabArena.Evaluate(feet.X, feet.Y);
                if (site.Suitable)
                    return true;
            }
            else
            {
                feet = player.Center.ToTileCoordinates();
            }

            transfer = true;
            return CrabArena.FindLand(feet, out site);
        }

        // Король выходит со стороны моря: за спиной игрока остаётся суша, куда отступать.
        // Если у моря тесно, то с другой стороны
        private static void PlanExit()
        {
            int sea = KingCrabStorm.SeaDirection(Site.FloorWorld.X);
            int reachSea = sea < 0 ? Site.Left : Site.Right;
            int reachLand = sea < 0 ? Site.Right : Site.Left;
            _side = reachSea >= ExitReachTiles || reachSea >= reachLand ? sea : -sea;

            Pearl = Vector2.Zero;
            if (Transfers // жемчужина едет с волной на каждом призыве, не только на первом
                && CrabArena.PointOnFloor(Site, Site.FloorWorld.X + _side * PearlForwardPx, out Vector2 point))
                Pearl = point;

            float exitX = Site.FloorWorld.X + _side * (Pearl != Vector2.Zero ? KingExitWithPearlPx : KingExitPx);
            _groundExit = CrabArena.DryGroundAt(Site, exitX);
        }

        #endregion

        #region Фазы

        public override void PostUpdateWorld()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || CurrentPhase == SummonPhase.Idle)
                return;

            PhaseTicks++;

            DropMissingParticipants();
            if (Carried.Count == 0 && CurrentPhase != SummonPhase.Fight)
            {
                // Ритуал некому завершить: все вышли или погибли
                GoIdle();
                return;
            }

            switch (CurrentPhase)
            {
                case SummonPhase.Awaken:
                    if (PhaseTicks >= PhaseDuration)
                        SetPhase(SummonPhase.Tremor, IsShort ? TremorShort : TremorFull);
                    break;
                case SummonPhase.Tremor:
                    if (PhaseTicks >= PhaseDuration)
                    {
                        if (Transfers && Carried.Contains(_summoner))
                        {
                            // Сначала клешня хватает и швыряет призвавшего, потом волна
                            PreloadArena();
                            Grabbed = _summoner;
                            SetPhase(SummonPhase.Snatch, CrabAltarClaw.TotalTicks);
                        }
                        else if (Transfers)
                        {
                            PreloadArena();
                            SetPhase(SummonPhase.Carry, IsShort ? CarryShort : CarryFull);
                        }
                        else
                        {
                            SpawnKing();
                        }
                    }
                    break;
                case SummonPhase.Snatch:
                    if (PhaseTicks >= PhaseDuration)
                    {
                        Grabbed = -1;
                        SetPhase(SummonPhase.Carry, CarryFull);
                    }
                    break;
                case SummonPhase.Carry:
                    if (PhaseTicks >= PhaseDuration)
                    {
                        CarryToArena();
                        SetPhase(SummonPhase.Arrive, IsShort ? ArriveShort : ArriveFull);
                    }
                    break;
                case SummonPhase.Arrive:
                    if (PhaseTicks >= PhaseDuration)
                        SpawnKing();
                    break;
                case SummonPhase.Fight:
                    if (!NPC.AnyNPCs(KingType))
                        OnKingGone();
                    break;
                case SummonPhase.AwaitReturn:
                    AwaitReturnTick();
                    break;
                case SummonPhase.ReturnCarry:
                    if (PhaseTicks >= PhaseDuration)
                    {
                        CarryHome();
                        SetPhase(SummonPhase.ReturnArrive, ReturnArriveTicks);
                    }
                    break;
                case SummonPhase.ReturnArrive:
                    if (PhaseTicks >= PhaseDuration)
                        GoIdle();
                    break;
            }
        }

        public override void PostUpdateEverything()
        {
            if (Main.netMode != NetmodeID.MultiplayerClient || CurrentPhase == SummonPhase.Idle)
                return;
            PhaseTicks++;
            if (PhaseTicks > ClientFailsafeTicks && CurrentPhase != SummonPhase.Fight)
                Reset();
        }

        // Вышел или умер — больше не участвует. Если несло — обратной дороги у него нет
        private static void DropMissingParticipants()
        {
            bool changed = false;
            foreach (int who in Carried.ToArray())
            {
                Player p = Main.player[who];
                if (p.active && !p.dead)
                    continue;
                Carried.Remove(who);
                Origins.Remove(who);
                ReturnSpots.Remove(who);
                changed = true;
            }
            if (changed)
                SendState();
        }

        private static void SetPhase(SummonPhase phase, int duration, bool restart = true)
        {
            CurrentPhase = phase;
            PhaseDuration = Math.Max(1, duration);
            if (restart)
                PhaseTicks = 0;
            SendState(restart);
        }

        private static void GoIdle()
        {
            Reset();
            SendState();
        }

        // Подгрузка участка у клиентов заранее: чтобы перенос не упёрся в «ещё нет карты»
        private static void PreloadArena()
        {
            if (Main.netMode != NetmodeID.Server)
                return;
            foreach (int who in Carried)
                RemoteClient.CheckSection(who, Site.FloorWorld, 3);
        }

        #endregion

        #region Перенос

        private static void CarryToArena()
        {
            int index = 0;
            foreach (int who in Carried.ToArray())
            {
                Player p = Main.player[who];
                Origins[who] = p.Bottom;

                float dx = (index + 1) / 2 * ((index & 1) == 0 ? 1f : -1f) * ArrivalSpacingPx;
                Vector2 bottom = CrabArena.PointOnFloor(Site, Site.FloorWorld.X - _side * 60f + dx, out Vector2 point)
                    ? point : Site.FloorWorld;
                MovePlayer(p, bottom);
                index++;
            }
        }

        private static void MovePlayer(Player player, Vector2 bottom)
        {
            Vector2 position = bottom - new Vector2(player.width / 2f, player.height);
            player.velocity = Vector2.Zero;
            player.fallStart = (int)(position.Y / 16f);
            player.Teleport(position, TeleportationStyleID.DebugTeleport); // стиль без ванильных эффектов: у нас своя волна
            if (Main.netMode != NetmodeID.Server)
                return;
            RemoteClient.CheckSection(player.whoAmI, position, 3);
            NetMessage.SendData(MessageID.TeleportEntity, -1, -1, null, 0, player.whoAmI, position.X, position.Y, TeleportationStyleID.DebugTeleport);
        }

        #endregion

        #region Король

        private static void SpawnKing()
        {
            if (NPC.AnyNPCs(KingType))
            {
                GoIdle();
                return;
            }

            Player target = _summoner >= 0 && Main.player[_summoner].active && !Main.player[_summoner].dead
                ? Main.player[_summoner]
                : Main.player[Carried.First()];

            _pendingPlan = new CrabSpawnPlan(true, IsShort, _side, Transfers, _groundExit, Pearl);
            Vector2 at = target.Center + new Vector2(_side * 300f, 0f);
            int index = NPC.NewNPC(NPC.GetBossSpawnSource(target.whoAmI), (int)at.X, (int)at.Y, KingType, Target: target.whoAmI);
            _pendingPlan = default;

            // Некуда разместить NPC: бой не начался, а игроков уже перенесло — ведём их обратно
            if (index >= Main.maxNPCs || !Main.npc[index].active)
            {
                if (Transfers && Origins.Count > 0)
                    BeginReturn(FledWait, "");
                else
                    GoIdle();
                return;
            }

            AnnounceAwakened(index);
            foreach (Player p in Main.ActivePlayers)
            {
                if (!Carried.Contains(p.whoAmI) && p.Distance(Main.npc[index].Center) > FarAnnounceRangePx)
                    Tell(p.whoAmI, "KingRisesFar");
            }

            if (Transfers)
                SetPhase(SummonPhase.Fight, 1);
            else
                GoIdle(); // на месте следить не за чем: возвращать никого не нужно
        }

        internal static CrabSpawnPlan TakeSpawnPlan()
        {
            CrabSpawnPlan plan = _pendingPlan;
            _pendingPlan = default;
            return plan;
        }

        private static void AnnounceAwakened(int npc)
        {
            if (Main.netMode == NetmodeID.SinglePlayer)
                Main.NewText(Language.GetTextValue("Announcement.HasAwoken", Main.npc[npc].TypeName), BossColor.R, BossColor.G, BossColor.B);
            else
                ChatHelper.BroadcastChatMessage(NetworkText.FromKey("Announcement.HasAwoken", Main.npc[npc].GetTypeNetName()), BossColor);
        }

        // Король пал: добыча падает с него сразу, на сбор — время (AwaitReturn)
        internal static void NotifyKingSlain(Vector2 where)
        {
            _kingSlain = true;
            _deathPoint = where;
        }

        private static void OnKingGone()
        {
            if (Carried.Count == 0)
            {
                GoIdle();
                return;
            }
            BeginReturn(_kingSlain ? VictoryWait : FledWait, _kingSlain ? "TideReturnSoon" : "");
        }

        #endregion

        #region Возврат

        private static void BeginReturn(int wait, string captionKey)
        {
            SetPhase(SummonPhase.AwaitReturn, wait);
            if (!string.IsNullOrEmpty(captionKey))
                TellCarried(captionKey);
        }

        private static void AwaitReturnTick()
        {
            // Ушёл с арены — значит, решил остаться: насильно не утаскиваем
            if (PhaseTicks % 20 == 0)
            {
                bool changed = false;
                foreach (int who in Carried.ToArray())
                {
                    if (Main.player[who].Distance(Site.FloorWorld) <= ReturnLeaveRangePx)
                        continue;
                    Carried.Remove(who);
                    Origins.Remove(who);
                    changed = true;
                }
                if (changed)
                    SendState();
                if (Carried.Count == 0)
                {
                    GoIdle();
                    return;
                }
            }

            if (PhaseTicks < PhaseDuration)
                return;

            if (_kingSlain && _lootExtends < LootExtendsMax && LootStillLying())
            {
                _lootExtends++;
                SetPhase(SummonPhase.AwaitReturn, LootExtendTicks);
                return;
            }
            BeginCarryHome();
        }

        private static bool LootStillLying()
        {
            float range = 700f * 700f;
            foreach (Item item in Main.ActiveItems)
            {
                if (item.Center.DistanceSQ(_deathPoint) <= range)
                    return true;
            }
            return false;
        }

        private static void BeginCarryHome()
        {
            foreach (int who in Carried.ToArray())
            {
                Player p = Main.player[who];
                if (Origins.TryGetValue(who, out Vector2 origin) && TryFindSafeReturn(origin, p, out Vector2 spot))
                {
                    ReturnSpots[who] = spot;
                    continue;
                }
                Carried.Remove(who);
                Origins.Remove(who);
                Tell(who, "TideReturnLost");
            }

            if (Carried.Count == 0)
            {
                GoIdle();
                return;
            }

            if (Main.netMode == NetmodeID.Server)
            {
                foreach (int who in Carried)
                    RemoteClient.CheckSection(who, ReturnSpots[who], 3);
            }
            SetPhase(SummonPhase.ReturnCarry, ReturnCarryTicks);
        }

        private static void CarryHome()
        {
            foreach (int who in Carried.ToArray())
            {
                if (ReturnSpots.TryGetValue(who, out Vector2 spot))
                {
                    MovePlayer(Main.player[who], spot);
                    Main.player[who].breath = Main.player[who].breathMax; // прилив вернул, а не утопил
                    if (Main.netMode == NetmodeID.Server)
                        NetMessage.SendData(MessageID.PlayerControls, -1, -1, null, who);
                }
            }
        }

        // Туда, откуда взяли, — только если там всё ещё можно стоять. Стенка, лава или новый босс
        // рядом — лучше остаться на берегу, чем телепортировать игрока в ловушку
        private static bool TryFindSafeReturn(Vector2 origin, Player player, out Vector2 spot)
        {
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.boss && npc.Distance(origin) < ReturnBossClearPx)
                {
                    spot = default;
                    return false;
                }
            }

            // Сначала чуть выше той же точки (ноги могли утопать в полу на пару px), потом в стороны
            for (int column = 0; column <= ReturnSearchColumns; column++)
            {
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    if (column == 0 && sign > 0)
                        continue;
                    for (float lift = 0f; lift <= ReturnSearchRows * 16f; lift += 4f)
                    {
                        spot = origin + new Vector2(sign * column * 16f, -lift);
                        Vector2 topLeft = spot - new Vector2(player.width / 2f, player.height);
                        if (!Collision.SolidCollision(topLeft, player.width, player.height)
                            && !Collision.LavaCollision(topLeft, player.width, player.height))
                            return true;
                    }
                }
            }
            spot = default;
            return false;
        }

        #endregion

        #region Сеть

        private static void SendState(bool restart = false)
        {
            if (Main.netMode != NetmodeID.Server)
                return;

            ModPacket packet = ModContent.GetInstance<SoA>().GetPacket();
            packet.Write((byte)SoAPacketType.CrabSummonState);
            packet.Write((byte)CurrentPhase);
            packet.Write(PhaseDuration);
            packet.Write(restart);
            packet.Write(IsShort);
            packet.Write(Transfers);
            packet.Write(Altar.X);
            packet.Write(Altar.Y);
            packet.Write(Site.FloorX);
            packet.Write(Site.FloorY);
            packet.Write(Pearl.X);
            packet.Write(Pearl.Y);
            packet.Write((sbyte)Grabbed);
            packet.Write((byte)Carried.Count);
            foreach (int who in Carried)
                packet.Write((byte)who);
            packet.Send();
        }

        internal static void ReceiveState(BinaryReader reader)
        {
            if (Main.netMode != NetmodeID.MultiplayerClient)
                return;

            var phase = (SummonPhase)reader.ReadByte();
            int duration = reader.ReadInt32();
            bool restart = reader.ReadBoolean();
            if (phase != CurrentPhase || restart)
                PhaseTicks = 0;
            CurrentPhase = phase;
            PhaseDuration = Math.Max(1, duration);
            IsShort = reader.ReadBoolean();
            Transfers = reader.ReadBoolean();
            Altar = new Point16(reader.ReadInt16(), reader.ReadInt16());
            Site = new ArenaReport(ArenaFlaw.None, reader.ReadInt32(), reader.ReadInt32(), 0, 0);
            Pearl = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            Grabbed = reader.ReadSByte();
            Carried.Clear();
            int count = reader.ReadByte();
            for (int i = 0; i < count; i++)
                Carried.Add(reader.ReadByte());
        }

        // Строка одному игроку, где бы ни шла игра
        private static void Tell(int who, string key)
        {
            string fullKey = "Mods.SoA.Misc." + key;
            if (Main.netMode == NetmodeID.Server)
                ChatHelper.SendChatMessageToClient(NetworkText.FromKey(fullKey), AwakenColor, who);
            else if (who == Main.myPlayer)
                Main.NewText(Language.GetTextValue(fullKey), AwakenColor);
        }

        private static void TellCarried(string key)
        {
            foreach (int who in Carried)
                Tell(who, key);
        }

        #endregion
    }
}
