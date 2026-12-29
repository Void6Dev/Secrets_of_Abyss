using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Common.Systems;
using SoADev.Content.Items.Materials.MonsterDrops;
using SoADev.Content.Items.Placeables;

namespace SoADev.Content.Items.Armor
{
    // Комплект из панциря Короля-краба. Бонус и вид наросшего панциря — ChitinSetPlayer,
    // прыжок на крабьих ногах — ChitinLegsPlayer
    [AutoloadEquip(EquipType.Head)]
    public class ChitinHelmet : ModItem
    {
        public static LocalizedText SetBonusText { get; private set; }

        public override void Load() => ChitinSetPlayer.LoadStages(Mod, this, EquipType.Head);

        public override void SetStaticDefaults() => SetBonusText = this.GetLocalization("SetBonus");

        public override bool IsArmorSet(Item head, Item body, Item legs)
            => body.type == ModContent.ItemType<ChitinBreastplate>() && legs.type == ModContent.ItemType<ChitinGreaves>();

        public override void UpdateArmorSet(Player player)
        {
            player.setBonus = SetBonusText.Format(ChitinSetPlayer.GrowTicks / 60, (int)(ChitinSetPlayer.HitReduction * 100f),
                ChitinSetPlayer.HitThreshold, ArmorAbilitySystem.KeyName());
            player.GetModPlayer<ChitinSetPlayer>().Worn = true;
        }

        public override void SetDefaults()
        {
            Item.width = 30;
            Item.height = 30;
            Item.value = Item.sellPrice(gold: 1, silver: 50);
            Item.rare = ItemRarityID.Green;
            Item.defense = 6;
        }

        public override void UpdateEquip(Player player)
        {
            player.GetDamage(DamageClass.Generic) += 0.06f;
            player.GetCritChance(DamageClass.Generic) += 4f;
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ModContent.ItemType<RoyalChitin>(), 5)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
