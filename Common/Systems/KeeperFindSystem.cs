using System.IO;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using Terraria.Utilities;
using SoADev.Common.Systems.Tide;
using SoADev.Content.Items.Materials.FishingDrops;

namespace SoADev.Common.Systems
{
    // Находка с берега: один товар в лавке смотрительницы, который море приносит за ночь. Каждый
    // рассвет он новый, а если за прошедшие сутки штормило — редкий. Выбирает сервер, товар лежит
    // в мире: у всех игроков один, перезаход его не меняет
    public class KeeperFindSystem : ModSystem
    {
        public static int Today { get; private set; }

        private static bool _stormed;
        private static bool _wasDay;
        private static bool _dayKnown;

        public static int[] Usual => new int[]
        {
            ItemID.Coral, ItemID.Seashell, ItemID.Starfish, ItemID.LightningWhelkShell,
            ItemID.TulipShell, ItemID.JunoniaShell, ModContent.ItemType<SunkenTackle>(),
        };

        public static int[] AfterStorm => new int[]
        {
            ItemID.Flipper, ItemID.BreathingReed, ItemID.FloatingTube, ItemID.Trident,
            ItemID.WaterWalkingBoots, ItemID.DivingHelmet, ItemID.SailfishBoots, ItemID.TsunamiInABottle,
        };

        public override void ClearWorld()
        {
            Today = 0;
            _stormed = false;
            _dayKnown = false;
        }

        public override void PostUpdateWorld()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;

            _stormed |= TideStorm.Active;
            bool dawn = _dayKnown && Main.dayTime && !_wasDay;
            _wasDay = Main.dayTime;
            _dayKnown = true;
            if (!dawn && Today > 0)
                return;

            Roll();
            if (Main.netMode == NetmodeID.Server)
                NetMessage.SendData(MessageID.WorldData);
        }

        // Вчерашнее два раза подряд не выносит
        private static void Roll()
        {
            var finds = new WeightedRandom<int>(Main.rand);
            foreach (int type in _stormed ? AfterStorm : Usual)
            {
                if (type != Today)
                    finds.Add(type);
            }
            Today = finds.Get();
            _stormed = false;
        }

        // Номера предметов модов от запуска к запуску меняются, поэтому в мире лежит имя
        public override void SaveWorldData(TagCompound tag)
        {
            if (Today > 0)
                tag["keeperFind"] = ItemID.Search.GetName(Today);
            if (_stormed)
                tag["keeperFindStormed"] = true;
        }

        public override void LoadWorldData(TagCompound tag)
        {
            Today = ItemID.Search.TryGetId(tag.GetString("keeperFind"), out int type) ? type : 0;
            _stormed = tag.ContainsKey("keeperFindStormed");
        }

        public override void NetSend(BinaryWriter writer) => writer.Write(Today);

        public override void NetReceive(BinaryReader reader) => Today = reader.ReadInt32();
    }
}
