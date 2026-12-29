using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace SoADev.Content.Items.Accessories.GamblingGlove
{
    // «Перчатка азарта»: по клавише раскрывает вокруг игрока рулетку, снаряды врагов рядом с ним вязнут. Игрок ставит на один
    // из 12 секторов; чем ближе к ставке лёг шарик, тем сильнее удача, а на дальней половине колеса
    // верх берёт сама перчатка. Ход ставки — GloveRoulette, последствия — GamblingGlovePlayer,
    // замедление снарядов — GloveSlowField, клавиша и ввод — GloveRouletteSystem, рисунок — GloveRouletteDraw, GloveTimeFx, GloveParticles,
    // место на экране и мышь — GloveView, звуки — GloveSounds, карты и нити на герое — GloveCardsLayer, GloveStringsLayer.
    // На руке видна через слот HandsOn (GamblingGlove_HandsOn.png)
    [AutoloadEquip(EquipType.HandsOn)]
    public class GamblingGlove : ModItem
    {
        private const string KeyToken = "%KEY%";
        private const float DamageBonus = 0.04f;
        private const float CritBonus = 3f;

        public override void SetDefaults()
        {
            Item.width = 36;
            Item.height = 40;
            Item.accessory = true;
            Item.defense = 2;
            Item.rare = ItemRarityID.Orange;
            Item.value = Item.sellPrice(gold: 5);
        }

        public override void UpdateAccessory(Player player, bool hideVisual)
        {
            player.GetModPlayer<GamblingGlovePlayer>().Equipped = true;
            player.GetCritChance(DamageClass.Generic) += CritBonus;
            player.GetDamage(DamageClass.Generic) += DamageBonus;
        }

        public override void ModifyTooltips(List<TooltipLine> tooltips)
        {
            string key = GloveRouletteSystem.KeyName();
            foreach (TooltipLine line in tooltips)
            {
                if (line.Text.Contains(KeyToken))
                    line.Text = line.Text.Replace(KeyToken, key);
            }
        }

        // Лежит в мире: рубин тлеет
        public override void PostUpdate() => Lighting.AddLight(Item.Center, new Vector3(0.28f, 0.06f, 0.08f));

        public override void AddRecipes()
        {
            CreateRecipe()
                .AddIngredient(ItemID.Silk, 15)
                .AddIngredient(ItemID.LargeRuby, 1)
                .AddRecipeGroup(SoARecipeGroups.AdamantiteBar, 10)
                .AddTile(TileID.Anvils)
                .Register();
        }
    }
}
