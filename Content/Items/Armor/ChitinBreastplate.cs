using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Content.Items.Materials.MonsterDrops;
using SoADev.Content.Items.Placeables;

namespace SoADev.Content.Items.Armor
{
    // Комплект — см. ChitinHelmet
    [AutoloadEquip(EquipType.Body)]
    public class ChitinBreastplate : ModItem
    {
        public override void Load() => ChitinSetPlayer.LoadStages(Mod, this, EquipType.Body);

        // Наплечники с шипами видны и в прыжке
        public override void SetStaticDefaults()
        {
            if (Main.dedServ)
                return;
            foreach (int slot in ChitinSetPlayer.StageSlots(Mod, Name, EquipType.Body))
                ArmorIDs.Body.Sets.showsShouldersWhileJumping[slot] = true;
        }

        public override void SetDefaults()
        {
            Item.width = 34;
            Item.height = 28;
            Item.value = Item.sellPrice(gold: 1, silver: 50);
            Item.rare = ItemRarityID.Green;
            Item.defense = 6;
        }

        public override void UpdateEquip(Player player)
        {
            player.endurance += 0.05f;
            player.lifeRegen += 1; // 0,5 здоровья в секунду
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ModContent.ItemType<RoyalChitin>(), 8)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
