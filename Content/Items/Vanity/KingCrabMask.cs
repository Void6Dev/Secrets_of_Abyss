using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoA.Content.Items.Vanity
{
    // Маска Короля-краба: 1/7 с босса в Classic, в Expert и Master — из мешка (как ванильные маски).
    // Пока маска видна на голове (слот брони или косметики), любой рывок игрока выглядит как рывок
    // короля клешнёй — Common/Players/KingCrabMaskPlayer.cs. Только косметика.
    // Рисуется одна картинка — иконка KingCrabMask.png (x2). Лист головы KingCrabMask_Head.png
    // (40x1120, 20 кадров по 56, в кадрах 7-9 и 14-16 на 2 px выше — покачивание при ходьбе)
    // собирается из неё: python3 Docs/tools/head_sheet.py Content/Items/Vanity/KingCrabMask.png Content/Items/Vanity/KingCrabMask_Head.png
    [AutoloadEquip(EquipType.Head)]
    public class KingCrabMask : ModItem
    {
        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 1;
            if (Main.netMode == NetmodeID.Server)
                return;
            // Маска закрывает голову целиком: лицо и волосы игрока под ней не рисуем
            int slot = EquipLoader.GetEquipSlot(Mod, Name, EquipType.Head);
            ArmorIDs.Head.Sets.DrawHead[slot] = false;
        }

        public override void SetDefaults()
        {
            Item.width = 30;
            Item.height = 30;
            Item.rare = ItemRarityID.Blue;
            Item.value = Item.sellPrice(silver: 75);
            Item.vanity = true;
        }
    }
}
