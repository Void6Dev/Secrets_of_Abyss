using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoA.Common.Players;
using SoA.Content.Items.Materials;

namespace SoA.Content.Items.Accessories
{
    // «Золочёная эгида» — Крабья корона + Щит Ктулху + Душа слияния (верстак Тинкера). Всё, что умеет корона,
    // плюс рывки струёй во все 8 сторон (клавиша + направление) с неуязвимостью; двойное «влево/вправо»
    // даёт тот же рывок струёй — ванильного тарана Щита Ктулху нет. Механика — в ShellfishCrownPlayer.
    // На струе персонаж в золотой обводке, пока неуязвим (GildedAegisPlayer).
    // На персонаже — в слоте щита (GildedAegis_Shield.png, собирает Docs/art_refs/gilded_aegis/shield_sheet.py)
    [AutoloadEquip(EquipType.Shield)]
    public class GildedAegis : ModItem
    {
        public override string Texture => "SoA/Content/Items/Accessories/GildedAegis/GildedAegis";

        private const string KeyToken = "%KEY%";

        public override void SetDefaults()
        {
            Item.width = 30;
            Item.height = 32;
            Item.accessory = true;
            Item.expert = true;
            Item.defense = 2; // как у Щита Ктулху
            Item.value = Item.sellPrice(gold: 5);
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
        {
            player.GetModPlayer<ShellfishCrownPlayer>().EquipUpgrade(Item, hideVisual);
        }

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient<ShellfishCrown>()
                .AddIngredient(ItemID.EoCShield)
                .AddIngredient<FusionSoul>()
                .AddTile(TileID.TinkerersWorkbench)
                .Register();
        }

        public override void ModifyTooltips(List<TooltipLine> tooltips)
        {
            string key = ShellfishCrownSystem.KeyName();
            foreach (TooltipLine line in tooltips)
            {
                if (line.Text.Contains(KeyToken))
                    line.Text = line.Text.Replace(KeyToken, key);
            }
        }
    }
}
