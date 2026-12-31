using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Dev.RoomDoors
{
    // Край комнаты: сплошная тьма, которую ничем не пробить
    public class RoomEdge_tile : ModTile
    {
        public override void SetStaticDefaults()
        {
            Main.tileSolid[Type] = true;
            Main.tileBlockLight[Type] = true;
            TileID.Sets.DrawsWalls[Type] = false;
            TileID.Sets.CanBeClearedDuringGeneration[Type] = false;
            DustType = -1;
            HitSound = null;
            MinPick = int.MaxValue;
            AddMapEntry(Color.Black);
        }

        public override bool CanKillTile(int i, int j, ref bool blockDamaged)
        {
            blockDamaged = false;
            return false;
        }

        // Оружие и другие моды рушат блоки напрямую, не спрашивая CanKillTile
        public override void KillTile(int i, int j, ref bool fail, ref bool effectOnly, ref bool noItem) => fail = effectOnly = noItem = true;

        public override bool CanExplode(int i, int j) => false;
        public override bool CanReplace(int i, int j, int tileTypeBeingPlaced) => false;
        public override bool Slope(int i, int j) => false;
        public override bool CreateDust(int i, int j, ref int type) => false;
        public override bool KillSound(int i, int j, bool fail) => false;
    }
}
