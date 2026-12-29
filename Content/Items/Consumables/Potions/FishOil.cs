using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using SoADev.Common.Players;
using SoADev.Content.Items.Materials.Fishes;

namespace SoADev.Content.Items.Consumables.Potions
{
    // Рыбий жир: лечит не сразу, а порциями (FishOilPlayer), и полученный удар обрывает лечение.
    // Зато болезнь от зелий короче обычной.
    //
    // healLife стоит настоящий: по нему быстрое лечение выбирает зелье. Но разом оно лечить не должно,
    // поэтому GetHealLife отдаёт 0, как только началась болезнь от зелий: игра вешает её
    // до самого лечения, а выбирает зелье только без неё.
    // Спрайт — шар масла с плавниками, внутри плавает рыбка. Пока жир лечит, такие же ходят вокруг героя (FishOilShoalLayer).
    // buffType не ставим: иначе жир пила бы клавиша быстрых баффов
    public class FishOil : PotionItem
    {
        public const int HealTotal = 120;
        private const float SicknessFraction = 2f / 3f;     // 40 секунд вместо 60, с Философским камнем 30

        protected override Color[] DrinkColors => [new(255, 154, 28), new(255, 204, 46), new(255, 240, 112)];
        protected override Color? Shine => new Color(255, 170, 50);
        protected override float WorldScale => 0.75f;

        public override void SetStaticDefaults()
        {
            base.SetStaticDefaults();
            Item.ResearchUnlockCount = 30;
        }

        public override void SetDefaults()
        {
            base.SetDefaults();
            Item.width = 30;
            Item.height = 34;
            Item.potion = true;
            Item.healLife = HealTotal;
            Item.value = Item.sellPrice(silver: 4);
        }

        public override void GetHealLife(Player player, bool quickHeal, ref int healValue)
        {
            if (quickHeal && player.potionDelay > 0)
                healValue = 0;
        }

        public override void ModifyPotionDelay(Player player, ref int baseDelay)
            => baseDelay = (int)(baseDelay * SicknessFraction);

        // Зовётся один раз на каждый глоток, и болезни ещё нет: GetHealLife отдаёт полное число
        // со всеми поправками (например, штраф Кости в горле)
        public override bool ApplyPotionDelay(Player player, int potionDelay)
        {
            player.GetModPlayer<FishOilPlayer>().Drink(player.GetHealLife(Item, quickHeal: true));
            return true;
        }

        public override void AddRecipes()
        {
            CreateRecipe(3)
                .AddIngredient(ItemID.Bottle, 3)
                .AddIngredient<BlubFish>()
                .AddTile(TileID.Bottles)
                .Register();
        }
    }
}
