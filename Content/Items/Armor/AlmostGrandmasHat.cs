using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Armor
{
    // Шляпа как у смотрительницы, из её лавки. Только косметика, часы на ней стоят всегда.
    // Надетая шляпа ниже иконки, иначе закрыла бы глаза.
    // Лист головы: python3 Docs/tools/head_sheet.py <AlmostGrandmasHat_Worn.png> <..._Head.png> 4 0
    [AutoloadEquip(EquipType.Head)]
    public class AlmostGrandmasHat : ModItem
    {
        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 1;
            if (Main.netMode == NetmodeID.Server)
                return;
            int slot = EquipLoader.GetEquipSlot(Mod, Name, EquipType.Head);
            ArmorIDs.Head.Sets.DrawHatHair[slot] = true;
            ArmorIDs.Head.Sets.IsTallHat[slot] = true;   // в кадрах ходьбы кончик выходит за верх кадра
        }

        public override void SetDefaults()
        {
            Item.width = 36;
            Item.height = 32;
            Item.rare = ItemRarityID.Blue;
            Item.value = Item.buyPrice(gold: 10);
            Item.vanity = true;
        }
    }
}
