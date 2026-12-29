using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Systems.Tide;
using SoADev.Content.Biomes;
using SoADev.Content.NPCs.Critters;

namespace SoADev.Common.Commands
{
    // /soalife <crab [дом 0-3]|heron|wash|eels> — живность биомов сейчас, не дожидаясь спавна и рассвета.
    // Находки ложатся вне кадра, как и по утрам: пройдись по пляжу. Угри — не NPC, а косметика
    // дна (GardenEels), их не заспавнить: eels переносит к ближайшей полянке
    public class LifeCommand : ModCommand
    {
        public override CommandType Type => CommandType.World;
        public override string Command => "soalife";
        public override string Usage => "/soalife crab [0-3]|heron|wash|eels";
        public override string Description => "Spawn biome critters, wash finds ashore, or go to the nearest garden eels";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            Player player = caller.Player;
            switch (args.Length > 0 ? args[0].ToLowerInvariant() : "")
            {
                case "crab":
                {
                    int crab = NPC.NewNPC(null, (int)player.Center.X + player.direction * 160, (int)player.Center.Y, ModContent.NPCType<HermitCrab>());
                    if (args.Length > 1 && int.TryParse(args[1], out int shell) && crab < Main.maxNPCs)
                    {
                        Main.npc[crab].ai[2] = shell;           // 0 луна, 1 волчок, 2 колючая, 3 бутылка
                        Main.npc[crab].netUpdate = true;
                    }
                    caller.Reply("Hermit crab spawned.");
                    break;
                }
                case "heron":
                    for (int d = 24; d < 70; d++)
                        foreach (int x in new[] { (int)(player.Center.X / 16f) + d, (int)(player.Center.X / 16f) - d })
                            if (Heron.Perch(x, out int groundY))
                            {
                                NPC.NewNPC(null, x * 16 + 8, groundY * 16, ModContent.NPCType<Heron>());
                                caller.Reply($"Heron stands {d} tiles away.");
                                return;
                            }
                    caller.Reply("No shallow water of the village lake within 24-70 tiles.");
                    break;
                case "wash":
                    caller.Reply($"Washed ashore: {TideFlotsam.Wash(6)}.");
                    break;
                case "eels":
                    caller.Reply(GoToEels(player));
                    break;
                default:
                    caller.Reply(Usage);
                    break;
            }
        }

        // Ближайший к игроку угорь на дне зоны I; игрока ставим на 6 тайлов выше, чтобы не спугнуть
        private static string GoToEels(Player player)
        {
            if (!NobodysShoreWorldData.HasBounds)
                return "No Nobody's Shore in this world (or a world from before the rename).";
            int dir = NobodysShoreWorldData.InlandDir, edge = NobodysShoreWorldData.EdgeX;
            int bottom = NobodysShoreWorldData.ZoneBottomY[0];
            Point me = player.Center.ToTileCoordinates(), best = Point.Zero;
            float bestDist = float.MaxValue;
            for (int i = 0; i <= NobodysShoreWorldData.ZoneWidth[0]; i++)
            {
                int x = edge + i * dir;
                if (x < 12 || x >= Main.maxTilesX - 12 || !GardenEels.ColumnHasEel(x))
                    continue;
                for (int y = NobodysShoreWorldData.WaterTopY; y <= bottom && y < Main.maxTilesY - 12; y++)
                {
                    float dist = Vector2.DistanceSquared(new Vector2(x, y), me.ToVector2());
                    if (dist < bestDist && GardenEels.GoodFloor(x, y))
                    {
                        best = new Point(x, y);
                        bestDist = dist;
                    }
                }
            }
            if (bestDist == float.MaxValue)
                return "No garden eels on the floor of zone I: no flat clean tidesand under clear water.";
            player.Teleport(new Vector2(best.X * 16 - player.width / 2 + 8, (best.Y - 6) * 16 - player.height), 0);
            return $"Garden eels at {best.X}, {best.Y}: below you. Keep still, they hide from movement.";
        }
    }
}
