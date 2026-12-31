using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Events;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Systems;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Common.Systems.Telescope
{
    // Призыв Пустотного скитальца. Созвездие-путник всю ясную ночь идёт по небу и в полночь стоит на самом
    // верху. С начала хардмода он там останавливается, и если в это время поймать его в телескоп, он
    // замечает смотрящего и сходит с неба. Бой с ним один: добитого на небе больше нет, там разлом (WandererHole), а
    // пощажённый снова идёт своей дорогой, но уже не останавливается.
    // Поймал — решает клиент, можно ли — сервер; от него всем уходит начало сцены (TelescopeView её играет
    // у тех, кто сейчас смотрит), а через SpawnTick тиков он же ставит босса рядом с телескопом.
    public class TelescopeSummon : ModSystem
    {
        internal const double Midnight = 16200.0;
        internal const double WaitsUntil = Midnight + 1200.0;      // стоит 20 игровых минут
        private const double NetSlack = 240.0;                     // часы клиента и сервера чуть расходятся

        internal const int SpawnTick = 338;                        // тиков от начала сцены, см. TelescopeView.Scene.cs
        private const float SpawnAside = 260f, SpawnAbove = 70f;   // появляясь, он опускается и встаёт вровень с игроком

        private static int _spawnIn;
        private static Vector2 _where;
        private static bool _gone;                                 // этой ночью уже сошёл: до рассвета на небе его нет

        internal static bool Running => _spawnIn > 0;

        private static bool ClearNight => !Main.dayTime && !Main.bloodMoon && !Main.raining;

        // Его звёзды на небе: пока он жив. Погоду телескоп показывает сам. Пощадили — этой же ночью он опять там
        internal static bool InSky => !Main.dayTime && !Main.bloodMoon && !DownedBossSystem.slainVoidWanderer && (!_gone || DownedBossSystem.downedVoidWanderer);

        // Останавливается ли он сегодня в полночь
        internal static bool Waits => Main.hardMode && InSky && !DownedBossSystem.downedVoidWanderer && !Main.snowMoon && !Main.pumpkinMoon;

        internal static bool CanCall(double slack = 0.0)
            => Waits && ClearNight && !Running && !Main.IsFastForwardingTime()
                && Main.time >= Midnight - slack && Main.time < WaitsUntil + slack
                && !NPC.AnyNPCs(ModContent.NPCType<VoidWanderer>());

        public override void ClearWorld()
        {
            _spawnIn = 0;
            _gone = false;
        }

        // Вошедший позже не видел, как он сошёл
        public override void NetSend(BinaryWriter writer) => writer.Write(_gone);
        public override void NetReceive(BinaryReader reader) => _gone = reader.ReadBoolean();

        // Для dev-команды: ясная ночь хардмода без пяти секунд полночь, или одно из событий неба, или небо после боя (spared, slain)
        internal static void ForceSky(string what)
        {
            _gone = false;
            if (what is not ("spared" or "slain"))
                DownedBossSystem.downedVoidWanderer = DownedBossSystem.slainVoidWanderer = false;
            else
            {
                DownedBossSystem.downedVoidWanderer = true;
                DownedBossSystem.slainVoidWanderer = what == "slain";
            }
            Main.hardMode = true;
            Main.bloodMoon = Main.snowMoon = Main.pumpkinMoon = false;
            Main.dayTime = Main.eclipse = what == "eclipse";
            LanternNight.ManualLanterns = what == "lanterns";
            WorldGen.spawnMeteor = what == "meteor";
            Main.time = what switch { "eclipse" => 27000.0, "lanterns" => 9000.0, "meteor" => 14400.0, "comet" => 12000.0, _ => Midnight - 300.0 };
            if (what == "comet")
                SkyNights.SkipToComet();
            Main.StopRain();
            Main.cloudAlpha = 0f;
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.WorldData);
        }

        // ---------- ход ----------

        // Зовёт клиент, поймавший его в стекло
        internal static void Call()
        {
            Player player = Main.LocalPlayer;
            if (Main.netMode == NetmodeID.SinglePlayer)
            {
                Begin(player);
                return;
            }
            ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
            packet.Write((byte)SoAPacketType.WandererCall);
            packet.Send();
        }

        internal static void ReceiveCall(int whoAmI)
        {
            if (Main.netMode == NetmodeID.Server)
            {
                if (CanCall(NetSlack))
                    Begin(Main.player[whoAmI]);
                return;
            }
            _gone = true;
            TelescopeView.PlayScene();
        }

        private static void Begin(Player player)
        {
            _spawnIn = SpawnTick;
            _gone = true;
            _where = player.Center + new Vector2(player.direction * SpawnAside, -SpawnAbove);
            if (Main.netMode == NetmodeID.Server)
            {
                ModPacket packet = ModContent.GetInstance<SoADev>().GetPacket();
                packet.Write((byte)SoAPacketType.WandererCall);
                packet.Send();
            }
            else
                TelescopeView.PlayScene();
        }

        public override void PostUpdateEverything()
        {
            if (Main.dayTime)
                _gone = false;
            if (_spawnIn <= 0 || --_spawnIn > 0)
                return;
            int type = ModContent.NPCType<VoidWanderer>();
            if (!NPC.AnyNPCs(type))
                NPC.NewNPC(new EntitySource_WorldEvent("SoADev: Telescope"), (int)_where.X, (int)_where.Y, type);
        }
    }

    // Пока он сходит с неба, музыки нет
    public class TelescopeHush : ModSceneEffect
    {
        public override int Music => 0;
        public override SceneEffectPriority Priority => SceneEffectPriority.BossHigh;
        public override bool IsSceneEffectActive(Player player) => TelescopeView.SceneHush;
    }
}
