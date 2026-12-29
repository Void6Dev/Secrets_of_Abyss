using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Placeables
{
    // Реликвия босса: только в Master, 100%, падает с самого босса, как ванильные (MasterModeCommonDrop).
    // Item.master даёт подпись «Мастер» в подсказке. Иконка — статуя на ванильном пьедестале.
    // Сама статуя — Tiles/Trophies/BossRelicTile.cs
    public abstract class BossRelic : ModItem
    {
        protected abstract int RelicTile { get; }

        public override void SetStaticDefaults() => Item.ResearchUnlockCount = 1;

        public override void SetDefaults()
        {
            // Те же числа, что у ванильных реликвий (Item.SetDefaults, 4924-4950)
            Item.DefaultToPlaceableTile(RelicTile);
            Item.width = 30;
            Item.height = 40;
            Item.maxStack = Item.CommonMaxStack;
            Item.rare = ItemRarityID.Master;
            Item.master = true;
            Item.value = Item.buyPrice(gold: 5);
        }
    }
}
