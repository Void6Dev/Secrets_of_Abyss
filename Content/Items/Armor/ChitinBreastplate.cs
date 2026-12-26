using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Players;
using SoA.Content.Items.Materials.MonsterDrops;
using SoA.Content.Items.Placeables;

namespace SoA.Content.Items.Armor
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
            Item.defense = 7;
        }

        public override void UpdateEquip(Player player) => player.GetDamage(DamageClass.Generic) += 0.05f;

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ModContent.ItemType<RoyalChitin>(), 8)
                .AddIngredient(ModContent.ItemType<Tidesand>(), 20)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
