using Terraria;
using Terraria.Localization;
using Terraria.ModLoader;

namespace SoADev.Common.Systems.CloakArena
{
    // Внутри мешка нельзя ни сломать, ни поставить: арена исчезнет вместе с боем, и всё, что в ней
    // построено или добыто, пропало бы или размножилось. Обстановка — только вид: ни сундуки, ни кровати не работают
    internal static class CloakArenaLocks
    {
        internal static bool Locked(int i, int j) => CloakArenaSystem.Standing && CloakArenaSystem.Area.Contains(i, j);
    }

    public class CloakArenaTileLock : GlobalTile
    {
        public override bool CanKillTile(int i, int j, int type, ref bool blockDamaged) => !CloakArenaLocks.Locked(i, j);

        // Сюда приходят и те, кто CanKillTile не спрашивает: снаряды, режущие траву и горшки, другие моды
        public override void KillTile(int i, int j, int type, ref bool fail, ref bool effectOnly, ref bool noItem)
        {
            if (CloakArenaLocks.Locked(i, j))
                fail = true;
        }

        public override bool CanExplode(int i, int j, int type) => !CloakArenaLocks.Locked(i, j);

        public override bool Slope(int i, int j, int type) => !CloakArenaLocks.Locked(i, j);

        public override bool CanReplace(int i, int j, int type, int tileTypeBeingPlaced) => !CloakArenaLocks.Locked(i, j);

        public override bool CanPlace(int i, int j, int type) => !CloakArenaLocks.Locked(i, j);
    }

    public class CloakArenaWallLock : GlobalWall
    {
        public override void KillWall(int i, int j, int type, ref bool fail)
        {
            if (CloakArenaLocks.Locked(i, j))
                fail = true;
        }

        public override bool CanExplode(int i, int j, int type) => !CloakArenaLocks.Locked(i, j);

        public override bool CanPlace(int i, int j, int type) => !CloakArenaLocks.Locked(i, j);
    }

    // Внутри никто не заводится: в мешке только то, что скиталец унёс
    public class CloakArenaSpawns : GlobalNPC
    {
        public override void EditSpawnRate(Player player, ref int spawnRate, ref int maxSpawns)
        {
            if (CloakArenaSystem.InRect(player.Center))
                maxSpawns = 0;
        }
    }

    public class CloakArenaInteractions : ModSystem
    {
        public override void Load()
        {
            On_Player.TileInteractionsUse += NoUse;
            On_Player.DropTombstone += NoTombstone;
            On_WorldGen.TileFrame += KeepFurniture;
        }

        // Мебель, под которой сгорела опора, игра при пересчёте кадра попыталась бы убрать, замок не дал бы — и так по кругу
        // до переполнения стека. Кадры мебели записаны в постройке, пересчитывать их незачем
        private static void KeepFurniture(On_WorldGen.orig_TileFrame orig, int i, int j, bool resetFrame, bool noBreak)
        {
            if (CloakArenaLocks.Locked(i, j) && Main.tile[i, j] is { HasTile: true } tile && Main.tileFrameImportant[tile.TileType])
                return;
            orig(i, j, resetFrame, noBreak);
        }

        private static void NoUse(On_Player.orig_TileInteractionsUse orig, Player self, int myX, int myY)
        {
            if (!CloakArenaLocks.Locked(myX, myY))
                orig(self, myX, myY);
        }

        // Надгробие осталось бы в арене и исчезло вместе с ней
        private static void NoTombstone(On_Player.orig_DropTombstone orig, Player self, long coinsOwned, NetworkText deathText, int hitDirection)
        {
            if (!CloakArenaSystem.InRect(self.Center))
                orig(self, coinsOwned, deathText, hitDirection);
        }
    }
}
