using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;
using SoADev.Content.NPCs.Bosses;

namespace SoADev.Common.Systems
{
    // Большое лавовое озеро с островами (LavaLairPass) и появление лавового червя. У этого озера он
    // встречается часто, в прочих больших озёрах Преисподней — редко; всегда один.
    // Всё решает сервер; клиентам место озера нужно ради задника (LavaLairBackdrop)
    public class LavaLairSystem : ModSystem
    {
        // Озеро с берегами, в блоках. Пусто — мир создан раньше, чем озеро появилось
        public static Rectangle Lair { get; internal set; }

        // Середина зеркала лавы, px мира
        internal static Vector2 LakeMiddle => new(Lair.Center.X * 16f, LavaLairPass.Basin(Lair).Top * 16f);

        private const int CheckTicks = 60;
        private const int LairOdds = 130;               // раз в секунду: в среднем за две минуты
        private const int WildOdds = 1300;              // и за двадцать
        private const int RestTicks = 150 * 60;         // после убитого — передышка
        private const int WildLakeWidth = 45;
        private const int NearTiles = 25;

        private static int _rest;

        public override void ClearWorld()
        {
            Lair = Rectangle.Empty;
            _rest = 0;
        }

        internal static void WormKilled() => _rest = RestTicks;

        public override void PostUpdateWorld()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return;
            if (_rest > 0)
            {
                _rest--;
                return;
            }
            if (Main.GameUpdateCount % CheckTicks != 0 || NPC.AnyNPCs(ModContent.NPCType<LavaWorm>()) || AnyBoss())
                return;
            foreach (Player player in Main.ActivePlayers)
            {
                if (player.dead || player.position.Y / 16f < Main.UnderworldLayer)
                    continue;
                bool home = AtLair(player);
                if (Main.rand.NextBool(home ? LairOdds : WildOdds) && TryRise(player, home))
                    return;
            }
        }

        internal static bool AtLair(Player player)
        {
            Rectangle near = Lair;
            near.Inflate(NearTiles, NearTiles);
            return Lair != Rectangle.Empty && near.Contains(player.Center.ToTileCoordinates());
        }

        // Заводит червя у игрока, если рядом есть подходящая лава. anyWidth — не смотреть, велико ли озеро
        internal static bool TryRise(Player player, bool anyWidth)
        {
            foreach (int side in (int[])[-1, 1])
            {
                if (!LavaPools.TryFindSpot(player.Center, side, 9, 20, out Vector2 surface)
                    || !anyWidth && LavaPools.WidthAt(surface, WildLakeWidth) < WildLakeWidth)
                    continue;
                return LavaWorm.SpawnFor(new EntitySource_WorldEvent(), player, surface) != null;
            }
            return false;
        }

        private static bool AnyBoss()
        {
            foreach (NPC npc in Main.ActiveNPCs)
                if (npc.boss)
                    return true;
            return false;
        }

        public override void SaveWorldData(TagCompound tag)
        {
            if (Lair != Rectangle.Empty)
                tag["lair"] = new List<int> { Lair.X, Lair.Y, Lair.Width, Lair.Height };
        }

        public override void LoadWorldData(TagCompound tag)
        {
            IList<int> lair = tag.GetList<int>("lair");
            if (lair.Count == 4)
                Lair = new Rectangle(lair[0], lair[1], lair[2], lair[3]);
        }

        public override void NetSend(BinaryWriter writer)
        {
            writer.Write(Lair.X);
            writer.Write(Lair.Y);
            writer.Write(Lair.Width);
            writer.Write(Lair.Height);
        }

        public override void NetReceive(BinaryReader reader)
            => Lair = new Rectangle(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
    }
}
