using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoA.Content.Items.Placeables
{
    // Реликвия Короля-краба: только в Master, 100%, падает с самого босса, как ванильные
    // (King_crab.ModifyNPCLoot, MasterModeCommonDrop). Item.master даёт подпись «Мастер» в подсказке.
    // Иконка — статуя с короной без пьедестала.
    public class KingCrabRelic : ModItem
    {
        protected virtual int RelicTile => ModContent.TileType<Tiles.Trophies.KingCrabRelic>();

        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 1;
            // В мерцании превращается в альтернативную реликвию и обратно
            ItemID.Sets.ShimmerTransformToItem[Type] = ModContent.ItemType<KingCrabRelicAlt>();
        }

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

    // Альтернативная реликвия: только из обычной через мерцание (и обратно в обычную)
    public class KingCrabRelicAlt : KingCrabRelic
    {
        public override string Texture => "SoA/Content/Items/Placeables/KingCrabRelic_alt";

        public override void SetStaticDefaults()
        {
            Item.ResearchUnlockCount = 1;
            ItemID.Sets.ShimmerTransformToItem[Type] = ModContent.ItemType<KingCrabRelic>();
        }

        protected override int RelicTile => ModContent.TileType<Tiles.Trophies.KingCrabRelicAlt>();
    }
}
