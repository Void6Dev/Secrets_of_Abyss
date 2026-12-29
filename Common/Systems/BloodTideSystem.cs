using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Chat;
using Terraria.DataStructures;
using Terraria.GameContent.Achievements;
using Terraria.GameContent.Events;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Common.Systems.JungleLake;
using SoADev.Common.Utils;
using SoADev.Content.Biomes;
using SoADev.Content.NPCs.Bosses;
using SoADev.Content.NPCs.Enemies;

namespace SoADev.Common.Systems
{
    // Ночь открытого глаза (Docs/Story.md, «Кровавая луна») — кровавая луна мода: луна в небе
    // оказывается глазом (BloodMoonEye), из воды встаёт своё. Обычные ванильные остаются рядом с ней.
    //   Первая в мире кровавая луна — всегда такая и приходит раньше Глаза Ктулху: пока её не было,
    //   его природный приход придержан, а на ReadyCrystals кристаллах жизни она начинается сама.
    //   Пока староста жив — такая каждая; после него — раз в RepeatChance, а со снятой печатью I
    //   снова каждая, и твари сильнее (Grown).
    //   Тягуны (DrownedHauler) выходят из любой открытой воды у игрока на поверхности — не из-за края
    //   экрана, как ванильный спавн, поэтому их ставит эта система, а не SpawnChance.
    //   Староста (DrownedElder) встаёт из озера деревни после полуночи, раз за ночь, когда игрок там.
    //   Убит — глаз закрывается, и ночь до рассвета обычная.
    // Всё решает сервер, клиентам уходит только _open
    public class BloodTideSystem : ModSystem
    {
        private const int ReadyCrystals = 4;              // Глазу Ктулху нужно 5
        private const int NewMoonPhase = 4;               // луны не видно — глазу негде открыться
        private const int RepeatChance = 3;
        private const float BloodMoonRequest = -10f;      // ванильный код Кровавой слезы в сообщении 61

        private const int CheckTicks = 60;
        private const int RiseChance = 6;                 // раз в столько проверок в среднем
        private const int CrowdedChance = 14;             // рядом город — реже
        private const int TownCrowd = 3;
        private const int HaulersPerPlayer = 2;
        private const float CrowdRange = 1500f;
        private const int SiteMin = 9;
        private const int SiteMax = 46;
        private const int SurfaceMargin = 8;              // тайлов ниже worldSurface ещё поверхность

        public const double ElderFrom = 16200.0;          // полночь
        private const double ElderUntil = 28800.0;        // за час до рассвета уже не встаёт
        private const int ElderLakeMargin = 12;
        private const int ElderSiteMin = 8;
        private const int ElderSiteMax = 50;

        private static int _tick;
        private static bool _open;        // эта ночь — с глазом
        private static bool _cameOnce;
        private static bool _wasBlood;
        private static bool _elderCame;

        public static bool Active => _open && Main.bloodMoon && !Main.dayTime;

        // После печати I староста и тягуны крепче: ночь возвращается к уже окрепшему игроку
        public static bool Grown => TideSealSystem.IsOpened(1);

        public override void Load() => On_Main.UpdateTime_StartNight += StartNight;

        public override void ClearWorld()
        {
            _tick = 0;
            _open = _cameOnce = _wasBlood = _elderCame = false;
        }

        public override void SaveWorldData(TagCompound tag)
        {
            if (_cameOnce)
                tag["bloodTideCame"] = true;
            if (Active)
                tag["bloodTideOpen"] = true;
            if (_wasBlood)
                tag["bloodTideDecided"] = true;
            if (_elderCame)
                tag["bloodTideElderCame"] = true;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            _cameOnce = tag.ContainsKey("bloodTideCame");
            _open = tag.ContainsKey("bloodTideOpen");
            _wasBlood = tag.ContainsKey("bloodTideDecided");
            _elderCame = tag.ContainsKey("bloodTideElderCame");
        }

        public override void NetSend(BinaryWriter writer) => writer.Write(_open);
        public override void NetReceive(BinaryReader reader) => _open = reader.ReadBoolean();

        // ---------- какая ночь будет ----------

        private static void StartNight(On_Main.orig_UpdateTime_StartNight orig, ref bool stopEvents)
        {
            bool due = Main.netMode != NetmodeID.MultiplayerClient && !stopEvents && !_cameOnce && !NPC.downedBoss1
                && !Main.IsFastForwardingTime() && AnyoneReady();
            if (!due)
            {
                orig(ref stopEvents);
                return;
            }

            // Ванильный жребий ночи (Глаз, кровавая луна) пропускаем: вместо него — наша ночь
            bool held = true;
            orig(ref held);
            if (Main.moonPhase == NewMoonPhase || LanternNight.LanternsUp)
                return;
            Main.bloodMoon = true;
            Main.sundialCooldown = 0;
            Main.moondialCooldown = 0;
            var color = new Color(50, 255, 130);
            if (Main.netMode == NetmodeID.SinglePlayer)
                Main.NewText(Lang.misc[8].Value, color);
            else
                ChatHelper.BroadcastChatMessage(Lang.misc[8].ToNetworkText(), color);
            SetOpen(true);
        }

