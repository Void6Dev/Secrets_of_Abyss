using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.ObjectInteractions;
using Terraria.ID;
using Terraria.Localization;

namespace SoADev.Content.Tiles.Furniture.Sets
{
    // Кровать: у изголовья ложатся спать, у ног — точка возрождения
    public class BedTile(FurnitureSet set, FurnitureKind kind) : FurnitureTile(set, kind)
    {
        private const int Mirrored = 72;   // с этого кадра кровать смотрит в другую сторону
        private static readonly Color SpawnMessageColor = new(255, 240, 20);
        private static readonly Vector2 PillowOffset = new(6f, 2f);   // подушка ближе к середине и ниже ванильной

        public override bool HasSmartInteract(int i, int j, SmartInteractScanSettings settings) => true;

        // Две половины подсвечиваются отдельно
        public override void ModifySmartInteractCoords(ref int width, ref int height, ref int frameWidth, ref int frameHeight, ref int extraY)
        {
            width = 2;
            height = 2;
        }

        public override void ModifySleepingTargetInfo(int i, int j, ref TileRestingInfo info) => info.VisualOffset += PillowOffset;

        public override bool RightClick(int i, int j)
        {
            Player player = Main.LocalPlayer;
            if (Player.IsHoveringOverABottomSideOfABed(i, j))
                ToggleSpawn(player, i, j);
            else if (player.IsWithinSnappngRangeToTile(i, j, PlayerSleepingHelper.BedSleepingMaxDistance))
            {
                player.GamepadEnableGrappleCooldown();
                player.sleeping.StartSleeping(player, i, j);
            }
            return true;
        }

        private void ToggleSpawn(Player player, int i, int j)
        {
            Point16 corner = TopLeft(i, j);
            int spawnX = corner.X + (Main.tile[i, j].TileFrameX >= Mirrored ? 1 : 2);
            int spawnY = corner.Y + 2;

            player.FindSpawn();
            if (player.SpawnX == spawnX && player.SpawnY == spawnY)
            {
                player.RemoveSpawn();
                Main.NewText(Language.GetTextValue("Game.SpawnPointRemoved"), SpawnMessageColor);
            }
            else if (Player.CheckSpawn(spawnX, spawnY))
            {
                player.ChangeSpawn(spawnX, spawnY);
                Main.NewText(Language.GetTextValue("Game.SpawnPointSet"), SpawnMessageColor);
            }
        }

        public override void MouseOver(int i, int j)
        {
            if (Player.IsHoveringOverABottomSideOfABed(i, j))
                ShowCursorIcon(Drop);
            else if (Main.LocalPlayer.IsWithinSnappngRangeToTile(i, j, PlayerSleepingHelper.BedSleepingMaxDistance))
                ShowCursorIcon(ItemID.SleepingIcon);
        }
    }
}
