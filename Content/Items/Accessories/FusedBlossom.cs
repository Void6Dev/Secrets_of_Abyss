using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Content.Items.Materials.MonsterDrops;

namespace SoADev.Content.Items.Accessories
{
    // «Цветок слияния» — Душа слияния (верстак Тинкера) и одна из пар:
    // Небесная эмблема + Цветок маны или Магнитный цветок + Эмблема Уничтожителя.
    // +15% магического урона, магнит звёзд маны, −8% маны и автозелья маны.
    // На персонаже — медаль на груди (FusedBlossom_Neck.png)
    [AutoloadEquip(EquipType.Neck)]
    public class FusedBlossom : ModItem
    {
        public override void SetDefaults()
        {
            Item.width = 38;
            Item.height = 38;
            Item.accessory = true;
            Item.rare = ItemRarityID.Lime;
            Item.value = Item.sellPrice(gold: 12);
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
        {
            player.GetDamage(DamageClass.Magic) += 0.15f;
            player.manaMagnet = true;
            player.manaFlower = true;
            player.manaCost -= 0.08f;
        }

        public override void AddRecipes()
        {
            // Небесный магнит нужен один: он уже внутри эмблемы или внутри цветка.
            // Мерцание разбирает предмет по первому рецепту, поэтому рецепт с Эмблемой Уничтожителя — второй:
            // иначе её можно было бы получить до Голема
            AddRecipe(ItemID.CelestialEmblem, ItemID.ManaFlower);
            AddRecipe(ItemID.MagnetFlower, ItemID.AvengerEmblem);
        }

        private void AddRecipe(int first, int second)
        {
            CreateRecipe()
                .AddIngredient(first)
                .AddIngredient(second)
                .AddIngredient<SoulOfFusion>()
                .AddTile(TileID.TinkerersWorkbench)
                .Register();
        }
    }
}
