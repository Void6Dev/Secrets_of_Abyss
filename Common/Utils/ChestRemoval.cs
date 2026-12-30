using Terraria;
using Terraria.ID;

namespace SoADev.Common.Utils
{
    // Убрать сундук из мира вместе со всем, что в нём лежит. Просто обнулить Main.chest[i] нельзя:
    // у игрока, который в него смотрит, ChestUI заведёт на этом месте сундук с null вместо вещей,
    // и Player.Update будет падать каждый тик — игра выглядит зависшей. Поэтому сперва закрываем.
    public static class ChestRemoval
    {
        public static void Remove(int index)
        {
            foreach (Player player in Main.ActivePlayers)
            {
                if (player.chest != index)
                    continue;
                player.chest = -1;
                if (Main.netMode == NetmodeID.Server)
                    NetMessage.SendData(MessageID.SyncPlayerChestIndex, -1, -1, null, player.whoAmI, -1f);
                else if (player.whoAmI == Main.myPlayer)
                    Recipe.FindRecipes();   // вещи сундука больше не годятся для крафта
            }
            Chest chest = Main.chest[index];
            Main.chest[index] = null;
            // Клиент помнит сундук сам: без этого на его месте не поставить новый
            if (Main.netMode == NetmodeID.Server && chest != null)
                NetMessage.SendData(MessageID.ChestUpdates, -1, -1, null, 1, chest.x, chest.y, 0f, index);
        }
    }
}