        private static bool AnyoneReady()
        {
            foreach (Player player in Main.ActivePlayers)
            {
                if (player.ConsumedLifeCrystals >= ReadyCrystals)
                    return true;
            }
            return false;
        }

        private static void SetOpen(bool open)
        {
            _open = open;
            _wasBlood = Main.bloodMoon;
            _cameOnce |= open;
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.WorldData);
        }

        // Староста пал — глаз закрывается
        public static void CloseEye()
        {
            if (Main.netMode != NetmodeID.MultiplayerClient && _open)
                SetOpen(false);
        }

        public override void PostUpdateWorld()
        {
            if (Main.dayTime || !Main.bloodMoon)
            {
                _wasBlood = false;
                if (Main.dayTime)
                    _elderCame = false;
                if (_open)
                    SetOpen(false);
                return;
            }
            // Любая кровавая луна, откуда бы ни взялась: жребий, Кровавая слеза
            if (!_wasBlood)
                Decide();
            if (!Active || ++_tick % CheckTicks != 0)
                return;

            bool elderHere = NPC.AnyNPCs(ModContent.NPCType<DrownedElder>());
            foreach (Player player in Main.ActivePlayers)
            {
                if (player.dead || player.Center.Y / 16f > Main.worldSurface + SurfaceMargin)
                    continue;
                if (!elderHere && TryRaiseElder(player))
                    return;
                if (!elderHere)
                    TryRaiseHauler(player);
            }
        }

        private static void Decide()
            => SetOpen(!_cameOnce || !DownedBossSystem.downedDrownedElder || Grown || Main.rand.NextBool(RepeatChance));

        // Эта кровавая луна наша, и чужой мод не должен её отменять (FargoCompat). Зовётся раньше нашего
        // PostUpdateWorld, поэтому новую луну решает на месте — но только для окрепших игроков: слабых
        // Eternity Mode от кровавой луны бережёт. Со смертью старосты глаз закрыт, а ночь идёт до рассвета
        internal static bool ClaimsNight()
        {
            if (Main.dayTime || !Main.bloodMoon)
                return false;
            if (!_wasBlood && AnyoneReady())
                Decide();
            return _open || _elderCame;
        }

        // ---------- кто встаёт ----------

        private static void TryRaiseHauler(Player player)
        {
            if (!Main.rand.NextBool(player.townNPCs >= TownCrowd ? CrowdedChance : RiseChance))
                return;
            int near = 0;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.ModNPC is DrownedHauler && npc.Distance(player.Center) < CrowdRange)
                    near++;
            }
            if (near >= HaulersPerPlayer || !WaterShore.TryFindSite(player.Center, SiteMin, SiteMax, 2, 3, out WaterShore.Site site)
                || Sung(site.Land) || Sung(site.Water) || NobodysShoreWorldData.BelowPort(site.Water))
                return;
            DrownedHauler.RiseFrom(new EntitySource_SpawnNPC(), site);
        }

        // Внутри круга колыбельной никто не появляется
        private static bool Sung(Vector2 at)
            => KeeperLullabySystem.Active && Vector2.Distance(at, KeeperLullabySystem.Center) < KeeperLullabySystem.Radius;

        private static bool TryRaiseElder(Player player)
        {
            if (_elderCame || Main.time < ElderFrom || Main.time > ElderUntil)
                return false;
            Point at = player.Center.ToTileCoordinates();
            return JungleLakeWorldData.IsNear(at.X, at.Y, ElderLakeMargin) && RaiseElder(player);
        }

        private static bool RaiseElder(Player player)
        {
            if (!DrownedElder.TryFindSite(player.Center, ElderSiteMin, ElderSiteMax, out WaterShore.Site site))
                return false;
            _elderCame = DrownedElder.RiseFrom(new EntitySource_SpawnNPC(), site) != null;
            return _elderCame;
        }

        // Игрок ударил в кровавый колокол (BloodBell_tile). Тот же путь, что у ванильной Кровавой слезы:
        // в мультиплеере решает сервер по её же сообщению. Будет ли ночь с глазом — как обычно, PostUpdateWorld
        public static bool CallNight(Player player)
        {
            if (Main.dayTime || Main.bloodMoon)
                return false;
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                NetMessage.SendData(MessageID.SpawnBossUseLicenseStartEvent, -1, -1, null, player.whoAmI, BloodMoonRequest);
                return true;
            }
            AchievementsHelper.NotifyProgressionEvent(AchievementHelperID.Events.BloodMoonStart);
            Main.bloodMoon = true;
            if (Main.moonPhase == NewMoonPhase)
                Main.moonPhase = NewMoonPhase + 1;
            Main.NewText(Lang.misc[8].Value, new Color(50, 255, 130));
            return true;
        }

        // Для dev-команды: такая ночь прямо сейчас
        public static void ForceNight(double time = ElderFrom - 3600.0)
        {
            Main.dayTime = false;
            Main.time = time;
            Main.bloodMoon = true;
            if (Main.moonPhase == NewMoonPhase)
                Main.moonPhase = 0;
            _elderCame = false;
            SetOpen(true);
        }

        public static bool ForceElder(Player player) => RaiseElder(player);
    }
}
