using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Graphics.Atmosphere;
using SoADev.Common.Systems.BlackForest;
using SoADev.Common.UI;
using SoADev.Content.Biomes;
using SoADev.Content.Tiles.Nature;

namespace SoADev.Common.Commands
{
    // /soaforest — места Чёрного леса: список; lair — к зеву логова; bell N, camp N — к колоколу и лагерю;
    // air N — к пузырнице; shelter — ко входу под навес раковины-молчуньи (дальше к ней самой, и начнётся осада); hunt — змей выходит искать сейчас же;
    // giant far|near|above|step|gulp — сцена с великаном на заднике.
    // Только одиночная игра. dark — ползунок темноты леса, он работает везде
    public class BlackForestCommand : ModCommand
    {
        public override CommandType Type => CommandType.Chat;
        public override string Command => "soaforest";
        public override string Usage => "/soaforest [lair | bell <N> | camp <N> | air <N> | shelter | hunt | giant <far | near | above | step | gulp> | dark]";
        public override string Description => "Black Forest places: list, teleport, start the hunt or a giant (single player); dark = darkness slider";

        public override void Action(CommandCaller caller, string input, string[] args)
        {
            if (args.Length > 0 && args[0] == "dark")
            {
                ForestGloomSlider.Toggle();
                return;
            }
            if (Main.netMode != NetmodeID.SinglePlayer)
            {
                caller.Reply("Single player only.");
                return;
            }
            if (!BlackForestSystem.HasLair)
            {
                caller.Reply("No lair: this world was generated before it.");
                return;
            }

            int number = args.Length > 1 && int.TryParse(args[1], out int parsed) ? parsed : 1;
            switch (args.Length > 0 ? args[0] : "list")
            {
                case "list":
                    caller.Reply($"Lair: x {BlackForestSystem.LairLeft}..{BlackForestSystem.LairRight}, mouth at {(int)(BlackForestSystem.MouthX / 16f)}");
                    caller.Reply($"Bells with air: {BlackForestSystem.Bells.Count}, camps: {BlackForestSystem.Camps.Count}, bubble shells: {FindBubbleShells().Count}");
                    break;
                case "lair":
                    BlackForestSystem.LairSpan(BlackForestSystem.MouthX, out float roof, out float floor);
                    Go(caller.Player, new Vector2(BlackForestSystem.MouthX, (roof + floor) * 0.5f));
                    break;
                case "bell" when number >= 1 && number <= BlackForestSystem.Bells.Count:
                    Go(caller.Player, BlackForestSystem.Bells[number - 1].Bottom() * 16f + new Vector2(0f, 64f));
                    break;
                case "camp" when number >= 1 && number <= BlackForestSystem.Camps.Count:
                    Go(caller.Player, BlackForestSystem.Camps[number - 1].ToVector2() * 16f - new Vector2(0f, 128f));
                    break;
                case "air":
                    List<Point> shells = FindBubbleShells();
                    if (number >= 1 && number <= shells.Count)
                        Go(caller.Player, shells[number - 1].ToWorldCoordinates(16f, -80f));
                    break;
                case "shelter" when BlackForestSystem.Shelter.IsEmpty:
                    caller.Reply("No shelter: this world was generated before it, the silent shell wants quiet here.");
                    break;
                case "shelter":
                    Rectangle shelter = BlackForestSystem.Shelter;
                    Go(caller.Player, new Vector2(shelter.Center.X + BlackForestSystem.MouthSide * (shelter.Width / 2f + 4f), shelter.Bottom - 4f) * 16f);
                    break;
                case "hunt":
                    caller.Reply(DeepBeast.TryProwl(caller.Player) ? "It has left the lair." : "Not here: open water of the forest, away from the lair, no boss, it is not on its way home.");
                    break;
                case "giant" when args.Length > 1 && Enum.TryParse(args[1], true, out ForestGiants.Scene scene):
                    caller.Reply(ForestGiants.Start(scene, caller.Player) ? "Look around." : "Not here: open water of the forest, away from the lair, no boss, one giant at a time.");
                    break;
                default:
                    caller.Reply(Usage);
                    break;
            }
        }

        private static List<Point> FindBubbleShells()
        {
            var found = new List<Point>();
            int type = ModContent.TileType<BubbleShell_tile>();
            for (int x = 10; x < Main.maxTilesX - 10; x++)
            {
                for (int y = NobodysShoreWorldData.ZoneBottomY[0]; y <= NobodysShoreWorldData.ZoneBottomY[1]; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile.HasTile && tile.TileType == type && tile.TileFrameX == 0 && tile.TileFrameY == 0)
                        found.Add(new Point(x, y));
                }
            }
            return found;
        }

        private static void Go(Player player, Vector2 center)
            => player.Teleport(center - player.Size * 0.5f, TeleportationStyleID.RodOfDiscord);
    }
}
