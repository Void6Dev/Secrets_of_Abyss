using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;
using Terraria.GameContent.ObjectInteractions;
using Terraria.ID;
using Terraria.Localization;

namespace SoADev.Content.Tiles.Furniture.Sets
{
    // Сундук и комод — ванильное хранилище на 40 мест. У комода верхний ряд открывает ящики, нижний — выбор одежды
    public class ContainerTile(FurnitureSet set, FurnitureKind kind) : FurnitureTile(set, kind)
    {
        protected override void RegisterOnMap() => AddMapEntry(Set.MapColor, DefaultContainerName(0, 0), NameOnMap);

        public override LocalizedText DefaultContainerName(int frameX, int frameY) => Lang.GetItemName(Drop);

        private string NameOnMap(string name, int i, int j)
        {
            Chest chest = ChestAt(i, j);
            return string.IsNullOrEmpty(chest?.name) ? name : name + ": " + chest.name;
        }

        private Chest ChestAt(int i, int j)
        {
            Point16 corner = TopLeft(i, j);
            int index = Chest.FindChest(corner.X, corner.Y);
            return index < 0 ? null : Main.chest[index];
        }

        private bool OpensWardrobe(int j, Point16 corner) => Kind == FurnitureKind.Dresser && j > corner.Y;

        public override bool HasSmartInteract(int i, int j, SmartInteractScanSettings settings) => true;

        // Ряды комода делают разное и подсвечиваются порознь
        public override void ModifySmartInteractCoords(ref int width, ref int height, ref int frameWidth, ref int frameHeight, ref int extraY)
        {
            if (Kind != FurnitureKind.Dresser)
                return;
            width = 3;
            height = 1;
            extraY = 0;
        }

        public override void KillMultiTile(int i, int j, int frameX, int frameY) => Chest.DestroyChest(i, j);

        public override bool RightClick(int i, int j)
        {
            Player player = Main.LocalPlayer;
            Point16 corner = TopLeft(i, j);
            Main.mouseRightRelease = false;
            StopTalking(player);
            if (OpensWardrobe(j, corner))
                OpenWardrobe(player, corner);
            else
                ToggleStorage(player, corner);
            return true;
        }

        private static void StopTalking(Player player)
        {
            Main.CancelClothesWindow(quiet: true);
            player.CloseSign();
            player.SetTalkNPC(-1);
            Main.npcChatCornerItem = 0;
            Main.npcChatText = "";
            if (Main.editChest)
            {
                SoundEngine.PlaySound(SoundID.MenuTick);
                Main.editChest = false;
            }
            if (player.editedChestName)
            {
                NetMessage.SendData(MessageID.SyncPlayerChest, -1, -1, NetworkText.FromLiteral(Main.chest[player.chest].name), player.chest, 1f);
                player.editedChestName = false;
            }
        }

        private static void ToggleStorage(Player player, Point16 corner)
        {
            bool open = player.chest != -1 && player.chestX == corner.X && player.chestY == corner.Y;
            if (open)
            {
                player.chest = -1;
                Recipe.FindRecipes();
                SoundEngine.PlaySound(SoundID.MenuClose);
                return;
            }

            Main.stackSplit = 600;
            if (Main.netMode == NetmodeID.MultiplayerClient)
            {
                NetMessage.SendData(MessageID.RequestChestOpen, -1, -1, null, corner.X, corner.Y);
                return;
            }
            int index = Chest.FindChest(corner.X, corner.Y);
            if (index == -1)
                return;
            SoundEngine.PlaySound(player.chest < 0 ? SoundID.MenuOpen : SoundID.MenuTick);
            player.OpenChest(corner.X, corner.Y, index);
            Recipe.FindRecipes();
        }

        private static void OpenWardrobe(Player player, Point16 corner)
        {
            Main.playerInventory = false;
            player.chest = -1;
            Recipe.FindRecipes();
            Main.interactedDresserTopLeftX = corner.X;
            Main.interactedDresserTopLeftY = corner.Y;
            Main.OpenClothesWindow();
        }

        public override void MouseOver(int i, int j)
        {
            Player player = Main.LocalPlayer;
            if (OpensWardrobe(j, TopLeft(i, j)))
            {
                ShowCursorIcon(ItemID.FamiliarShirt);
                return;
            }
            string name = ChestAt(i, j)?.name;
            ShowCursorIcon(string.IsNullOrEmpty(name) ? Drop : -1);
            player.cursorItemIconText = name ?? "";
        }

        // Издалека видно только имя, данное сундуку
        public override void MouseOverFar(int i, int j)
        {
            Player player = Main.LocalPlayer;
            MouseOver(i, j);
            if (player.cursorItemIconText != "")
                return;
            player.cursorItemIconEnabled = false;
            player.cursorItemIconID = ItemID.None;
        }
    }
}
