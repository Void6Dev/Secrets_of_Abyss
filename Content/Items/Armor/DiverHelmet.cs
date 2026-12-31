using Terraria;
using Terraria.ID;
using Terraria.Localization;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Common.Systems;
using SoADev.Common.Utils;
using SoADev.Content.Items.Materials;

namespace SoADev.Content.Items.Armor
{
    // Костюм ныряльщика: полный комплект выдерживает глубину Ничьего берега и плывёт сам, см. DivingSuitPlayer.
    // Шлем светит налобным фонарём
    [AutoloadEquip(EquipType.Head)]
    public class DiverHelmet : ModItem
    {
        public const int BreathPercent = 25;

        public static LocalizedText SetBonusText { get; private set; }

        public override LocalizedText Tooltip => base.Tooltip.WithFormatArgs(BreathPercent);

        public override void SetStaticDefaults()
        {
            SetBonusText = this.GetLocalization("SetBonus");
            if (!Main.dedServ)
                ArmorIDs.Head.Sets.DrawHead[Item.headSlot] = false;
        }

        public override bool IsArmorSet(Item head, Item body, Item legs)
            => body.type == ModContent.ItemType<DiverSuit>() && legs.type == ModContent.ItemType<DiverFins>();

        public override void UpdateArmorSet(Player player)
        {
            player.setBonus = SetBonusText.Value;
            player.GetModPlayer<DivingSuitPlayer>().WearSet();
        }

        public override void SetDefaults()
        {
            Item.width = 36;
            Item.height = 32;
            Item.value = Item.sellPrice(silver: 80);
            Item.rare = ItemRarityID.Green;
            Item.defense = 4;
        }

        public override void UpdateEquip(Player player)
        {
            PlayerAir.AddCapacity(player, BreathPercent);
            player.GetModPlayer<DivingSuitPlayer>().WearLamp();
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.DivingHelmet)
                .AddRecipeGroup(SoARecipeGroups.CopperBar, 10)
                .AddIngredient(ItemID.Glass, 5)
                .AddIngredient(ModContent.ItemType<Rubber>(), 5)
                .AddRecipeGroup(SoARecipeGroups.AnyLamp)
                .AddIngredient(ItemID.DepthMeter)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
