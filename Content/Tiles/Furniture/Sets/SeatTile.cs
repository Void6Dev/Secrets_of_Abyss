using Microsoft.Xna.Framework;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent;
using Terraria.GameContent.ObjectInteractions;
using Terraria.ID;

namespace SoADev.Content.Tiles.Furniture.Sets
{
    // Стул, унитаз и диван. На диване сидят лицом туда, куда смотрел игрок, и у края придвигаются к середине, мимо подлокотника
    public class SeatTile(FurnitureSet set, FurnitureKind kind) : FurnitureTile(set, kind)
    {
        private const float ArmrestShift = 4f;

        // Насколько сиденье ниже ванильного, в шагах по 2 px
        private float SeatDrop => Kind switch
        {
            FurnitureKind.Chair => 1f,
            FurnitureKind.Sofa => 3f,
            _ => 0f,
        };

        public override void SetStaticDefaults()
        {
            base.SetStaticDefaults();
            if (Kind == FurnitureKind.Toilet)
                AdjTiles = [TileID.Toilets, TileID.Chairs];
        }

        private static bool InReach(Player player, int i, int j)
            => player.IsWithinSnappngRangeToTile(i, j, PlayerSittingHelper.ChairSittingMaxDistance);

        public override bool HasSmartInteract(int i, int j, SmartInteractScanSettings settings) => InReach(settings.player, i, j);

        public override void ModifySittingTargetInfo(int i, int j, ref TileRestingInfo info)
        {
            Tile tile = Main.tile[i, j];
            info.AnchorTilePosition = new Point(i, TopLeft(i, j).Y + 1);
            info.VisualOffset = new Vector2(0f, SeatDrop);
            info.ExtraInfo.IsAToilet = Kind == FurnitureKind.Toilet;
            if (Kind != FurnitureKind.Sofa)
            {
                info.TargetDirection = tile.TileFrameX == 0 ? -1 : 1;
                return;
            }

            info.TargetDirection = info.RestingEntity?.direction ?? 1;
            info.DirectionOffset = 0;
            int towardsMiddle = 1 - tile.TileFrameX / Cell;
            info.VisualOffset.X = towardsMiddle * ArmrestShift * info.TargetDirection;
        }

        public override bool RightClick(int i, int j)
        {
            Player player = Main.LocalPlayer;
            if (InReach(player, i, j))
            {
                player.GamepadEnableGrappleCooldown();
                player.sitting.SitDown(player, i, j);
            }
            return true;
        }

        public override void MouseOver(int i, int j)
        {
            Player player = Main.LocalPlayer;
            if (!InReach(player, i, j))
                return;
            ShowCursorIcon(Drop);
            player.cursorItemIconReversed = Kind != FurnitureKind.Sofa && Main.tile[i, j].TileFrameX == 0;
        }
    }
}
