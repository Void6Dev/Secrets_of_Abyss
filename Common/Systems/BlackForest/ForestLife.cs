using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Content.Biomes;
using SoADev.Content.NPCs.Critters;
using SoADev.Content.NPCs.Enemies;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Systems.BlackForest
{
    // Кто живёт в Чёрном лесу. Обычное появление мобов ниже порта выключено (DeepSeaSpawns), здешних расставляет эта система:
    // каждому нужно своё место. Воздухану — лоза, Горгоне — узкий проход, Обманке — открытая вода.
    // Почти всегда рядом кто-то есть, но не толпа: не больше EnemyCap на округу. Ставит за краем кадра. Пока змей охотится
    // (DeepBeastPlayer.Hunted), новых нет; в логове, под колоколами, у лагерей и у навеса раковины — никогда
    public class ForestLife : ModSystem
    {
        private const int CheckTicks = 45;
        private const int EnemyCap = 4, MothCap = 6;
        private const int EnemyChance = 3, MothChance = 6;      // 1 из N за проверку, если есть место
        private const float Neighbourhood = 2000f;              // px: округа героя, вся до дальнего угла FarX, FarY
        private const float KinGap = 520f;                      // двое хищников так близко не сидят

        // За краем кадра даже на широком экране, но не дальше, чем игра держит мобов живыми
        private const int HideX = 64, HideY = 40, FarX = 104, FarY = 62;
        private const int Tries = 60;

        private const int LairFade = 26, CampGap = 16, ShelterGap = 30;
        private const float GreatShare = 0.35f;                 // в Большой воде ни лоз, ни проходов — и Обманка там на виду

        private const int StemRoom = 7;                         // сегментов лозы над и под серединой Воздухана
        private const int PassageMin = 4, PassageMax = 11;      // тайлов от стены до стены у Горгоны
        private const int OpenX = 5, OpenY = 4;                 // полуразмер чистой воды для Обманки

        public override void PostUpdateNPCs()
        {
            if (Main.netMode == NetmodeID.MultiplayerClient || Main.GameUpdateCount % CheckTicks != 0 || !NobodysShoreWorldData.HasBounds)
                return;
            foreach (Player player in Main.ActivePlayers)
            {
                if (!player.dead && !player.ghost && Inhabited(player.Center) && !player.GetModPlayer<DeepBeastPlayer>().Hunted
                    && !Main.CurrentFrameFlags.AnyActiveBossNPC)
                    Populate(player);
            }
        }

        // Точка в лесу, где живности место
        public static bool Inhabited(Vector2 at)
        {
            Point tile = at.ToTileCoordinates();
            if (!NobodysShoreWorldData.BelowPort(tile.X, tile.Y) || NobodysShoreWorldData.DepthLevelAt(tile.X, tile.Y) is <= 1f or >= 2f)
                return false;
            if (BlackForestSystem.InLair(at, LairFade * 16f) || BlackForestSystem.InBell(tile.X, tile.Y))
                return false;
            foreach (Point camp in BlackForestSystem.Camps)
            {
                if (Math.Abs(camp.X - tile.X) < CampGap && Math.Abs(camp.Y - tile.Y) < CampGap)
                    return false;
            }
            Rectangle shelter = BlackForestSystem.Shelter;
            if (shelter.IsEmpty)
                return true;
            shelter.Inflate(ShelterGap, ShelterGap);
            return !shelter.Contains(tile);
        }

        private static void Populate(Player player)
        {
            int enemies = 0, moths = 0;
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (Vector2.Distance(npc.Center, player.Center) > Neighbourhood)
                    continue;
                if (npc.ModNPC is ForestDweller)
                    enemies++;
                else if (npc.ModNPC is Mothfish)
                    moths++;
            }
            if (enemies < EnemyCap && Main.rand.NextBool(EnemyChance))
                PlaceEnemy(player);
            if (moths < MothCap && Main.rand.NextBool(MothChance))
                PlaceFlock(player);
        }

        private static void PlaceEnemy(Player player)
        {
            int kind = Main.rand.Next(3);
            for (int i = 0; i < Tries; i++)
            {
                if (!PickSpot(player, out Point spot))
                    continue;
                Vector2 at = spot.ToWorldCoordinates();
                int type;
                switch (kind)
                {
                    case 0 when IsStem(spot):
                        type = ModContent.NPCType<AirHog>();
                        break;
                    case 1 when TryPassage(spot, out at):
                        type = ModContent.NPCType<GorgonStar>();
                        break;
                    case 2 when IsOpen(spot, OpenX, OpenY) && BlackForestSystem.GreatWaterShare(spot.X, spot.Y) < GreatShare:
                        type = ModContent.NPCType<Fibber>();
                        break;
                    default:
                        continue;
                }
                if (Crowded(at))
                    continue;
                Spawn(type, at);
                return;
            }
        }

        private static void PlaceFlock(Player player)
        {
            for (int i = 0; i < Tries; i++)
            {
                if (!PickSpot(player, out Point spot) || !IsOpen(spot, 2, 2))
                    continue;
                int count = Main.rand.Next(2, 5);
                for (int k = 0; k < count; k++)
                    Spawn(ModContent.NPCType<Mothfish>(), spot.ToWorldCoordinates() + Main.rand.NextVector2Circular(30f, 24f));
                return;
            }
        }

        private static void Spawn(int type, Vector2 at)
        {
            // NewNPC ставит по низу середины
            int index = NPC.NewNPC(NPC.GetSource_NaturalSpawn(), (int)at.X, (int)at.Y, type);
            if (index >= Main.maxNPCs)
                return;
            NPC npc = Main.npc[index];
            npc.Center = at;
            npc.direction = Main.rand.NextBool() ? 1 : -1;
            npc.netUpdate = true;
        }

        private static bool PickSpot(Player player, out Point spot)
        {
            Point center = player.Center.ToTileCoordinates();
            spot = new Point(center.X + Main.rand.Next(-FarX, FarX + 1), center.Y + Main.rand.Next(-FarY, FarY + 1));
            if (!WorldGen.InWorld(spot.X, spot.Y, 20) || !IsWater(spot.X, spot.Y) || !Inhabited(spot.ToWorldCoordinates()))
                return false;
            foreach (Player other in Main.ActivePlayers)
            {
                Point eye = other.Center.ToTileCoordinates();
                if (Math.Abs(eye.X - spot.X) < HideX && Math.Abs(eye.Y - spot.Y) < HideY)
                    return false;
            }
            return true;
        }

        private static bool Crowded(Vector2 at)
        {
            foreach (NPC npc in Main.ActiveNPCs)
            {
                if (npc.ModNPC is ForestDweller && Vector2.Distance(npc.Center, at) < KinGap)
                    return true;
            }
            return false;
        }

        #region Места

        private static bool IsWater(int x, int y)
        {
            Tile tile = Main.tile[x, y];
            return tile.LiquidAmount > 200 && tile.LiquidType == LiquidID.Water && !WorldGen.SolidTile(x, y);
        }

        private static bool IsOpen(Point at, int halfX, int halfY)
        {
            for (int x = at.X - halfX; x <= at.X + halfX; x++)
                for (int y = at.Y - halfY; y <= at.Y + halfY; y++)
                    if (!WorldGen.InWorld(x, y, 5) || !IsWater(x, y))
                        return false;
            return true;
        }

        // Середина высокой лозы
        private static bool IsStem(Point at)
        {
            int type = ModContent.TileType<Tidekelp_tile>();
            for (int k = -StemRoom; k <= StemRoom; k++)
            {
                if (!WorldGen.InWorld(at.X, at.Y + k, 5))
                    return false;
                Tile tile = Main.tile[at.X, at.Y + k];
                if (!tile.HasTile || tile.TileType != type || Tidekelp_tile.SpeciesAt(tile) != Tidekelp_tile.SpeciesSpruce || !IsWater(at.X, at.Y + k))
                    return false;
            }
            return true;
        }

        // Лоза в кольце вокруг точки. Мир для этого обходит случайными пробами
        public static bool TryFindStem(Vector2 near, float min, float max, out Vector2 stem, Func<Vector2, bool> suits = null)
        {
            for (int i = 0; i < Tries * 4; i++)
            {
                Vector2 at = near + Main.rand.NextVector2CircularEdge(1f, 1f) * Main.rand.NextFloat(min, max);
                Point tile = at.ToTileCoordinates();
                if (!WorldGen.InWorld(tile.X, tile.Y, 20) || !IsStem(tile) || !Inhabited(at))
                    continue;
                stem = tile.ToWorldCoordinates();
                if (suits == null || suits(stem))
                    return true;
            }
            stem = default;
            return false;
        }

        // Узкое место: стены близко с двух противоположных сторон, а поперёк них — ход дальше. Горгона садится посередине
        private static bool TryPassage(Point at, out Vector2 middle)
        {
            middle = at.ToWorldCoordinates();
            int left = Run(at, -1, 0), right = Run(at, 1, 0), up = Run(at, 0, -1), down = Run(at, 0, 1);
            bool upright = left + right is >= PassageMin and <= PassageMax && up + down > PassageMax * 2;
            bool flat = up + down is >= PassageMin and <= PassageMax && left + right > PassageMax * 2;
            if (!upright && !flat)
                return false;
            var shift = upright ? new Vector2(right - left, 0f) : new Vector2(0f, down - up);
            middle += shift * 8f;
            return IsOpen(middle.ToTileCoordinates(), 1, 1);
        }

        // Сколько тайлов чистой воды в эту сторону
        private static int Run(Point from, int stepX, int stepY)
        {
            int run = 0;
            while (run <= PassageMax * 2 && WorldGen.InWorld(from.X + stepX * (run + 1), from.Y + stepY * (run + 1), 5)
                && IsWater(from.X + stepX * (run + 1), from.Y + stepY * (run + 1)))
                run++;
            return run;
        }

        #endregion
    }
}
